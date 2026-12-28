using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi.Tests;

public class NexusFileRequirementsTests
{
    private static readonly NexusModsGameId SkyrimSE = NexusModsGameId.From(1704);
    private static readonly FileUid SkyUI = File(35407);
    private static readonly FileUid McmHelper = File(500);

    private readonly FakeHandler _handler = new();
    private readonly FakeMessageFactory _messageFactory = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly NexusFileRequirements _requirements;

    public NexusFileRequirementsTests()
    {
        _requirements = new NexusFileRequirements(NullLogger<NexusFileRequirements>.Instance, _messageFactory, new FakeHttpClientFactory(_handler), _timeProvider);
    }

    private static FileUid File(uint fileId) => new(FileId.From(fileId), SkyrimSE);

    private static object Row(FileUid source, string definition, uint fileId, uint modId, string group = "1", string position = "1.0", string category = "main", string status = "published") => new
    {
        source_version_id = source.ToV2Api(),
        definition_id = definition,
        mod_file_id = group,
        version_id = File(fileId).ToV2Api(),
        position,
        category,
        mod_status = status,
        mod_id = new ModUid(ModId.From(modId), SkyrimSE).ToV2Api(),
    };

    private void RespondWithRows(params object[] rows) => _handler.Respond = _ => Json(new { data = new { candidates = rows }, meta = new { page = 1, page_size = 5000, total_count = rows.Length } });

    private static HttpResponseMessage Json(object content) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(content)) };

    [Fact]
    public async Task AcceptedFiles_AreGroupedByRequirement()
    {
        RespondWithRows(
            Row(McmHelper, "10", fileId: 1, modId: 30379, group: "100", position: "0.999999998", category: "archived"),
            Row(McmHelper, "10", fileId: 2, modId: 30379, group: "100", position: "2.0"),
            Row(McmHelper, "11", fileId: 3, modId: 12604, group: "200", category: "removed"),
            Row(McmHelper, "11", fileId: 4, modId: 12604, group: "200", status: "under_moderation")
        );

        var result = await _requirements.GetRequirements([McmHelper, SkyUI], CancellationToken.None);

        var skse = new ModUid(ModId.From(30379), SkyrimSE);
        var skyUIPage = new ModUid(ModId.From(12604), SkyrimSE);
        result[McmHelper].Should().HaveCount(2);
        result[McmHelper][0].AcceptedFiles.Should().Equal(
            new NexusAcceptedFile(File(1), skse, "100", 0.999999998m, NexusFileAvailability.Old),
            new NexusAcceptedFile(File(2), skse, "100", 2.0m, NexusFileAvailability.Current)
        );
        result[McmHelper][1].AcceptedFiles.Should().Equal(
            new NexusAcceptedFile(File(3), skyUIPage, "200", 1.0m, NexusFileAvailability.Unavailable),
            new NexusAcceptedFile(File(4), skyUIPage, "200", 1.0m, NexusFileAvailability.Unavailable)
        );
        result[SkyUI].Should().BeEmpty("the API leaves out the files without requirements");
    }

    [Fact]
    public async Task EveryPage_IsFetched()
    {
        _handler.Respond = body =>
        {
            var page = body.GetProperty("page").GetInt32();
            var rows = new[] { Row(McmHelper, page.ToString(), fileId: (uint)page, modId: 1) };
            return Json(new { data = new { candidates = rows }, meta = new { page, page_size = 1, total_count = 3 } });
        };

        var result = await _requirements.GetRequirements([McmHelper], CancellationToken.None);

        result[McmHelper].Should().HaveCount(3);
        _handler.Requests.Should().Equal(Enumerable.Repeat("/v3/mod-file-versions/dependencies/ranges/materialized/batch", 3));
    }

    [Fact]
    public async Task Requirements_AreKeptForAFewHours()
    {
        RespondWithRows(Row(McmHelper, "10", fileId: 1, modId: 1));

        await _requirements.GetRequirements([McmHelper, SkyUI], CancellationToken.None);
        await _requirements.GetRequirements([McmHelper, SkyUI], CancellationToken.None);
        _handler.Requests.Should().ContainSingle();

        _timeProvider.Advance(NexusFileRequirements.CacheDuration);
        await _requirements.GetRequirements([McmHelper], CancellationToken.None);
        _handler.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task WhenLoggedOut_NothingIsFetched()
    {
        RespondWithRows(Row(McmHelper, "10", fileId: 1, modId: 1));
        _messageFactory.IsLoggedIn = false;

        (await _requirements.GetRequirements([McmHelper], CancellationToken.None)).Should().BeEmpty();
        _handler.Requests.Should().BeEmpty();

        _messageFactory.IsLoggedIn = true;
        (await _requirements.GetRequirements([McmHelper], CancellationToken.None)).Should().ContainKey(McmHelper, "logging in is enough, without any delay");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{}")]
    [InlineData(HttpStatusCode.Gone, "")]
    [InlineData(HttpStatusCode.OK, "<html></html>")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":{},\"meta\":{\"total_count\":0}}")]
    public async Task AfterAFailure_NothingIsFetchedForAWhile(HttpStatusCode statusCode, string content)
    {
        _handler.Respond = _ => new HttpResponseMessage(statusCode) { Content = new StringContent(content) };

        (await _requirements.GetRequirements([McmHelper], CancellationToken.None)).Should().BeEmpty();
        (await _requirements.GetFileDetails([McmHelper], CancellationToken.None)).Should().BeEmpty();
        _handler.Requests.Should().ContainSingle();

        RespondWithRows(Row(McmHelper, "10", fileId: 1, modId: 1));
        _timeProvider.Advance(NexusFileRequirements.RetryDelay);
        (await _requirements.GetRequirements([McmHelper], CancellationToken.None)).Should().ContainKey(McmHelper);
    }

    [Fact]
    public async Task Cancellation_IsNotAFailure()
    {
        using var cts = new CancellationTokenSource();
        _handler.Respond = _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        };

        var act = async () => await _requirements.GetRequirements([McmHelper], cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();

        RespondWithRows(Row(McmHelper, "10", fileId: 1, modId: 1));
        (await _requirements.GetRequirements([McmHelper], CancellationToken.None)).Should().ContainKey(McmHelper);
    }

    [Fact]
    public async Task FilesAndMods_NotInTheResponse_AreLeftOutAndNotFetchedAgain()
    {
        var modPage = new ModUid(ModId.From(12604), SkyrimSE);
        var removedModPage = new ModUid(ModId.From(1), SkyrimSE);

        _handler.Respond = body => body.TryGetProperty("mod_ids", out _)
            ? Json(new { data = new { mods = new[] { new { id = modPage.ToV2Api(), name = "SkyUI", summary = "" } } } })
            : Json(new { data = new { versions = new[] { new { id = SkyUI.ToV2Api(), mod_file_id = "4212580", name = "SkyUI_5_2_SE", version = "5.2SE" } } } });

        for (var i = 0; i < 2; i++)
        {
            (await _requirements.GetFileDetails([SkyUI, McmHelper], CancellationToken.None)).Should().Equal(new Dictionary<FileUid, NexusFileDetails>
            {
                [SkyUI] = new("SkyUI_5_2_SE", "5.2SE", "4212580"),
            });

            (await _requirements.GetModNames([modPage, removedModPage], CancellationToken.None)).Should().Equal(new Dictionary<ModUid, string>
            {
                [modPage] = "SkyUI",
            });
        }

        _handler.Requests.Should().Equal("/v3/mod-file-versions/batch", "/v3/mods/batch");
    }

    [Fact]
    public async Task ManyFiles_AreFetchedInBatches()
    {
        RespondWithRows();
        var files = Enumerable.Range(1, NexusFileRequirements.BatchSize + 1).Select(i => File((uint)i)).ToArray();

        (await _requirements.GetRequirements(files, CancellationToken.None)).Should().HaveCount(files.Length);
        _handler.Requests.Should().HaveCount(2);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<JsonElement, HttpResponseMessage> Respond { get; set; } = _ => throw new NotSupportedException();

        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsolutePath);
            return Respond(JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken)));
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FakeMessageFactory : BaseHttpMessageFactory
    {
        public bool IsLoggedIn { get; set; } = true;

        public override ValueTask<bool> IsAuthenticated() => ValueTask.FromResult(IsLoggedIn);
    }
}

