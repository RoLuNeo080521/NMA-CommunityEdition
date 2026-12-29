using System.Runtime.CompilerServices;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// Lists the enabled mods that provide different versions of the same files, with the one that wins. It's a single
/// suggestion for the whole loadout: most conflicts are intended, and the File Conflicts page has the details.
/// </summary>
public class FileConflictsEmitter : ILoadoutDiagnosticEmitter
{
    public async IAsyncEnumerable<Diagnostic> Diagnose(Loadout.ReadOnly loadout, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();

        var conflicts = GetConflicts(loadout);
        if (conflicts.Length == 0) yield break;

        yield return Diagnostics.CreateFileConflicts(
            ModCount: ConflictList.CountMods(conflicts),
            Conflicts: ConflictList.Format(loadout, conflicts, unit: "file")
        );
    }

    /// <summary>
    /// The pairs of mods in conflict, the ones with the most files first.
    /// </summary>
    private static ModConflict[] GetConflicts(Loadout.ReadOnly loadout)
    {
        var db = loadout.Db;
        return db.Connection.Query<(EntityId Winner, EntityId Loser, long NumFiles)>(
            $"""
             SELECT Winner, Loser, NumFiles
             FROM synchronizer.ConflictingGroups({db})
             WHERE Loadout = {loadout.LoadoutId}
             ORDER BY NumFiles DESC, Winner, Loser
             """
        ).Select(row => new ModConflict(row.Winner, row.Loser, row.NumFiles)).ToArray();
    }
}
