using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Sorting;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine.Emitters;

/// <summary>
/// Lists the enabled mods that change the same records in their plugins, with the one that wins. The plugins have
/// different names, so <see cref="FileConflictsEmitter"/> can't see these conflicts.
/// </summary>
public class PluginConflictsEmitter : ILoadoutDiagnosticEmitter
{
    private readonly IStreamSourceDispatcher _streamSource;
    private readonly ISorter _sorter;
    private readonly ILogger _logger;

    /// <summary>
    /// The plugins already read, by the hash of the file. Null for a damaged one.
    /// </summary>
    private readonly ConcurrentDictionary<(Hash Hash, bool OnlyHeader), PluginRecords?> _plugins = new();

    /// <summary>
    /// The records that differ between two plugins already compared.
    /// </summary>
    private readonly ConcurrentDictionary<(Hash Winner, Hash Loser), HashSet<ulong>> _differentRecords = new();

    private readonly record struct ModPlugin(PluginOrder.Plugin File, EntityId Mod, Hash Hash, Size Size, PluginRecords Content);

    public PluginConflictsEmitter(IServiceProvider serviceProvider)
    {
        _streamSource = serviceProvider.GetRequiredService<IStreamSourceDispatcher>();
        _sorter = serviceProvider.GetRequiredService<ISorter>();
        _logger = serviceProvider.GetRequiredService<ILogger<PluginConflictsEmitter>>();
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

        var plugins = await GetPluginsInLoadOrder(loadout, syncTree, cancellationToken);
        var sharedRecords = GetSharedRecords(plugins).ToArray();
        await CompareRecords(sharedRecords.Select(row => (row.Winner, row.Loser)), cancellationToken);

        var conflicts = ConflictList.GroupByMods(sharedRecords.SelectMany(row => _differentRecords.TryGetValue((row.Winner.Hash, row.Loser.Hash), out var differentRecords)
            ? row.Records.Where(differentRecords.Contains).Select(record => (row.Winner.Mod, row.Loser.Mod, record))
            : []
        ));
        if (conflicts.Length == 0) yield break;

        yield return Diagnostics.CreatePluginConflicts(
            ModCount: ConflictList.CountMods(conflicts),
            Conflicts: ConflictList.Format(loadout, conflicts, unit: "record")
        );
    }

    /// <summary>
    /// The plugins of the mods, in the order in which the game loads them.
    /// </summary>
    private async Task<ModPlugin[]> GetPluginsInLoadOrder(Loadout.ReadOnly loadout, FrozenDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        var plugins = new Dictionary<ModKey, ModPlugin>();
        foreach (var (path, node) in syncTree)
        {
            if (path.Parent != KnownPaths.Data || !KnownCEExtensions.PluginFiles.Contains(path.Extension) || !node.HaveLoadout) continue;
            if (!ModKey.TryFromFileName(path.FileName.ToString(), out var key)) continue;

            // The plugins of the game always come first, but the order of the others depends on them
            var isMod = node.SourceItemType == LoadoutSourceItemType.Loadout;
            var content = await Read(node.Loadout.Hash, onlyHeader: !isMod, cancellationToken);
            if (content is null) continue;

            var item = isMod ? node.Loadout.EntityId : default(EntityId);
            plugins[key] = new ModPlugin(
                File: new PluginOrder.Plugin(path.FileName, key, content.Masters, item),
                Mod: isMod ? LoadoutItem.Load(loadout.Db, item).ParentId : default(EntityId),
                Hash: node.Loadout.Hash,
                Size: node.Loadout.Size,
                Content: content
            );
        }

        // The game loads all the masters before the other plugins
        return PluginOrder.Sort(_sorter, loadout, plugins.Values.Select(plugin => plugin.File))
            .Select(file => plugins[file.ModKey])
            .OrderBy(plugin => plugin.Content.IsMaster || plugin.File.FileName.Extension != KnownCEExtensions.ESP ? 0 : 1)
            .Where(plugin => plugin.Mod != default(EntityId))
            .ToArray();
    }

    /// <summary>
    /// The records that several mods have, for each plugin that wins and each one that loses its version.
    /// </summary>
    private static IEnumerable<(ModPlugin Winner, ModPlugin Loser, List<ulong> Records)> GetSharedRecords(ModPlugin[] plugins)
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

        return result.Select(row => (plugins[row.Key.Winner], plugins[row.Key.Loser], row.Value));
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
        // Null when the contents of the records turned out to be damaged
        if (_plugins[(plugin.Hash, false)] is null) return null;

        await using var stream = await _streamSource.OpenAsync(plugin.Hash, cancellationToken);
        if (stream is null) return null;

        try
        {
            return plugin.Content.ReadContents(stream, records);
        }
        catch (InvalidDataException e)
        {
            SetDamaged(plugin.Hash, onlyHeader: false, e);
            return null;
        }
    }

    private async Task<PluginRecords?> Read(Hash hash, bool onlyHeader, CancellationToken cancellationToken)
    {
        if (_plugins.TryGetValue((hash, onlyHeader), out var plugin)) return plugin;

        await using var stream = await _streamSource.OpenAsync(hash, cancellationToken);
        if (stream is null) return null;

        try
        {
            return _plugins[(hash, onlyHeader)] = PluginRecords.Read(stream, onlyHeader);
        }
        catch (InvalidDataException e)
        {
            SetDamaged(hash, onlyHeader, e);
            return null;
        }
    }

    private void SetDamaged(Hash hash, bool onlyHeader, Exception exception)
    {
        _logger.LogWarning(exception, "Can't check the conflicts of the plugin with the hash {Hash}", hash);
        _plugins[(hash, onlyHeader)] = null;
    }
}
