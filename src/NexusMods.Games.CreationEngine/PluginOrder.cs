using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Sorting;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine;

/// <summary>
/// The order of the plugins in <c>Plugins.txt</c>. When plugins change the same record, the game uses the last one.
/// </summary>
internal static class PluginOrder
{
    /// <param name="Item">The file of the plugin in the loadout. Default for a plugin of the game.</param>
    public readonly record struct Plugin(RelativePath FileName, ModKey ModKey, PluginRecords Content, EntityId Item)
    {
        /// <summary>
        /// Whether the game loads the plugin before the ones that aren't masters, whatever their order.
        /// </summary>
        public bool IsMaster => Content.IsMaster || FileName.Extension != KnownCEExtensions.ESP;
    }

    /// <summary>
    /// Sorts the plugins: they come after their masters, and the ones that no rule separates follow the priority of
    /// their mods. The last one wins, as the mod with the highest priority does for files.
    /// </summary>
    public static Plugin[] Sort(Loadout.ReadOnly loadout, IEnumerable<Plugin> plugins)
    {
        var pluginsByKey = plugins.DistinctBy(plugin => plugin.ModKey).ToDictionary(plugin => plugin.ModKey);
        var priorities = GetPriorities(loadout, pluginsByKey.Values);

        var preferredOrder = pluginsByKey.Values
            .OrderBy(plugin => plugin.FileName.Extension == KnownCEExtensions.ESM ? 0 : plugin.FileName.Extension == KnownCEExtensions.ESL ? 1 : plugin.IsMaster ? 2 : 3)
            .ThenBy(plugin => priorities[plugin.ModKey])
            .ThenBy(plugin => plugin.FileName.ToString(), StringComparer.OrdinalIgnoreCase)
            .Select(plugin => plugin.ModKey)
            .ToArray();

        // Missing masters are ignored here, the health check reports them
        var rules = pluginsByKey.Values.SelectMany(plugin => plugin.Content.Masters.Select(master => (Before: master, After: plugin.ModKey)));
        return StableOrder.Sort(preferredOrder, rules).Select(key => pluginsByKey[key]).ToArray();
    }

    private static Dictionary<ModKey, ulong> GetPriorities(Loadout.ReadOnly loadout, IEnumerable<Plugin> plugins)
    {
        var modPriorities = LoadoutItemGroupPriority
            .FindByLoadout(loadout.Db, loadout)
            .ToDictionary(priority => priority.TargetId.Value, priority => priority.Priority.Value);

        return plugins.ToDictionary(plugin => plugin.ModKey, plugin =>
        {
            // The plugins of the game come first
            if (plugin.Item == default(EntityId)) return ulong.MinValue;

            // External changes have no priority: they win over all the mods
            var mod = LoadoutItem.Load(loadout.Db, plugin.Item).ParentId;
            return modPriorities.TryGetValue(mod, out var priority) ? priority + 1 : ulong.MaxValue;
        });
    }
}
