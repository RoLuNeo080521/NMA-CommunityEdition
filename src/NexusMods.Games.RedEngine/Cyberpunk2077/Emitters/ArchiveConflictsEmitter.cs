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
using NexusMods.Games.RedEngine.Archives;
using NexusMods.Games.RedEngine.Cyberpunk2077.Archives;
using NexusMods.Games.RedEngine.Cyberpunk2077.SortOrder;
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
    private readonly ResourceConflictFinder _conflictFinder;

    public ArchiveConflictsEmitter(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _fileStore = serviceProvider.GetRequiredService<IFileStore>();
        _conflictFinder = new ResourceConflictFinder(
            _fileStore,
            serviceProvider.GetRequiredService<ILogger<ArchiveConflictsEmitter>>(),
            RedArchiveReader.ReadAsync
        );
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

        var archives = await GetArchivesInLoadOrder(loadout, syncTree, cancellationToken);
        var conflicts = (await FindSharedResources(archives, cancellationToken)).GetConflicts();
        if (conflicts.Length == 0) yield break;

        yield return Diagnostics.CreateArchiveConflicts(
            ModCount: ConflictList.CountMods(conflicts),
            Conflicts: ConflictList.Format(loadout, conflicts, unit: "resource")
        );
    }

    /// <summary>
    /// An archive of a mod.
    /// </summary>
    /// <param name="IsRedMod">Whether it's in a REDmod. The order of the others depends on their names.</param>
    internal readonly record struct ArchiveFile(GamePath Path, SyncNodePart File, EntityId Mod, bool IsRedMod);

    /// <summary>
    /// Whether the game loads the archive in the order of its name. The ones in REDmods have another order.
    /// </summary>
    internal static bool IsNamedArchive(GamePath path) => path.Parent == ArchiveFolder && path.Extension == ArchiveExtension;

    /// <summary>
    /// Finds the resources that several mods have.
    /// </summary>
    internal Task<SharedResources> FindSharedResources(IEnumerable<ArchiveFile> archives, CancellationToken cancellationToken)
        => _conflictFinder.FindSharedResources(archives.Select(archive => new ResourceConflictFinder.ModArchive(archive.Mod, archive.File.Hash)).ToArray(), cancellationToken);

    /// <summary>
    /// Whether a modlist.txt sets the order of the archives, instead of their names.
    /// </summary>
    internal async Task<bool> HasArchiveOrder(IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
        => (await GetArchiveOrder(syncTree, cancellationToken)).Count > 0;

    /// <summary>
    /// The archives the game loads, in its order.
    /// </summary>
    /// <remarks>
    /// The rules come from https://wiki.redmodding.org/cyberpunk-2077-modding/for-mod-users/users-modding-cyberpunk-2077/load-order:
    /// the archives of archive/pc/mod in the ASCII order of their names, then the REDmods. A modlist.txt changes the
    /// order of the archives: the listed ones load first, in the order of the list.
    /// </remarks>
    internal async Task<ArchiveFile[]> GetArchivesInLoadOrder(
        Loadout.ReadOnly loadout,
        IReadOnlyDictionary<GamePath, SyncNode> syncTree,
        CancellationToken cancellationToken)
    {
        var files = syncTree
            .Where(pair => pair.Key.LocationId == LocationId.Game
                           && pair.Key.Extension == ArchiveExtension
                           && pair.Value is { HaveLoadout: true, SourceItemType: LoadoutSourceItemType.Loadout })
            .ToArray();

        // The game doesn't look in the folders of archive/pc/mod
        var archives = files.Where(pair => IsNamedArchive(pair.Key)).ToArray();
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
            .Select(pair => ToArchive(pair.Key, pair.Value, isRedMod: false))
            .Concat(redModArchives
                .Where(file => redModOrder.ContainsKey(file.Parts[1].ToString()))
                .OrderBy(file => redModOrder[file.Parts[1].ToString()])
                .ThenBy(file => file.Key.Path.ToString(), StringComparer.Ordinal)
                .Select(file => ToArchive(file.Key, file.Value, isRedMod: true))
            )
            .ToArray();

        ArchiveFile ToArchive(GamePath path, SyncNode node, bool isRedMod)
            => new(path, node.Loadout, LoadoutItem.Load(loadout.Db, node.Loadout.EntityId).ParentId.Value, isRedMod);
    }

    private async Task<Dictionary<string, int>> GetArchiveOrder(IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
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
}
