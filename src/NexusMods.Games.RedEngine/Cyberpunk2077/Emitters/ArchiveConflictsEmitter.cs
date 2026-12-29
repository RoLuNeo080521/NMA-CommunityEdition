using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Text;
using DynamicData.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Games.RedEngine.Cyberpunk2077.Archives;
using NexusMods.Games.RedEngine.Cyberpunk2077.SortOrder;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;

/// <summary>
/// Lists the enabled mods that change the same resources of the game in their <c>.archive</c> files, with the one that
/// wins. The files of these mods have different names, so <see cref="FileConflictsEmitter"/> can't see these conflicts.
/// </summary>
public class ArchiveConflictsEmitter : ILoadoutDiagnosticEmitter
{
    private static readonly Extension ArchiveExtension = new(".archive");
    private static readonly GamePath ArchiveFolder = new(LocationId.Game, "archive/pc/mod");
    private static readonly GamePath ArchiveOrderFile = new(LocationId.Game, "archive/pc/mod/modlist.txt");
    private static readonly RelativePath RedModArchivesFolder = "archives";

    private readonly IServiceProvider _serviceProvider;
    private readonly IFileStore _fileStore;
    private readonly ILogger _logger;

    /// <summary>
    /// The archives already read, by the hash of the file. Null for a damaged one.
    /// </summary>
    private readonly ConcurrentDictionary<Hash, ResourceArchive?> _archives = new();

    /// <summary>
    /// An archive of the loadout.
    /// </summary>
    private readonly record struct ModArchive(EntityId Mod, Hash Hash, ResourceArchive Content);

    public ArchiveConflictsEmitter(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _fileStore = serviceProvider.GetRequiredService<IFileStore>();
        _logger = serviceProvider.GetRequiredService<ILogger<ArchiveConflictsEmitter>>();
    }

    public IAsyncEnumerable<Diagnostic> Diagnose(Loadout.ReadOnly loadout, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("This emitter needs the sync tree");
    }

    public async IAsyncEnumerable<Diagnostic> Diagnose(
        Loadout.ReadOnly loadout,
        FrozenDictionary<GamePath, SyncNode> syncTree,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();

        var archives = new List<ModArchive>();
        foreach (var node in await GetArchivesInLoadOrder(loadout, syncTree, cancellationToken))
        {
            var archive = await ReadArchive(node.Hash, cancellationToken);
            if (archive is null) continue;

            archives.Add(new ModArchive(LoadoutItem.Load(loadout.Db, node.EntityId).ParentId, node.Hash, archive));
        }

        var conflicts = await GetConflicts(archives, cancellationToken);
        if (conflicts.Length == 0) yield break;

        yield return Diagnostics.CreateArchiveConflicts(
            ModCount: ConflictList.CountMods(conflicts),
            Conflicts: ConflictList.Format(loadout, conflicts, unit: "resource")
        );
    }

    /// <summary>
    /// The archives the game loads, in its order.
    /// </summary>
    /// <remarks>
    /// The rules come from https://wiki.redmodding.org/cyberpunk-2077-modding/for-mod-users/users-modding-cyberpunk-2077/load-order:
    /// the archives of archive/pc/mod in the ASCII order of their names, then the REDmods. A modlist.txt changes the
    /// order of the archives: the listed ones load first, in the order of the list.
    /// </remarks>
    private async Task<IEnumerable<SyncNodePart>> GetArchivesInLoadOrder(
        Loadout.ReadOnly loadout,
        FrozenDictionary<GamePath, SyncNode> syncTree,
        CancellationToken cancellationToken)
    {
        var files = syncTree
            .Where(pair => pair.Key.LocationId == LocationId.Game
                           && pair.Key.Extension == ArchiveExtension
                           && pair.Value is { HaveLoadout: true, SourceItemType: LoadoutSourceItemType.Loadout })
            .ToArray();

        // The game doesn't look in the folders of archive/pc/mod
        var archives = files.Where(pair => pair.Key.Parent == ArchiveFolder).ToArray();
        var archiveOrder = await GetArchiveOrder(syncTree, cancellationToken);

        // mods/<REDmod>/archives/<archive>
        var redModArchives = files
            .Where(pair => pair.Key.InFolder(Constants.RedModInstallFolder))
            .Select(pair => (pair.Key, pair.Value, Parts: pair.Key.Path.Parts.ToArray()))
            .Where(file => file.Parts.Length > 3 && file.Parts[2] == RedModArchivesFolder)
            .ToArray();

        // REDmod only deploys the REDmods in this order
        var redModOrder = redModArchives.Length == 0
            ? []
            : ToOrder(_serviceProvider.GetRequiredService<RedModSortOrderVariety>().GetRedModOrder(loadout, Optional.None<CollectionGroupId>(), loadout.Db));

        return archives
            .OrderBy(pair => archiveOrder.GetValueOrDefault(pair.Key.FileName.ToString(), int.MaxValue))
            .ThenBy(pair => pair.Key.FileName.ToString(), StringComparer.Ordinal)
            .Select(pair => pair.Value.Loadout)
            .Concat(redModArchives
                .Where(file => redModOrder.ContainsKey(file.Parts[1].ToString()))
                .OrderBy(file => redModOrder[file.Parts[1].ToString()])
                .ThenBy(file => file.Key.Path.ToString(), StringComparer.Ordinal)
                .Select(file => file.Value.Loadout)
            );
    }

