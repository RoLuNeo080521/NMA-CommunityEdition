using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi;

/// <summary>
/// Fetches the categories of files from the GraphQL API, and keeps them for a few hours.
/// </summary>
internal sealed class NexusFileCategories(
    ILogger<NexusFileCategories> logger,
    INexusGraphQLClient client,
    TimeProvider timeProvider) : INexusFileCategories
{
    private const int BatchSize = 50;

    private readonly ConcurrentDictionary<FileUid, (DateTimeOffset FetchedAt, NexusFileCategory Category)> _cache = new();

    public async ValueTask<IReadOnlyDictionary<FileUid, NexusFileCategory>> GetCategories(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var toFetch = files
            .Distinct()
            .Where(file => !_cache.TryGetValue(file, out var cached) || now - cached.FetchedAt >= NexusModRequirements.CacheDuration)
            .ToArray();

        foreach (var batch in toFetch.Chunk(BatchSize)) await Fetch(batch, cancellationToken);

        return files
            .Distinct()
            .Where(_cache.ContainsKey)
            .ToDictionary(file => file, file => _cache[file].Category);
    }

    private async Task Fetch(FileUid[] files, CancellationToken cancellationToken)
    {
        try
        {
            var operationResult = await client.QueryModFileCategories.ExecuteAsync(
                uids: files.Select(file => file.ToV2Api()).ToArray(),
                count: files.Length,
                cancellationToken: cancellationToken
            );

            if (operationResult.Errors.Count > 0 || operationResult.Data is null)
            {
                logger.LogWarning("Couldn't fetch the categories of {Count} files: {Errors}", files.Length, string.Join(", ", operationResult.Errors.Select(error => error.Message)));
                return;
            }

            var fetchedAt = timeProvider.GetUtcNow();
            foreach (var node in operationResult.Data.ModFilesByUid.Nodes)
            {
                _cache[FileUid.FromV2Api(node.Uid)] = (fetchedAt, node.Category switch
                {
                    ModFileCategory.Main => NexusFileCategory.Main,
                    ModFileCategory.Update => NexusFileCategory.Update,
                    ModFileCategory.Optional => NexusFileCategory.Optional,
                    ModFileCategory.Miscellaneous => NexusFileCategory.Miscellaneous,
                    _ => NexusFileCategory.Old,
                });
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Couldn't fetch the categories of {Count} files", files.Length);
        }
    }
}
