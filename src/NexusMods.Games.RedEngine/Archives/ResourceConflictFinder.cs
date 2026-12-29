using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.FileStore;

namespace NexusMods.Games.RedEngine.Archives;

/// <summary>
/// Finds the mods that have different versions of the same resources in their archives.
/// </summary>
/// <param name="readArchive">Reads the list of resources. Throws <see cref="InvalidDataException"/> for a damaged archive.</param>
internal sealed class ResourceConflictFinder(
    IFileStore fileStore,
    ILogger logger,
    Func<Stream, CancellationToken, Task<ResourceArchive>> readArchive)
{
    /// <summary>
    /// The archives already read, by the hash of the file. Null for a damaged one.
    /// </summary>
    private readonly ConcurrentDictionary<Hash, ResourceArchive?> _archives = new();

    /// <summary>
    /// An archive of a mod.
    /// </summary>
    /// <param name="IsMerge">Whether it was made from the archives of the other mods, to resolve their conflicts.</param>
    public readonly record struct ModArchive(EntityId Mod, Hash Hash, bool IsMerge = false);

    private readonly record struct ReadArchive(ModArchive File, ResourceArchive Content);

    /// <summary>
    /// Returns the pairs of mods in conflict, the ones with the most resources first.
    /// </summary>
    /// <param name="files">The archives in the order of priority: the game uses the resource of the first one that has it.</param>
    public async Task<ModConflict[]> FindConflicts(IEnumerable<ModArchive> files, CancellationToken cancellationToken)
    {
        var winners = new Dictionary<ulong, ReadArchive>();
        var shared = new List<(ReadArchive Winner, ReadArchive Loser, ulong Resource)>();
        foreach (var file in files)
        {
            var content = await Read(file.Hash, cancellationToken);
            if (content is null) continue;

            var archive = new ReadArchive(file, content);
            foreach (var resource in content.Resources)
            {
                if (winners.TryAdd(resource, archive)) continue;

                var winner = winners[resource];
                if (winner.File.Mod != file.Mod && winner.File.Hash != file.Hash && !winner.File.IsMerge) shared.Add((winner, archive, resource));
            }
        }

        // Many mods come with the same resources, like the ones of a common base: they aren't in conflict. Their sizes
        // are already known, and only the resources with the same ones have to be read.
        var sameSizes = shared.Where(row => row.Winner.Content.HasSameSizes(row.Loser.Content, row.Resource)).ToHashSet();
        var toRead = sameSizes
            .SelectMany(row => new[] { (Archive: row.Winner, row.Resource), (Archive: row.Loser, row.Resource) })
            .GroupBy(row => row.Archive, row => row.Resource);

        var damaged = new HashSet<Hash>();
        foreach (var group in toRead)
        {
            var hash = group.Key.File.Hash;
            try
            {
                await group.Key.Content.ReadFingerprints(group.Distinct(), () => fileStore.GetFileStream(hash, cancellationToken), cancellationToken);
            }
            catch (InvalidDataException e)
            {
                SetDamaged(hash, e);
                damaged.Add(hash);
            }
        }

        return ConflictList.GroupByMods(shared
            .Where(row => !damaged.Contains(row.Winner.File.Hash) && !damaged.Contains(row.Loser.File.Hash))
            .Where(row => !sameSizes.Contains(row) || !row.Winner.Content.HasSameFingerprint(row.Loser.Content, row.Resource))
            .Select(row => (row.Winner.File.Mod, row.Loser.File.Mod, row.Resource))
        );
    }

    private async Task<ResourceArchive?> Read(Hash hash, CancellationToken cancellationToken)
    {
        if (_archives.TryGetValue(hash, out var archive)) return archive;
        if (!await fileStore.HaveFile(hash)) return null;

        try
        {
            await using var stream = await fileStore.GetFileStream(hash, cancellationToken);
            return _archives[hash] = await readArchive(stream, cancellationToken);
        }
        catch (InvalidDataException e)
        {
            SetDamaged(hash, e);
            return null;
        }
    }

    private void SetDamaged(Hash hash, InvalidDataException exception)
    {
        logger.LogWarning(exception, "Can't check the conflicts of the archive with the hash {Hash}", hash);
        _archives[hash] = null;
    }
}
