using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

/// <summary>
/// The conflicts between the archives of the mods. Their order doesn't depend on the priority of the mods.
/// </summary>
internal sealed class ArchiveOrderProvider(ArchiveConflictsEmitter emitter) : IModOrderProvider
{
    public async Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        if (loadout.InstallationInstance.Game is not Cyberpunk2077Game) return ModOrderInfo.Empty;

        var modsWithNamedArchives = ArchiveConflictsEmitter.GetModsWithNamedArchives(loadout, syncTree);
        var conflicts = await emitter.FindConflicts(loadout, syncTree, cancellationToken);
        return ModOrderInfo.Empty with
        {
            Conflicts = conflicts.Select(conflict =>
            {
                var name = LoadoutItem.Load(loadout.Db, conflict.Loser).Name;
                var areRedMods = !modsWithNamedArchives.Contains(conflict.Winner) && !modsWithNamedArchives.Contains(conflict.Loser);
                return new ModOrderConflict(conflict.Winner, conflict.Loser, conflict.Count, Unit: "resource", ManualFix: areRedMods
                    ? $"Move {name} up in the REDmod Load Order: the first REDmod wins."
                    : $"The game uses the first .archive file in alphabetical order. After applying your mods, rename the one of {name} in archive/pc/mod so that it comes first, for example with 0_ at the start of its name."
                );
            }).ToArray(),
        };
    }
}
