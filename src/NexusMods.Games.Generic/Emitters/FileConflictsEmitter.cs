using System.Runtime.CompilerServices;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// Lists the enabled mods that provide different versions of the same files, with the one that wins. It's a single
/// suggestion for the whole loadout: most conflicts are intended, and the File Conflicts page has the details.
/// </summary>
public class FileConflictsEmitter : ILoadoutDiagnosticEmitter
{
    /// <summary>
    /// The conflicts to list. A large collection can have hundreds, only the ones with the most files are shown.
    /// </summary>
    internal const int MaxListedConflicts = 50;

    public async IAsyncEnumerable<Diagnostic> Diagnose(Loadout.ReadOnly loadout, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();

        var conflicts = GetConflicts(loadout);
        if (conflicts.Length == 0) yield break;

        var lines = conflicts
            .Take(MaxListedConflicts)
            .Select(conflict => $"- **{GetName(loadout, conflict.Winner)}** replaces {(conflict.NumFiles == 1 ? "1 file" : $"{conflict.NumFiles} files")} of **{GetName(loadout, conflict.Loser)}**");

        var numNotListed = conflicts.Length - MaxListedConflicts;
        if (numNotListed > 0) lines = lines.Append($"- and {numNotListed} more");

        yield return Diagnostics.CreateFileConflicts(
            ModCount: conflicts.SelectMany(conflict => new[] { conflict.Winner, conflict.Loser }).Distinct().Count(),
            Conflicts: string.Join('\n', lines)
        );
    }

    /// <summary>
    /// The pairs of mods in conflict, the ones with the most files first.
    /// </summary>
    private static (EntityId Winner, EntityId Loser, long NumFiles)[] GetConflicts(Loadout.ReadOnly loadout)
    {
        var db = loadout.Db;
        return db.Connection.Query<(EntityId Winner, EntityId Loser, long NumFiles)>(
            $"""
             SELECT Winner, Loser, NumFiles
             FROM synchronizer.ConflictingGroups({db})
             WHERE Loadout = {loadout.LoadoutId}
             ORDER BY NumFiles DESC, Winner, Loser
             """
        ).ToArray();
    }

    private static string GetName(Loadout.ReadOnly loadout, EntityId group) => MarkdownText.Escape(LoadoutItem.Load(loadout.Db, group).Name);
}
