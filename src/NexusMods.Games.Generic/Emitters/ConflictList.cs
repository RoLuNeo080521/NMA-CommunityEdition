using NexusMods.Abstractions.Loadouts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.Emitters;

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
    /// Lists the conflicts in the given order, with the number of <paramref name="unit"/>s the winner replaces.
    /// </summary>
    public static string Format(Loadout.ReadOnly loadout, IReadOnlyCollection<(EntityId Winner, EntityId Loser, long Count)> conflicts, string unit)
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
    public static int CountMods(IEnumerable<(EntityId Winner, EntityId Loser, long Count)> conflicts)
        => conflicts.SelectMany(conflict => new[] { conflict.Winner, conflict.Loser }).Distinct().Count();

    private static string GetName(Loadout.ReadOnly loadout, EntityId group)
    {
        // The name of this group in the app, the one in the database is never shown
        if (LoadoutOverridesGroup.Load(loadout.Db, group).IsValid()) return "External Changes";
        return MarkdownText.Escape(LoadoutItem.Load(loadout.Db, group).Name);
    }
}
