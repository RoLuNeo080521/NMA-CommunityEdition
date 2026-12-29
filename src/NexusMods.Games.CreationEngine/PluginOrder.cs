using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Sorting;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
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
    public readonly record struct Plugin(RelativePath FileName, ModKey ModKey, IReadOnlyCollection<ModKey> Masters, EntityId Item);

    /// <summary>
    /// Sorts the plugins: they come after their masters, and the ones that no rule separates follow the priority of
    /// their mods. The last one wins, as the mod with the highest priority does for files.
    /// </summary>
    public static IReadOnlyList<Plugin> Sort(ISorter sorter, Loadout.ReadOnly loadout, IEnumerable<Plugin> plugins)
    {
        var pluginsByKey = plugins.ToDictionary(plugin => plugin.ModKey);
        if (pluginsByKey.Count == 0) return [];

        var priorities = GetPriorities(loadout, pluginsByKey.Values);

        // The sorter has no order of its own: without the comparer, it changes each time the app starts
        var comparer = Comparer<ModKey>.Create((a, b) =>
        {
            var byPriority = priorities[a].CompareTo(priorities[b]);
            return byPriority != 0 ? byPriority : string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
        });

        return sorter.Sort(pluginsByKey.Values.ToList(), plugin => plugin.ModKey, plugin => CreateRules(plugin, pluginsByKey), comparer).ToArray();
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

    private static List<ISortRule<Plugin, ModKey>> CreateRules(Plugin plugin, Dictionary<ModKey, Plugin> allPlugins)
    {
        // Skip missing masters here, we'll catch that in diagnostics
        var rules = plugin.Masters
            .Where(allPlugins.ContainsKey)
            .Select(After)
            .ToList();

        // ESLs should come after ESMs, and ESPs after ESMs and ESLs
        var extension = plugin.FileName.Extension;
        if (extension == KnownCEExtensions.ESL || extension == KnownCEExtensions.ESP)
        {
            rules.AddRange(allPlugins.Values
                .Where(other => other.FileName.Extension == KnownCEExtensions.ESM || (extension == KnownCEExtensions.ESP && other.FileName.Extension == KnownCEExtensions.ESL))
                .Select(other => After(other.ModKey))
            );
        }

        return rules;

        static ISortRule<Plugin, ModKey> After(ModKey other) => new After<Plugin, ModKey> { Other = other };
    }
}
