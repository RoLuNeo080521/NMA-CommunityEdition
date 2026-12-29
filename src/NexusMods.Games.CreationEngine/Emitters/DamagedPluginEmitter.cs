using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Diagnostics.References;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.CreationEngine.Emitters;

/// <summary>
/// Warns about the plugins of the enabled mods that can't be read. <see cref="PluginsFile"/> leaves them out.
/// </summary>
public class DamagedPluginEmitter(IServiceProvider serviceProvider) : ILoadoutDiagnosticEmitter
{
    private readonly PluginReader _pluginReader = serviceProvider.GetRequiredService<PluginReader>();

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

        foreach (var (path, node) in syncTree)
        {
            if (path.Parent != KnownPaths.Data || !KnownCEExtensions.PluginFiles.Contains(path.Extension)) continue;
            if (!node.HaveLoadout || node.SourceItemType != LoadoutSourceItemType.Loadout) continue;

            var result = await _pluginReader.Read(node.Loadout.Hash, onlyHeader: false, cancellationToken);
            if (!result.IsDamaged) continue;

            yield return Diagnostics.CreateDamagedPlugin(
                Mod: new LoadoutItemGroupReference
                {
                    TxId = loadout.Db.BasisTxId,
                    DataId = LoadoutItem.Load(loadout.Db, node.Loadout.EntityId).ParentId,
                },
                PluginName: path.FileName.ToString()
            );
        }
    }
}
