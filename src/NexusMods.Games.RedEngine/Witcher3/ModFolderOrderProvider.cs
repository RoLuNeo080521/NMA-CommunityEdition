using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Games.RedEngine.Witcher3.Emitters;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Witcher3;

/// <summary>
/// The conflicts between the folders of the mods. Their order doesn't depend on the priority of the mods.
/// </summary>
internal sealed class ModFolderOrderProvider(ModFolderConflictsEmitter emitter) : IModOrderProvider
{
    public async Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        if (loadout.InstallationInstance.Game is not Witcher3Game) return ModOrderInfo.Empty;

        var scriptConflicts = ModFolderConflictsEmitter.FindScriptConflicts(loadout, syncTree);
        var bundleConflicts = await emitter.FindBundleConflicts(loadout, syncTree, cancellationToken);
        return ModOrderInfo.Empty with
        {
            Conflicts = [..scriptConflicts.Select(conflict => Convert(conflict, "script")), ..bundleConflicts.Select(conflict => Convert(conflict, "bundled file"))],
        };

        ModOrderConflict Convert(ModConflict conflict, string unit)
        {
            var name = LoadoutItem.Load(loadout.Db, conflict.Loser).Name;
            return new ModOrderConflict(conflict.Winner, conflict.Loser, conflict.Count, unit,
                ManualFix: $"The game uses the first mod folder in alphabetical order. After applying your mods, rename the one of {name} in Mods so that it comes first, for example with mod00_ at the start of its name."
            );
        }
    }
}
