using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Games.RedEngine.Archives;
using NexusMods.Games.RedEngine.Witcher3.Archives;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Witcher3.Emitters;

/// <summary>
/// Lists the enabled mods that change the same scripts of the game, or the same files in their <c>.bundle</c> files, with
/// the one that wins. Each mod has its own folder, so <see cref="FileConflictsEmitter"/> can't see these conflicts.
/// </summary>
public class ModFolderConflictsEmitter : ILoadoutDiagnosticEmitter
{
    private static readonly GamePath ModsFolder = new(LocationId.Game, "Mods");
    private static readonly RelativePath ContentFolder = "content";
    private static readonly RelativePath ScriptsFolder = "scripts";
    private static readonly Extension ScriptExtension = new(".ws");
    private static readonly Extension BundleExtension = new(".bundle");

    /// <summary>
    /// The folder where Script Merger puts the files it made from the ones of the mods in conflict.
    /// </summary>
    private const string MergedFolder = "mod0000_MergedFiles";

    private readonly ResourceConflictFinder _bundleConflictFinder;

    /// <param name="Folder">The folder of the mod in Mods.</param>
    /// <param name="Path">The path in the content folder of the mod.</param>
    private readonly record struct ModFile(string Folder, RelativePath[] Path, EntityId Mod, Hash Hash)
    {
        public bool IsMerge => Folder.StartsWith(MergedFolder, StringComparison.OrdinalIgnoreCase);
    }

    public ModFolderConflictsEmitter(IServiceProvider serviceProvider)
    {
        _bundleConflictFinder = new ResourceConflictFinder(
            serviceProvider.GetRequiredService<IFileStore>(),
            serviceProvider.GetRequiredService<ILogger<ModFolderConflictsEmitter>>(),
            BundleReader.ReadAsync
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

        var scriptConflicts = FindScriptConflicts(loadout, syncTree);
        if (scriptConflicts.Length > 0)
        {
            yield return Diagnostics.CreateScriptConflicts(
                ModCount: ConflictList.CountMods(scriptConflicts),
                Conflicts: ConflictList.Format(loadout, scriptConflicts, unit: "script")
            );
        }

        var bundleConflicts = await FindBundleConflicts(loadout, syncTree, cancellationToken);
        if (bundleConflicts.Length > 0)
        {
            yield return Diagnostics.CreateBundleConflicts(
                ModCount: ConflictList.CountMods(bundleConflicts),
                Conflicts: ConflictList.Format(loadout, bundleConflicts, unit: "file")
            );
        }
    }

    internal static ModConflict[] FindScriptConflicts(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree)
        => GetScriptConflicts(GetFilesInLoadOrder(loadout, syncTree, ScriptExtension));

    internal Task<ModConflict[]> FindBundleConflicts(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        var bundles = GetFilesInLoadOrder(loadout, syncTree, BundleExtension);
        return _bundleConflictFinder.FindConflicts(
            bundles.Select(file => new ResourceConflictFinder.ModArchive(file.Mod, file.Hash, file.IsMerge)),
            cancellationToken
        );
    }

    /// <summary>
    /// The files of the mods with this extension. The ones the game uses first come first.
    /// </summary>
    /// <remarks>
    /// The order comes from WitcherScriptMerger/LoadOrder/LoadOrderComparer.cs in https://github.com/IDCs/WitcherScriptMerger:
    /// the game loads the folders of the mods in the ASCII order of their names in lower case.
    /// </remarks>
    private static ModFile[] GetFilesInLoadOrder(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, Extension extension)
    {
        return syncTree
            .Where(pair => pair.Key.Extension == extension
                           && pair.Key.InFolder(ModsFolder)
                           && pair.Value is { HaveLoadout: true, SourceItemType: LoadoutSourceItemType.Loadout })
            // Mods/<mod>/content/<file>
            .Select(pair => (Parts: pair.Key.Path.Parts.ToArray(), File: pair.Value.Loadout))
            .Where(row => row.Parts.Length > 3
                          && row.Parts[1].ToString().StartsWith("mod", StringComparison.OrdinalIgnoreCase)
                          && row.Parts[2] == ContentFolder)
            .Select(row => new ModFile(
                Folder: row.Parts[1].ToString().ToLowerInvariant(),
                Path: row.Parts[3..],
                Mod: LoadoutItem.Load(loadout.Db, row.File.EntityId).ParentId,
                Hash: row.File.Hash
            ))
            .OrderBy(file => file.Folder, StringComparer.Ordinal)
            .ThenBy(file => string.Join('/', file.Path).ToLowerInvariant(), StringComparer.Ordinal)
            .ToArray();
    }

    private static ModConflict[] GetScriptConflicts(IEnumerable<ModFile> scripts)
    {
        // The game uses the script of the first mod that has it, at the same place in its scripts folder
        var conflicts = scripts
            .Where(file => file.Path[0] == ScriptsFolder)
            .GroupBy(file => string.Join('/', file.Path[1..]), StringComparer.OrdinalIgnoreCase)
            .SelectMany(group =>
            {
                var winner = group.First();
                return group
                    .Where(file => !winner.IsMerge && file.Mod != winner.Mod && file.Hash != winner.Hash)
                    .Select(file => (winner.Mod, file.Mod, group.Key));
            });

        return ConflictList.GroupByMods(conflicts);
    }
}
