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

    /// <summary>
    /// Returns the pairs of mods in conflict, the ones with the most resources first.
    /// </summary>
    /// <param name="files">The archives in the order of priority: the game uses the resource of the first one that has it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<ModConflict[]> FindConflicts(IEnumerable<ModArchive> files, CancellationToken cancellationToken)
        => (await FindSharedResources(files.ToArray(), cancellationToken)).GetConflicts();

    /// <summary>
    /// Finds the resources that several mods have.
    /// </summary>
    /// <param name="files">The archives in the order of priority: the game uses the resource of the first one that has it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<SharedResources> FindSharedResources(ModArchive[] files, CancellationToken cancellationToken)
    {
        var archives = new ResourceArchive?[files.Length];
        var holders = new Dictionary<ulong, List<int>>();
        for (var i = 0; i < files.Length; i++)
        {
            archives[i] = await Read(files[i].Hash, cancellationToken);
            foreach (var resource in archives[i]?.Resources ?? [])
            {
                if (holders.TryGetValue(resource, out var others)) others.Add(i);
                else holders[resource] = [i];
            }
        }

        var shared = holders.Where(row => row.Value.Count > 1 && row.Value.Any(i => files[i].Mod != files[row.Value[0]].Mod)).ToArray();

        // Many mods come with the same resources, like the ones of a common base: they aren't in conflict. Their sizes
        // are already known, and only the resources with the same ones have to be read.
        var toRead = shared
            .SelectMany(row => row.Value
                .Where(i => row.Value.Any(other => files[other].Hash != files[i].Hash && archives[i]!.HasSameSizes(archives[other]!, row.Key)))
                .Select(i => (files[i].Hash, Archive: archives[i]!, Resource: row.Key))
            )
            .GroupBy(row => (row.Hash, row.Archive), row => row.Resource);

        var damaged = new HashSet<Hash>();
        foreach (var group in toRead)
        {
            try
            {
                await group.Key.Archive.ReadFingerprints(group.Distinct(), () => fileStore.GetFileStream(group.Key.Hash, cancellationToken), cancellationToken);
            }
            catch (InvalidDataException e)
            {
                SetDamaged(group.Key.Hash, e);
                damaged.Add(group.Key.Hash);
            }
        }

        return new SharedResources(files, shared
            .Select(row => GetVersions(row.Key, row.Value.Where(i => !damaged.Contains(files[i].Hash))))
            .Where(row => row.Length > 1)
        );

        SharedResources.Holder[] GetVersions(ulong resource, IEnumerable<int> holdersOfResource)
        {
            var versions = new List<int>();
            return holdersOfResource.Select(i =>
            {
                var version = versions.FindIndex(other => files[other].Hash == files[i].Hash
                    || (archives[i]!.HasSameSizes(archives[other]!, resource) && archives[i]!.HasSameFingerprint(archives[other]!, resource)));
                if (version == -1)
                {
                    version = versions.Count;
                    versions.Add(i);
                }

                return new SharedResources.Holder(i, version);
            }).ToArray();
        }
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
