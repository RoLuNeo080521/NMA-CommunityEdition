using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi;

/// <summary>
/// Fetches the requirements of files from the v3 API, and keeps them for a few hours.
/// </summary>
/// <remarks>
/// Adapted from the file requirements check of Vortex
/// (Nexus-Mods/Vortex, src/renderer/src/extensions/health_check/utils/fileRequirements/fileDependencyPorts.ts).
/// Nexus Mods marks these endpoints as experimental, so they may change or disappear: any failure is only logged.
/// </remarks>
internal sealed class NexusFileRequirements : INexusFileRequirements
{
    /// <summary>
    /// How long fetched data is kept. It rarely changes, and a restart fetches it again.
    /// </summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromHours(4);

    /// <summary>
    /// How long to wait after a failure. The health check runs at every change of the loadout, and shouldn't have to
    /// wait for a failing request each time.
    /// </summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Ids per request. The API accepts at least 2000.
    /// </summary>
    internal const int BatchSize = 1000;

    /// <summary>
    /// Rows per page of accepted files, the most the API accepts.
    /// </summary>
    private const int PageSize = 5000;

    private readonly ILogger _logger;
    private readonly IHttpMessageFactory _messageFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _timeProvider;

    private readonly ConcurrentDictionary<FileUid, (DateTimeOffset FetchedAt, NexusFileRequirement[]? Value)> _requirements = new();
    private readonly ConcurrentDictionary<FileUid, (DateTimeOffset FetchedAt, NexusFileDetails? Value)> _fileDetails = new();
    private readonly ConcurrentDictionary<ModUid, (DateTimeOffset FetchedAt, string? Value)> _modNames = new();

    private long _retryAtTicks;

    public NexusFileRequirements(
        ILogger<NexusFileRequirements> logger,
        IHttpMessageFactory messageFactory,
        IHttpClientFactory httpClientFactory,
        TimeProvider timeProvider)
    {
        _logger = logger;
        _messageFactory = messageFactory;
        _httpClientFactory = httpClientFactory;
        _timeProvider = timeProvider;
    }