    private async Task<Dictionary<string, int>> GetArchiveOrder(FrozenDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        if (!syncTree.TryGetValue(ArchiveOrderFile, out var node) || !node.HaveLoadout) return [];
        if (!await _fileStore.HaveFile(node.Loadout.Hash)) return [];

        var content = await _fileStore.Load(node.Loadout.Hash, cancellationToken);
        return ToOrder(Encoding.UTF8.GetString(content).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    private static Dictionary<string, int> ToOrder(IEnumerable<string> names)
    {
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names) order.TryAdd(name, order.Count);
        return order;
    }

    private async Task<ResourceArchive?> ReadArchive(Hash hash, CancellationToken cancellationToken)
    {
        if (_archives.TryGetValue(hash, out var archive)) return archive;
        if (!await _fileStore.HaveFile(hash)) return null;

        try
        {
            await using var stream = await _fileStore.GetFileStream(hash, cancellationToken);
            archive = await ResourceArchive.ReadAsync(stream, cancellationToken);
        }
        catch (InvalidDataException e)
        {
            _logger.LogWarning(e, "Can't check the conflicts of the archive with the hash {Hash}", hash);
        }

        _archives[hash] = archive;
        return archive;
    }

    /// <summary>
    /// The pairs of mods in conflict, the ones with the most resources first.
    /// </summary>
    private async Task<(EntityId Winner, EntityId Loser, long NumResources)[]> GetConflicts(List<ModArchive> archives, CancellationToken cancellationToken)
    {
        // The game uses the resource of the first archive that has it
        var winners = new Dictionary<ulong, ModArchive>();
        var shared = new List<(ModArchive Winner, ModArchive Loser, ulong Resource)>();
        foreach (var archive in archives)
        {
            foreach (var resource in archive.Content.Resources)
            {
                if (winners.TryAdd(resource, archive)) continue;

                var winner = winners[resource];
                if (winner.Mod != archive.Mod && winner.Hash != archive.Hash) shared.Add((winner, archive, resource));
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
            var hash = group.Key.Hash;
            try
            {
                await group.Key.Content.ReadFingerprints(group.Distinct(), () => _fileStore.GetFileStream(hash, cancellationToken), cancellationToken);
            }
            catch (InvalidDataException e)
            {
                _logger.LogWarning(e, "Can't check the conflicts of the archive with the hash {Hash}", hash);
                _archives[hash] = null;
                damaged.Add(hash);
            }
        }

        return shared
            .Where(row => !damaged.Contains(row.Winner.Hash) && !damaged.Contains(row.Loser.Hash))
            .Where(row => !sameSizes.Contains(row) || !row.Winner.Content.HasSameFingerprint(row.Loser.Content, row.Resource))
            .GroupBy(row => (Winner: row.Winner.Mod, Loser: row.Loser.Mod))
            .Select(group => (group.Key.Winner, group.Key.Loser, NumResources: (long)group.Select(row => row.Resource).Distinct().Count()))
            .OrderByDescending(conflict => conflict.NumResources)
            .ThenBy(conflict => conflict.Winner)
            .ThenBy(conflict => conflict.Loser)
            .ToArray();
    }
}
