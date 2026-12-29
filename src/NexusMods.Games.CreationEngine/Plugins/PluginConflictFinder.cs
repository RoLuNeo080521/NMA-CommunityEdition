using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine.Plugins;

/// <summary>
/// A plugin of an enabled mod.
/// </summary>
internal readonly record struct ModPlugin(PluginOrder.Plugin File, EntityId Mod, Hash Hash, Size Size)
{
    public PluginRecords Content => File.Content;
}

/// <summary>
/// Two plugins of different mods that have different versions of the same records.
/// </summary>
/// <param name="Winner">The plugin that the game loads last.</param>
/// <param name="Records">The IDs of the records, see <see cref="PluginRecords.Records"/>.</param>
internal readonly record struct PluginConflict(ModPlugin Winner, ModPlugin Loser, IReadOnlyCollection<ulong> Records);

/// <summary>
/// Finds the records that the enabled mods change differently in their plugins.
/// </summary>
internal sealed class PluginConflictFinder(PluginReader pluginReader, IStreamSourceDispatcher streamSource, ILogger<PluginConflictFinder> logger)
{
    /// <summary>
    /// The records that differ between two plugins already compared.
    /// </summary>
    private readonly ConcurrentDictionary<(Hash Winner, Hash Loser), HashSet<ulong>> _differentRecords = new();

    /// <summary>
    /// The plugins whose records turned out to be damaged when comparing them.
    /// </summary>
    private readonly ConcurrentDictionary<Hash, bool> _damagedPlugins = new();

    /// <summary>
    /// Finds the conflicts between plugins.
    /// </summary>
    /// <param name="plugins">The plugins, see <see cref="GetPluginsInLoadOrder"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<PluginConflict[]> FindConflicts(ModPlugin[] plugins, CancellationToken cancellationToken)
    {
        var sharedRecords = GetSharedRecords(plugins).ToArray();
        await CompareRecords(sharedRecords.Select(row => (row.Winner, row.Loser)), cancellationToken);

        return sharedRecords
            .Select(row => _differentRecords.TryGetValue((row.Winner.Hash, row.Loser.Hash), out var differentRecords)
                ? row with { Records = row.Records.Where(differentRecords.Contains).ToArray() }
                : row with { Records = [] })
            .Where(row => row.Records.Count > 0)
            .ToArray();
    }

    /// <summary>
    /// The plugins of the mods, in the order in which the game loads them.
    /// </summary>
    public async Task<ModPlugin[]> GetPluginsInLoadOrder(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        var plugins = new Dictionary<ModKey, ModPlugin>();
        foreach (var (path, node) in syncTree)
        {
            if (path.Parent != KnownPaths.Data || !KnownCEExtensions.PluginFiles.Contains(path.Extension) || !node.HaveLoadout) continue;
            if (!ModKey.TryFromFileName(path.FileName.ToString(), out var key)) continue;

            // The plugins of the game always come first, but the order of the others depends on them
            var isMod = node.SourceItemType == LoadoutSourceItemType.Loadout;
            var (content, _) = await pluginReader.Read(node.Loadout.Hash, onlyHeader: !isMod, cancellationToken);
            if (content is null || _damagedPlugins.ContainsKey(node.Loadout.Hash)) continue;

            var item = isMod ? node.Loadout.EntityId : default(EntityId);
            plugins[key] = new ModPlugin(
                File: new PluginOrder.Plugin(path.FileName, key, content, item),
                Mod: isMod ? LoadoutItem.Load(loadout.Db, item).ParentId : default(EntityId),
                Hash: node.Loadout.Hash,
                Size: node.Loadout.Size
            );
        }

        // The game loads all the masters before the other plugins
        return PluginOrder.Sort(loadout, plugins.Values.Select(plugin => plugin.File))
            .OrderBy(file => file.IsMaster ? 0 : 1)
            .Select(file => plugins[file.ModKey])
            .Where(plugin => plugin.Mod != default(EntityId))
            .ToArray();
    }

    /// <summary>
    /// The records that several mods have, for each plugin that wins and each one that loses its version.
    /// </summary>
    private static IEnumerable<PluginConflict> GetSharedRecords(ModPlugin[] plugins)
    {
        var patches = plugins
            .SelectMany(plugin => plugin.Content.Masters.Select(master => (Master: master, plugin.Content)))
            .ToLookup(row => row.Master, row => row.Content);

        var result = new Dictionary<(int Winner, int Loser), List<ulong>>();
        var winners = new Dictionary<ulong, int>();
        for (var i = plugins.Length - 1; i >= 0; i--)
        {
            var plugin = plugins[i];
            foreach (var record in plugin.Content.Records)
            {
                if (winners.TryAdd(record, i)) continue;

                var winner = winners[record];
                if (plugins[winner].Mod == plugin.Mod || plugins[winner].Hash == plugin.Hash) continue;

                // A plugin that has this one as a master was made for it, like a patch: it knows what it replaces
                if (patches[plugin.File.ModKey].Any(patch => patch.HasRecord(record))) continue;

                if (!result.TryGetValue((winner, i), out var records)) result[(winner, i)] = records = [];
                records.Add(record);
            }
        }

        return result.Select(row => new PluginConflict(plugins[row.Key.Winner], plugins[row.Key.Loser], row.Value));
    }

    /// <summary>
    /// Fills <see cref="_differentRecords"/> for these plugins. The ones that are damaged are left out.
    /// </summary>
    private async Task CompareRecords(IEnumerable<(ModPlugin Winner, ModPlugin Loser)> pairs, CancellationToken cancellationToken)
    {
        // Reading a large plugin takes time: it's done once for all the smaller ones to compare with it
        var groups = pairs
            .Where(pair => !_differentRecords.ContainsKey((pair.Winner.Hash, pair.Loser.Hash)))
            .GroupBy(pair => pair.Winner.Size > pair.Loser.Size ? pair.Winner : pair.Loser);

        foreach (var group in groups)
        {
            var large = group.Key;
            var others = group
                .Select(pair => (Pair: pair, Plugin: pair.Winner == large ? pair.Loser : pair.Winner))
                .Select(row => (row.Pair, row.Plugin, Records: row.Plugin.Content.Records.Where(large.Content.HasRecord).ToArray()))
                .ToArray();

            var largeContents = await ReadContents(large, others.SelectMany(other => other.Records).Distinct(), cancellationToken);
            if (largeContents is null) continue;

            foreach (var (pair, plugin, records) in others)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var contents = await ReadContents(plugin, records, cancellationToken);
                if (contents is null) continue;

                _differentRecords[(pair.Winner.Hash, pair.Loser.Hash)] = records
                    .Where(record => !PluginRecords.IsSame(plugin.Content, contents[record], large.Content, largeContents[record]))
                    .ToHashSet();
            }
        }
    }

    private async Task<Dictionary<ulong, PluginRecords.RecordContent>?> ReadContents(ModPlugin plugin, IEnumerable<ulong> records, CancellationToken cancellationToken)
    {
        if (_damagedPlugins.ContainsKey(plugin.Hash)) return null;

        await using var stream = await streamSource.OpenAsync(plugin.Hash, cancellationToken);
        if (stream is null) return null;

        try
        {
            return plugin.Content.ReadContents(stream, records);
        }
        catch (InvalidDataException e)
        {
            logger.LogWarning(e, "Can't check the conflicts of the plugin {Name}", plugin.File.FileName);
            _damagedPlugins[plugin.Hash] = true;
            return null;
        }
    }
}