    public ValueTask<IReadOnlyDictionary<FileUid, NexusFileRequirement[]>> GetRequirements(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
        => GetOrFetch(_requirements, files, FetchRequirements, cancellationToken);

    public ValueTask<IReadOnlyDictionary<FileUid, NexusFileDetails>> GetFileDetails(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
        => GetOrFetch(_fileDetails, files, FetchFileDetails, cancellationToken);

    public ValueTask<IReadOnlyDictionary<ModUid, string>> GetModNames(IReadOnlyCollection<ModUid> modPages, CancellationToken cancellationToken)
        => GetOrFetch(_modNames, modPages, FetchModNames, cancellationToken);

    /// <summary>
    /// Gets the values from the cache, and fetches the missing ones. What isn't in the response is remembered too.
    /// </summary>
    private async ValueTask<IReadOnlyDictionary<TKey, TValue>> GetOrFetch<TKey, TValue>(
        ConcurrentDictionary<TKey, (DateTimeOffset FetchedAt, TValue? Value)> cache,
        IReadOnlyCollection<TKey> keys,
        Func<TKey[], CancellationToken, Task<Dictionary<TKey, TValue>>> fetch,
        CancellationToken cancellationToken)
        where TKey : notnull
        where TValue : class
    {
        var now = _timeProvider.GetUtcNow();
        var result = new Dictionary<TKey, TValue>();
        var toFetch = new List<TKey>();

        foreach (var key in keys.Distinct())
        {
            if (!cache.TryGetValue(key, out var cached) || now - cached.FetchedAt >= CacheDuration)
                toFetch.Add(key);
            else if (cached.Value is not null)
                result[key] = cached.Value;
        }

        if (toFetch.Count == 0 || now.UtcTicks < Volatile.Read(ref _retryAtTicks)) return result;

        try
        {
            if (!await _messageFactory.IsAuthenticated()) return result;

            foreach (var batch in toFetch.Chunk(BatchSize))
            {
                var fetched = await fetch(batch, cancellationToken);
                var fetchedAt = _timeProvider.GetUtcNow();

                foreach (var key in batch)
                {
                    var value = fetched.GetValueOrDefault(key);
                    cache[key] = (fetchedAt, value);
                    if (value is not null) result[key] = value;
                }
            }
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(e, "Couldn't fetch the file requirements from Nexus Mods, not trying again for {Delay}", RetryDelay);
            Volatile.Write(ref _retryAtTicks, (_timeProvider.GetUtcNow() + RetryDelay).UtcTicks);
        }

        return result;
    }

    private async Task<Dictionary<FileUid, NexusFileRequirement[]>> FetchRequirements(FileUid[] files, CancellationToken cancellationToken)
    {
        var fileIds = files.Select(file => file.ToV2Api()).ToArray();
        var rows = new List<AcceptedFileRow>();

        for (var page = 1;; page++)
        {
            var response = await Post(
                "mod-file-versions/dependencies/ranges/materialized/batch",
                new AcceptedFilesRequest(fileIds, page, PageSize),
                NexusFileRequirementsJsonContext.Default.AcceptedFilesRequest,
                NexusFileRequirementsJsonContext.Default.AcceptedFilesResponse,
                cancellationToken
            );

            rows.AddRange(response.Data.Candidates);
            if (response.Data.Candidates.Length == 0 || rows.Count >= response.Meta.TotalCount) break;
        }

        var requirements = rows
            .GroupBy(row => row.SourceVersionId)
            .ToDictionary(
                fileRows => FileUid.FromV2Api(fileRows.Key),
                fileRows => fileRows
                    .GroupBy(row => row.DefinitionId)
                    .Select(requirementRows => new NexusFileRequirement(requirementRows.Select(ToAcceptedFile).ToArray()))
                    .ToArray()
            );

        // The files without requirements aren't in the response
        foreach (var file in files)
            requirements.TryAdd(file, []);

        return requirements;
    }

    private static NexusAcceptedFile ToAcceptedFile(AcceptedFileRow row)
    {
        var availability = (row.ModStatus, row.Category) switch
        {
            (not ("published" or "hidden"), _) => NexusFileAvailability.Unavailable,
            (_, "main" or "update" or "optional" or "miscellaneous") => NexusFileAvailability.Current,
            (_, "old_version" or "archived") => NexusFileAvailability.Old,
            _ => NexusFileAvailability.Unavailable,
        };

        return new NexusAcceptedFile(
            FileUid.FromV2Api(row.VersionId),
            ModUid.FromV2Api(row.ModId),
            row.ModFileId,
            decimal.Parse(row.Position, NumberStyles.Float, CultureInfo.InvariantCulture),
            availability
        );
    }

    private async Task<Dictionary<FileUid, NexusFileDetails>> FetchFileDetails(FileUid[] files, CancellationToken cancellationToken)
    {
        var response = await Post(
            "mod-file-versions/batch",
            new FilesRequest(files.Select(file => file.ToV2Api()).ToArray()),
            NexusFileRequirementsJsonContext.Default.FilesRequest,
            NexusFileRequirementsJsonContext.Default.FilesResponse,
            cancellationToken
        );

        return response.Data.Versions.ToDictionary(
            row => FileUid.FromV2Api(row.Id),
            row => new NexusFileDetails(row.Name, row.Version, row.ModFileId)
        );
    }

    private async Task<Dictionary<ModUid, string>> FetchModNames(ModUid[] modPages, CancellationToken cancellationToken)
    {
        var response = await Post(
            "mods/batch",
            new ModsRequest(modPages.Select(modPage => modPage.ToV2Api()).ToArray()),
            NexusFileRequirementsJsonContext.Default.ModsRequest,
            NexusFileRequirementsJsonContext.Default.ModsResponse,
            cancellationToken
        );

        return response.Data.Mods.ToDictionary(row => ModUid.FromV2Api(row.Id), row => row.Name);
    }

    private async Task<TResponse> Post<TRequest, TResponse>(
        string path,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken)
    {
        // Not the shared client of the app: it tries again several times, and the health check would wait for it
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = RequestTimeout;
        client.DefaultRequestHeaders.UserAgent.Add(ApplicationConstants.UserAgent);

        using var request = await _messageFactory.Create(HttpMethod.Post, new Uri($"{ClientConfig.V3ApiEndpoint}/{path}"));
        request.Content = JsonContent.Create(body, requestTypeInfo);

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync(responseTypeInfo, cancellationToken)
            ?? throw new HttpRequestException($"Empty response from {path}");
    }
}

internal record AcceptedFilesRequest(string[] VersionIds, int Page, int PageSize);
internal record AcceptedFilesResponse(AcceptedFilesData Data, PageMetadata Meta);
internal record AcceptedFilesData(AcceptedFileRow[] Candidates);
internal record AcceptedFileRow(string SourceVersionId, string DefinitionId, string ModFileId, string VersionId, string Position, string Category, string ModStatus, string ModId);
internal record PageMetadata(int TotalCount);

internal record FilesRequest(string[] VersionIds);
internal record FilesResponse(FilesData Data);
internal record FilesData(FileRow[] Versions);
internal record FileRow(string Id, string ModFileId, string Name, string Version);

internal record ModsRequest(string[] ModIds);
internal record ModsResponse(ModsData Data);
internal record ModsData(ModRow[] Mods);
internal record ModRow(string Id, string Name);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(AcceptedFilesRequest))]
[JsonSerializable(typeof(AcceptedFilesResponse))]
[JsonSerializable(typeof(FilesRequest))]
[JsonSerializable(typeof(FilesResponse))]
[JsonSerializable(typeof(ModsRequest))]
[JsonSerializable(typeof(ModsResponse))]
internal partial class NexusFileRequirementsJsonContext : JsonSerializerContext;
