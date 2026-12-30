using JetBrains.Annotations;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;

/// <summary>
/// Recommends changes to the priority of the mods. It never changes anything by itself.
/// </summary>
[PublicAPI]
public interface IModOrderAdvisor
{
    /// <summary>
    /// Looks for the conflicts that the wrong mod wins.
    /// </summary>
    Task<ModOrderAdvice> GetAdvice(LoadoutId loadoutId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the order of the mods. <see cref="Undo"/> can restore the current one until the app is closed.
    /// </summary>
    Task Apply(LoadoutId loadoutId, ModOrderPreview preview);

    /// <summary>
    /// Whether <see cref="Undo"/> has an order to restore.
    /// </summary>
    bool CanUndo(LoadoutId loadoutId);

    /// <summary>
    /// Restores the order from before the last <see cref="Apply"/>.
    /// </summary>
    Task Undo(LoadoutId loadoutId);
}

/// <summary>
/// A mod that should win over others.
/// </summary>
/// <param name="Winner">The mod to move.</param>
/// <param name="WinnerName">The name of the mod to move.</param>
/// <param name="Reason">Why.</param>
/// <param name="Changes">The mods that it should win over.</param>
[PublicAPI]
public record ModOrderSuggestion(LoadoutItemGroupId Winner, string WinnerName, ModOrderReason Reason, IReadOnlyList<ModOrderChange> Changes);

/// <summary>
/// A mod that should lose a conflict that it wins now.
/// </summary>
/// <param name="Loser">The mod that should lose.</param>
/// <param name="LoserName">Its name.</param>
/// <param name="Explanation">Why, in a full sentence.</param>
/// <param name="Conflicts">What it replaces now, like "3 files". Empty when only the order matters.</param>
[PublicAPI]
public record ModOrderChange(LoadoutItemGroupId Loser, string LoserName, string Explanation, string Conflicts);

/// <summary>
/// A conflict that the wrong mod wins, but that the app can't change.
/// </summary>
/// <param name="WinnerName">The mod that should win.</param>
/// <param name="LoserName">The mod that wins now.</param>
/// <param name="Explanation">Why, in a full sentence.</param>
/// <param name="Conflicts">What the wrong mod replaces, like "3 resources".</param>
/// <param name="ManualFix">What the player can do.</param>
[PublicAPI]
public record ModOrderNote(string WinnerName, string LoserName, string Explanation, string Conflicts, string ManualFix);

/// <summary>
/// What happens when the player accepts some suggestions.
/// </summary>
/// <param name="Order">The new order of the mods, the ones that win last.</param>
/// <param name="OtherChanges">
/// The conflicts that get another winner although no accepted suggestion asks for it, because there's no order without
/// them.
/// </param>
/// <param name="Renames">The files to rename, for the conflicts that depend on their names.</param>
/// <param name="Impossible">The accepted suggestions that contradict the other ones.</param>
[PublicAPI]
public record ModOrderPreview(
    LoadoutItemGroupPriorityId[] Order,
    IReadOnlyList<(string NewWinnerName, string NewLoserName)> OtherChanges,
    IReadOnlyList<ModFileRename> Renames,
    IReadOnlyList<(string WinnerName, string LoserName)> Impossible);