/// <summary>
/// Needs an API key in the NEXUS_API_KEY environment variable.
/// </summary>
[Trait("RequiresNetworking", "True")]
public class NexusFileRequirementsNetworkTests(INexusFileRequirements requirements)
{
    private static readonly NexusModsGameId SkyrimSE = NexusModsGameId.From(1704);
    private static readonly FileUid SkyUI52 = new(FileId.From(35407), SkyrimSE);
    private static readonly FileUid SkyUI612 = new(FileId.From(SkyUI612FileId), SkyrimSE);
    private static readonly ModUid Skse = new(ModId.From(30379), SkyrimSE);

    private const uint SkyUI612FileId = 851754;

    [Fact]
    public async Task FileRequirements_AreTheFilesItsAuthorLists()
    {
        var result = await requirements.GetRequirements([SkyUI52, SkyUI612]);

        result[SkyUI52].Should().BeEmpty();
        var acceptedFiles = result[SkyUI612].Should().ContainSingle().Which.AcceptedFiles;
        acceptedFiles.Should().OnlyContain(file => file.ModPage == Skse);
        acceptedFiles.Should().Contain(file => file.Availability == NexusFileAvailability.Current);
    }

    [Fact]
    public async Task NamesOfFilesAndMods_AreFetched()
    {
        (await requirements.GetFileDetails([SkyUI52]))[SkyUI52].Version.Should().Be("5.2SE");
        (await requirements.GetModNames([Skse]))[Skse].Should().Contain("SKSE64");
    }
}
