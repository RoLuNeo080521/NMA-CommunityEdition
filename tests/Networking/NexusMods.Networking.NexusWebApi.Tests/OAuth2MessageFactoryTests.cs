using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.NexusWebApi.DTOs.OAuth;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Networking.NexusWebApi.Auth;
using NexusMods.Sdk;
using NexusMods.Sdk.Jobs;
using NSubstitute;

namespace NexusMods.Networking.NexusWebApi.Tests;

public class OAuth2MessageFactoryTests(IConnection connection, IJobMonitor jobMonitor, ILoggerFactory loggerFactory)
{
    [Fact]
    public async Task RequestsSentAtTheSameTime_RefreshAnExpiredTokenOnce()
    {
        using (var tx = connection.BeginTransaction())
        {
            JWTToken.Create(connection.Db, tx, CreateToken("old", createdAt: DateTimeOffset.UtcNow - TimeSpan.FromDays(1)));
            await tx.Commit();
        }

        var refreshCount = 0;
        var handler = Substitute.ForPartsOf<MockHttpMessageHandler>();
        handler.SendMock(Arg.Any<HttpRequestMessage>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            Interlocked.Increment(ref refreshCount);
            await Task.Delay(100);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(CreateToken("new", createdAt: DateTimeOffset.UtcNow))),
            };
        });

        var oauth = new OAuth(jobMonitor, loggerFactory.CreateLogger<OAuth>(), new HttpClient(handler), Substitute.For<IIDGenerator>(), Substitute.For<IOSInterop>());

        // One factory per interface, like in the service container
        var factories = Enumerable.Range(0, 2).Select(_ => new OAuth2MessageFactory(connection, oauth, loggerFactory.CreateLogger<OAuth2MessageFactory>())).ToArray();
        var requests = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(async () => await factories[i % 2].Create(HttpMethod.Get, new Uri("https://example.com")))));

        requests.Should().OnlyContain(request => request.Headers.Authorization!.Parameter == "new");
        refreshCount.Should().Be(1, "a refresh token only works once");
    }

    [Fact]
    public async Task RefusedRefresh_IsNotAuthenticated()
    {
        await SaveToken(CreateToken("old", createdAt: DateTimeOffset.UtcNow - TimeSpan.FromDays(1)));
        var factory = CreateFactory(_ => Task.CompletedTask);

        (await factory.IsAuthenticated()).Should().BeFalse();
    }

    [Fact]
    public async Task RefusedRefresh_UsesALoginSavedDuringTheRefresh()
    {
        await SaveToken(CreateToken("old", createdAt: DateTimeOffset.UtcNow - TimeSpan.FromDays(1)));
        var factory = CreateFactory(_ => SaveToken(CreateToken("new", createdAt: DateTimeOffset.UtcNow)));

        var request = await factory.Create(HttpMethod.Get, new Uri("https://example.com"));

        request.Headers.Authorization!.Parameter.Should().Be("new");
    }

    // A factory whose refresh requests are refused, as Nexus Mods does for an expired refresh token
    private OAuth2MessageFactory CreateFactory(Func<HttpRequestMessage, Task> onRefresh)
    {
        var handler = Substitute.ForPartsOf<MockHttpMessageHandler>();
        handler.SendMock(Arg.Any<HttpRequestMessage>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await onRefresh(call.Arg<HttpRequestMessage>());
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_grant"}""") };
        });

        var oauth = new OAuth(jobMonitor, loggerFactory.CreateLogger<OAuth>(), new HttpClient(handler), Substitute.For<IIDGenerator>(), Substitute.For<IOSInterop>());
        return new OAuth2MessageFactory(connection, oauth, loggerFactory.CreateLogger<OAuth2MessageFactory>());
    }

    private async Task SaveToken(JwtTokenReply reply)
    {
        using var tx = connection.BeginTransaction();
        JWTToken.Create(connection.Db, tx, reply);
        await tx.Commit();
    }

    private static JwtTokenReply CreateToken(string accessToken, DateTimeOffset createdAt) => new()
    {
        AccessToken = accessToken,
        RefreshToken = $"{accessToken}-refresh",
        Type = "Bearer",
        Scope = "public",
        CreatedAt = createdAt.ToUnixTimeSeconds(),
        ExpiresIn = (ulong)TimeSpan.FromHours(6).TotalSeconds,
    };
}
