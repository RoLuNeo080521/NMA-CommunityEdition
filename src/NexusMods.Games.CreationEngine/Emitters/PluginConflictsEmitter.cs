using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine.Emitters;

/// <summary>
/// Lists the enabled mods that change the same records in their plugins, with the one that wins. The plugins have
/// different names, so <see cref="FileConflictsEmitter"/> can't see these conflicts.
/// </summary>
public class PluginConflictsEmitter : ILoadoutDiagnosticEmitter
{
    private readonly PluginConflictFinder _conflictFinder;

    public PluginConflictsEmitter(IServiceProvider serviceProvider)
    {
        _conflictFinder = serviceProvider.GetRequiredService<PluginConflictFinder>();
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

        var plugins = await _conflictFinder.GetPluginsInLoadOrder(loadout, syncTree, cancellationToken);
        var pluginConflicts = await _conflictFinder.FindConflicts(plugins, cancellationToken);
        var conflicts = ConflictList.GroupByMods(pluginConflicts.SelectMany(conflict => conflict.Records.Select(record => (conflict.Winner.Mod, conflict.Loser.Mod, record))));
        if (conflicts.Length == 0) yield break;

        yield return Diagnostics.CreatePluginConflicts(
            ModCount: ConflictList.CountMods(conflicts),
            Conflicts: ConflictList.Format(loadout, conflicts, unit: "record")
        );
    }
}
