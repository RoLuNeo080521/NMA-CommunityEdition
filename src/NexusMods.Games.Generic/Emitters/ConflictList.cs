using NexusMods.Abstractions.Loadouts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// Two mods that have different versions of the same files.
/// </summary>
/// <param name="Winner">The mod whose files the game uses.</param>
/// <param name="Loser">The mod whose files are replaced.</param>
/// <param name="Count">The number of files.</param>
public readonly record struct ModConflict(EntityId Winner, EntityId Loser, long Count);

/// <summary>
/// The Markdown list of the mods in conflict of a diagnostic.
/// </summary>
public static class ConflictList
{
    /// <summary>
    /// The conflicts to list. A large collection can have hundreds, only the first ones are shown.
    /// </summary>
    public const int MaxListed = 50;

    /// <summary>
    /// Groups the files in conflict by the mods they belong to, the ones with the most files first.
    /// </summary>
    public static ModConflict[] GroupByMods<TFile>(IEnumerable<(EntityId Winner, EntityId Loser, TFile File)> files)
    {
        return files
            .GroupBy(row => (row.Winner, row.Loser))
            .Select(group => new ModConflict(group.Key.Winner, group.Key.Loser, group.Select(row => row.File).Distinct().Count()))
            .OrderByDescending(conflict => conflict.Count)
            .ThenBy(conflict => conflict.Winner)
            .ThenBy(conflict => conflict.Loser)
            .ToArray();
    }

    /// <summary>
    /// Lists the conflicts in the given order, with the number of <paramref name="unit"/>s the winner replaces.
    /// </summary>
    public static string Format(Loadout.ReadOnly loadout, IReadOnlyCollection<ModConflict> conflicts, string unit)
    {
        var lines = conflicts
            .Take(MaxListed)
            .Select(conflict => $"- **{GetName(loadout, conflict.Winner)}** replaces {conflict.Count} {unit}{(conflict.Count == 1 ? "" : "s")} of **{GetName(loadout, conflict.Loser)}**");

        var numNotListed = conflicts.Count - MaxListed;
        if (numNotListed > 0) lines = lines.Append($"- and {numNotListed} more");

        return string.Join('\n', lines);
    }

    /// <summary>
    /// The number of mods in the conflicts.
    /// </summary>
    public static int CountMods(IEnumerable<ModConflict> conflicts)
        => conflicts.SelectMany(conflict => new[] { conflict.Winner, conflict.Loser }).Distinct().Count();

    private static string GetName(Loadout.ReadOnly loadout, EntityId group)
    {
        // The name of this group in the app, the one in the database is never shown
        if (LoadoutOverridesGroup.Load(loadout.Db, group).IsValid()) return "External Changes";
        return MarkdownText.Escape(LoadoutItem.Load(loadout.Db, group).Name);
    }
}
