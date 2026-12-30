using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Extensions;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.RedEngine.Cyberpunk2077.Archives;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Hashing.xxHash3;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

/// <summary>
/// The conflicts between the archives of the mods. Their order depends on their names instead of the priority of the mods,
/// so the app renames them.
/// </summary>
internal sealed partial class ArchiveOrderProvider(ArchiveConflictsEmitter emitter, IFileStore fileStore) : IModOrderProvider
{
    /// <summary>
    /// The scripts that can look for an archive, for instance with ModArchiveExists("some.archive") in Cyber Engine Tweaks.
    /// </summary>
    private static readonly Extension[] ScriptExtensions = [new(".lua"), new(".reds")];

    [GeneratedRegex("""[^"'/\\\r\n]+\.archive\b""", RegexOptions.IgnoreCase)]
    private static partial Regex ArchiveNameRegex { get; }

    /// <summary>
    /// The archives that the scripts already read look for, by the hash of the script.
    /// </summary>
    private readonly ConcurrentDictionary<Hash, string[]> _archivesInScripts = new();

    public async Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        if (loadout.InstallationInstance.Game is not Cyberpunk2077Game) return ModOrderInfo.Empty;

        var files = await emitter.GetArchivesInLoadOrder(loadout, syncTree, cancellationToken);
        var resources = await emitter.FindSharedResources(files, cancellationToken);
        var conflicts = resources.GetConflicts();
        if (conflicts.Length == 0) return ModOrderInfo.Empty;

        var archives = files
            .Select(file => new ArchiveNameOrder.Archive(
                Mod: file.Mod,
                File: LoadoutItemWithTargetPathId.From(file.File.EntityId),
                file.Path,
                OriginalName: GetOriginalName(LoadoutItem.Load(loadout.Db, file.File.EntityId), file.Path),
                file.IsRedMod
            ))
            .ToArray();

        // The archives of the disabled mods, and the ones that another mod replaces
        var loadedFiles = files.Select(file => file.File.EntityId).ToHashSet();
        var otherArchives = LoadoutItem.FindByLoadout(loadout.Db, loadout)
            .OfTypeLoadoutItemWithTargetPath()
            .Where(file => ArchiveConflictsEmitter.IsNamedArchive(file.TargetPath) && !loadedFiles.Contains(file.Id))
            .ToArray();
        var otherNames = GetNames(otherArchives);
        var replacedNames = GetNames(otherArchives.Where(file => file.AsLoadoutItem().IsEnabled()));

        var nameOrder = new ArchiveNameOrder(archives, resources, otherNames);
        var hasArchiveOrder = await emitter.HasArchiveOrder(syncTree, cancellationToken);
        var neededNames = await GetNeededNames(syncTree, cancellationToken);

        return ModOrderInfo.Empty with
        {
            Conflicts = conflicts.Select(conflict =>
            {
                var pairs = resources.GetArchivesInConflict(conflict.Winner, conflict.Loser)
                    .Select(pair => (Winner: archives[pair.Winner], Loser: archives[pair.Loser]))
                    .ToArray();
                var manualFix = GetManualFix(pairs, LoadoutItem.Load(loadout.Db, conflict.Loser).Name);
                return new ModOrderConflict(conflict.Winner, conflict.Loser, conflict.Count, Unit: "resource", manualFix, FileOrder: manualFix is null ? nameOrder : null);
            }).ToArray(),
        };

        string? GetManualFix((ArchiveNameOrder.Archive Winner, ArchiveNameOrder.Archive Loser)[] pairs, string name)
        {
            if (pairs.All(pair => pair.Winner.IsRedMod && pair.Loser.IsRedMod)) return $"Move {name} up in the REDmod Load Order: the first REDmod wins.";
            if (pairs.Any(pair => pair.Loser.IsRedMod)) return $"{name} is a REDmod, and the game loads them after the other mods. Look for another version of one of these mods.";
            if (hasArchiveOrder) return "The modlist.txt file in archive/pc/mod sets the order of the archives. Delete it to let the app change the order, or edit it.";

            var losers = pairs.Select(pair => pair.Loser.Path.FileName.ToString()).ToArray();
            if (losers.FirstOrDefault(replacedNames.Contains) is { } replacedName) return $"Another mod also has {replacedName}. Disable one of them to let the app change the order.";
            if (losers.FirstOrDefault(neededNames.Contains) is { } neededName) return $"The app can't rename {neededName} to change it: a script looks for this name.";
            return null;
        }

        static HashSet<string> GetNames(IEnumerable<LoadoutItemWithTargetPath.ReadOnly> archives)
            => archives.Select(file => ((GamePath)file.TargetPath).FileName.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The installers name a file after the one of the author, and the app never changes it.
    /// </summary>
    private static string GetOriginalName(LoadoutItem.ReadOnly file, GamePath path)
    {
        var name = RelativePath.FromUnsanitizedInput(file.Name).FileName.ToString();
        return name.EndsWith(".archive", StringComparison.OrdinalIgnoreCase) ? name : path.FileName.ToString();
    }

    /// <summary>
    /// The names of the archives that something else looks for.
    /// </summary>
    private async Task<HashSet<string>> GetNeededNames(IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        // The health check knows some mods by their archive
        var names = PatternDefinitions.Definitions
            .SelectMany(pattern => pattern.DependencyPaths)
            .Select(path => path.FileName.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, node) in syncTree)
        {
            if (!ScriptExtensions.Contains(path.Extension)) continue;
            if (node is not { HaveLoadout: true, SourceItemType: LoadoutSourceItemType.Loadout }) continue;
            names.UnionWith(await GetArchivesInScript(node.Loadout.Hash, cancellationToken));
        }

        return names;
    }

    private async Task<string[]> GetArchivesInScript(Hash hash, CancellationToken cancellationToken)
    {
        if (_archivesInScripts.TryGetValue(hash, out var archives)) return archives;
        if (!await fileStore.HaveFile(hash)) return [];

        var content = Encoding.UTF8.GetString(await fileStore.Load(hash, cancellationToken));
        return _archivesInScripts[hash] = ArchiveNameRegex.Matches(content).Select(match => match.Value.Trim()).Distinct().ToArray();
    }
}
