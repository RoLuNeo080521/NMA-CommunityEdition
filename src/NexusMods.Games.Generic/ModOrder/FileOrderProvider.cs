using NexusMods.Abstractions.Collections;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Abstractions.NexusModsLibrary;
using NexusMods.Abstractions.NexusModsLibrary.Models;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.ModOrder;

/// <summary>
/// The conflicts between mods that have the same files, the rules of the collections about them, and the mods that do
/// nothing because of them.
/// </summary>
internal sealed class FileOrderProvider : IModOrderProvider
{
    public Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        var db = loadout.Db;
        var conflicts = db.Connection.Query<(EntityId Winner, EntityId Loser, long NumFiles)>(
            $"SELECT Winner, Loser, NumFiles FROM synchronizer.ConflictingGroups({db}) WHERE Loadout = {loadout.LoadoutId}"
        ).ToArray();

        return Task.FromResult(new ModOrderInfo(
            Conflicts: conflicts.Select(conflict => new ModOrderConflict(conflict.Winner, conflict.Loser, conflict.NumFiles, Unit: "file")).ToArray(),
            Rules: [..GetCollectionRules(loadout), ..GetHiddenMods(loadout, conflicts)],
            Warnings: []
        ));
    }

    private static IEnumerable<ModOrderRule> GetCollectionRules(Loadout.ReadOnly loadout)
    {
        var db = loadout.Db;
        var rules = db.Connection.Query<(EntityId Source, EntityId Other, EntityId Collection, int RuleType)>(
            $"SELECT Source, Other, Parent, RuleType FROM loadouts.CollectionRulesOnItems({db})"
        );

        foreach (var (source, other, collection, ruleType) in rules)
        {
            if (LoadoutItem.Load(db, collection).LoadoutId != loadout.LoadoutId) continue;

            // The mods that come after others win
            var (winner, loser) = (CollectionDownloadRuleType)ruleType == CollectionDownloadRuleType.After ? (source, other) : (other, source);
            yield return new ModOrderRule(winner, loser, ModOrderReason.Collection, $"It's a rule of the collection {GetName(collection)}.");
        }

        yield break;

        string GetName(EntityId id) => LoadoutItem.Load(db, id).Name;
    }

    /// <summary>
    /// The mods whose files are all replaced by a larger mod.
    /// </summary>
    private static IEnumerable<ModOrderRule> GetHiddenMods(Loadout.ReadOnly loadout, IReadOnlyCollection<(EntityId Winner, EntityId Loser, long NumFiles)> conflicts)
    {
        if (conflicts.Count == 0) yield break;

        var db = loadout.Db;
        var numFiles = db.Connection.Query<(EntityId Mod, long NumFiles)>(
            $"""
             SELECT Parent, count(*)
             FROM synchronizer.LeafLoadoutItems({db})
             WHERE Loadout = {loadout.LoadoutId} AND IsEnabled
             GROUP BY Parent
             """
        ).ToDictionary(row => row.Mod, row => row.NumFiles);

        foreach (var (winner, loser, numReplaced) in conflicts)
        {
            if (numReplaced < numFiles[loser] || numFiles[winner] <= numFiles[loser]) continue;

            // Another version of the same mod is meant to replace it
            var (hidden, hidingMod) = (LoadoutItem.Load(db, loser), LoadoutItem.Load(db, winner));
            if (IsSameMod(hidden, hidingMod)) continue;

            yield return new ModOrderRule(loser, winner, ModOrderReason.Hidden, "It does nothing now: all its files are replaced.");
        }
    }

    private static bool IsSameMod(LoadoutItem.ReadOnly mod, LoadoutItem.ReadOnly other)
    {
        if (GetModPage(mod) is { } modPage && GetModPage(other) == modPage) return true;
        return GetNameWithoutVersion(mod.Name) == GetNameWithoutVersion(other.Name);

        // Like "Some Mod-123-1-0.zip" and "Some Mod-123-1-1.zip"
        static string GetNameWithoutVersion(string name) => new(name.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
    }

    private static EntityId? GetModPage(LoadoutItem.ReadOnly mod)
    {
        return mod.TryGetAsLoadoutItemGroup(out var group)
               && group.TryGetAsLibraryLinkedLoadoutItem(out var linkedItem)
               && linkedItem.LibraryItem.TryGetAsNexusModsLibraryItem(out var libraryItem)
            ? libraryItem.ModPageMetadataId.Value
            : null;
    }
}
