using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi;

/// <summary>
/// Fetches the requirements of mod pages from the GraphQL API, and keeps them for a few hours.
/// </summary>
internal sealed class NexusModRequirements : INexusModRequirements
{
    /// <summary>
    /// How long fetched requirements are kept. They rarely change, and a restart fetches them again.
    /// </summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromHours(4);

    /// <summary>
    /// Mod pages per request.
    /// </summary>
    private const int BatchSize = 50;

    private readonly ILogger _logger;
    private readonly INexusGraphQLClient _client;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<ModUid, (DateTimeOffset FetchedAt, NexusModRequirement[] Requirements)> _cache = new();

    public NexusModRequirements(
        ILogger<NexusModRequirements> logger,
        INexusGraphQLClient client,
        TimeProvider timeProvider)
    {
        _logger = logger;
        _client = client;
        _timeProvider = timeProvider;
    }

    public async ValueTask<IReadOnlyDictionary<ModUid, NexusModRequirement[]>> GetRequirements(
        IReadOnlyCollection<ModUid> modPages,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var result = new Dictionary<ModUid, NexusModRequirement[]>();
        var toFetch = new List<ModUid>();

        foreach (var modPage in modPages.Distinct())
        {
            if (_cache.TryGetValue(modPage, out var cached) && now - cached.FetchedAt < CacheDuration)
                result[modPage] = cached.Requirements;
            else
                toFetch.Add(modPage);
        }

        foreach (var batch in toFetch.Chunk(BatchSize))
        {
            var fetched = await Fetch(batch, cancellationToken);
            if (fetched is null) continue;

            var fetchedAt = _timeProvider.GetUtcNow();
            foreach (var modPage in batch)
            {
                // A mod page missing from the response, removed or hidden for instance, lists no requirements
                var requirements = fetched.GetValueOrDefault(modPage, []);
                _cache[modPage] = (fetchedAt, requirements);
                result[modPage] = requirements;
            }
        }

        return result;
    }

    /// <summary>
    /// Fetches the requirements of a batch of mod pages, or returns null if the request failed.
    /// </summary>
    private async Task<Dictionary<ModUid, NexusModRequirement[]>?> Fetch(ModUid[] modPages, CancellationToken cancellationToken)
    {
        try
        {
            var operationResult = await _client.QueryModsRequirements.ExecuteAsync(
                uids: modPages.Select(modPage => modPage.ToV2Api()).ToArray(),
                count: modPages.Length,
                cancellationToken: cancellationToken
            );

            if (operationResult.Errors.Count > 0 || operationResult.Data is null)
            {
                _logger.LogWarning("Couldn't fetch the requirements of {Count} mod pages: {Errors}", modPages.Length, string.Join(", ", operationResult.Errors.Select(error => error.Message)));
                return null;
            }

            return operationResult.Data.ModsByUid.Nodes.ToDictionary(
                node => ModUid.FromV2Api(node.Uid),
                node => node.ModRequirements.NexusRequirements.Nodes
                    .Where(requirement => !requirement.ExternalRequirement)
                    .Select(requirement => TryParse(requirement.ModId, requirement.GameId, out var requiredModPage)
                        ? new NexusModRequirement(requiredModPage, requirement.ModName, requirement.Notes ?? string.Empty)
                        : null)
                    .OfType<NexusModRequirement>()
                    .ToArray()
            );
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Couldn't fetch the requirements of {Count} mod pages", modPages.Length);
            return null;
        }
    }

    private static bool TryParse(string modId, string gameId, out ModUid modPage)
    {
        modPage = default(ModUid);
        if (!uint.TryParse(modId, out var parsedModId) || parsedModId == 0) return false;
        if (!uint.TryParse(gameId, out var parsedGameId) || parsedGameId == 0) return false;

        modPage = new ModUid(ModId.From(parsedModId), NexusModsGameId.From(parsedGameId));
        return true;
    }
}
