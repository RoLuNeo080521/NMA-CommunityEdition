using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace NexusMods.Games.CreationEngine.Loot;

/// <summary>
/// Downloads the lists of LOOT, and keeps them for a day.
/// </summary>
internal sealed class LootMasterlists(HttpClient httpClient, TimeProvider timeProvider, ILogger<LootMasterlists> logger)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromDays(1);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, (DateTimeOffset DownloadedAt, LootMasterlist List)> _cache = new();

    /// <summary>
    /// Gets the list of a game, or null if it couldn't be downloaded.
    /// </summary>
    /// <param name="game">The name of the game, see <see cref="Abstractions.ICreationEngineGame.LootName"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<LootMasterlist?> Get(string game, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_cache.TryGetValue(game, out var cached) && now - cached.DownloadedAt < CacheDuration) return cached.List;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        try
        {
            // LOOT keeps this branch up to date with the one of its latest version
            var content = await httpClient.GetStringAsync($"https://raw.githubusercontent.com/loot/{game}/master/masterlist.yaml", timeout.Token);
            var list = LootMasterlist.Parse(content);
            _cache[game] = (now, list);
            return list;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(e, "Couldn't download the list of LOOT for {Game}", game);
            return cached.List;
        }
    }
}
