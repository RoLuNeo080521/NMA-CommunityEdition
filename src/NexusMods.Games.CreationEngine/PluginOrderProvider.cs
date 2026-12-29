using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.CreationEngine.Abstractions;
using NexusMods.Games.CreationEngine.Loot;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine;

/// <summary>
/// The conflicts between the plugins of the mods, and their order according to their masters and to LOOT.
/// </summary>
/// <remarks>
/// It follows the main steps of LOOT, see https://github.com/loot/libloot/blob/master/docs/api/sorting.rst: first the
/// masters, then the rules for precise plugins, then the ones for groups of plugins, and finally the number of records.
/// Only the plugins in conflict are compared: the order of the others makes no difference in the game.
/// </remarks>
internal sealed class PluginOrderProvider(PluginConflictFinder conflictFinder, LootMasterlists masterlists) : IModOrderProvider
{
    public async Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        if (loadout.InstallationInstance.Game is not ICreationEngineGame game) return ModOrderInfo.Empty;

        var plugins = await conflictFinder.GetPluginsInLoadOrder(loadout, syncTree, cancellationToken);
        if (plugins.Length < 2) return ModOrderInfo.Empty;

        // The game loads the masters first, whatever the order of the mods
        var pluginConflicts = (await conflictFinder.FindConflicts(plugins, cancellationToken))
            .Where(conflict => conflict.Winner.File.IsMaster == conflict.Loser.File.IsMaster)
            .ToArray();
        var conflicts = pluginConflicts.Select(conflict => CreateConflict(conflict.Winner, conflict.Loser, conflict.Records.Count));
        var rules = GetMasterRules(plugins);

        var masterlist = await masterlists.Get(game.LootName, cancellationToken);
        if (masterlist is null) return new ModOrderInfo(conflicts.ToArray(), rules.ToArray(), ["The recommendations of LOOT couldn't be downloaded, so most plugins weren't checked."]);

        var metadata = plugins.ToDictionary(plugin => plugin.File.ModKey, plugin => masterlist.GetPlugin(plugin.File.FileName.ToString()));
        var lootRules = GetLootRules(plugins, metadata).ToArray();
        return new ModOrderInfo(
            Conflicts: [..conflicts, ..lootRules.Select(row => row.CurrentOrder)],
            Rules: [..rules, ..lootRules.Select(row => row.Rule), ..GetConflictRules(pluginConflicts, masterlist, metadata)],
            Warnings: []
        );
    }

    private static ModOrderConflict CreateConflict(ModPlugin winner, ModPlugin loser, int numRecords)
        => new(winner.Mod, loser.Mod, numRecords, Unit: "record");

    private static ModOrderRule CreateRule(ModPlugin winner, ModPlugin loser, ModOrderReason reason, string explanation)
        => new(winner.Mod, loser.Mod, reason, explanation);

    /// <summary>
    /// The load order already follows these rules. They are for the other files of the mods.
    /// </summary>
    private static IEnumerable<ModOrderRule> GetMasterRules(ModPlugin[] plugins)
    {
        var pluginsByKey = plugins.ToDictionary(plugin => plugin.File.ModKey);
        foreach (var plugin in plugins)
        {
            foreach (var key in plugin.Content.Masters)
            {
                if (!pluginsByKey.TryGetValue(key, out var master) || master.Mod == plugin.Mod) continue;
                yield return CreateRule(plugin, master, ModOrderReason.RequiredPlugin, $"{plugin.File.FileName} requires {master.File.FileName}.");
            }
        }
    }

    /// <summary>
    /// The rules of LOOT about precise plugins. They matter even if the plugins have no record in common.
    /// </summary>
    private static IEnumerable<(ModOrderRule Rule, ModOrderConflict CurrentOrder)> GetLootRules(ModPlugin[] plugins, Dictionary<ModKey, LootMasterlist.Plugin> metadata)
    {
        var positions = plugins.Index().ToDictionary(row => row.Item.File.FileName.ToString(), row => row.Index, StringComparer.OrdinalIgnoreCase);
        var isMaster = plugins.ToDictionary(plugin => plugin.File.FileName.ToString(), plugin => plugin.File.IsMaster, StringComparer.OrdinalIgnoreCase);

        foreach (var (position, plugin) in plugins.Index())
        {
            foreach (var (fileName, condition) in metadata[plugin.File.ModKey].After)
            {
                if (!positions.TryGetValue(fileName, out var otherPosition)) continue;
                var other = plugins[otherPosition];
                if (other.Mod == plugin.Mod || other.File.IsMaster != plugin.File.IsMaster) continue;
                if (condition is not null && LootCondition.Evaluate(condition, isMaster) != true) continue;

                yield return (
                    CreateRule(plugin, other, ModOrderReason.CommunityRule, $"LOOT loads {plugin.File.FileName} after {other.File.FileName}."),
                    position > otherPosition ? CreateConflict(plugin, other, numRecords: 0) : CreateConflict(other, plugin, numRecords: 0)
                );
            }
        }
    }

    /// <summary>
    /// The rules for the plugins that change the same records.
    /// </summary>
    private static IEnumerable<ModOrderRule> GetConflictRules(PluginConflict[] conflicts, LootMasterlist masterlist, Dictionary<ModKey, LootMasterlist.Plugin> metadata)
    {
        foreach (var (winner, loser, _) in conflicts)
        {
            if (winner.Content.Masters.Contains(loser.File.ModKey)) continue;

            var winnerGroup = metadata[winner.File.ModKey].Group;
            var loserGroup = metadata[loser.File.ModKey].Group;
            if (masterlist.IsGroupAfter(winnerGroup, loserGroup)) yield return CreateGroupRule(winner, winnerGroup, loser, loserGroup);
            else if (masterlist.IsGroupAfter(loserGroup, winnerGroup)) yield return CreateGroupRule(loser, loserGroup, winner, winnerGroup);
            else if (winner.Content.Records.Count < loser.Content.Records.Count) yield return CreateSizeRule(winner, loser);
            else if (loser.Content.Records.Count < winner.Content.Records.Count) yield return CreateSizeRule(loser, winner);
        }

        static ModOrderRule CreateGroupRule(ModPlugin plugin, string group, ModPlugin other, string otherGroup)
            => CreateRule(plugin, other, ModOrderReason.CommunityGroup, $"LOOT loads {plugin.File.FileName} ({group}) after {other.File.FileName} ({otherGroup}).");

        static ModOrderRule CreateSizeRule(ModPlugin plugin, ModPlugin other)
            => CreateRule(plugin, other, ModOrderReason.MoreSpecific, $"{plugin.File.FileName} changes fewer records than {other.File.FileName}: {plugin.Content.Records.Count} instead of {other.Content.Records.Count}.");
    }
}
