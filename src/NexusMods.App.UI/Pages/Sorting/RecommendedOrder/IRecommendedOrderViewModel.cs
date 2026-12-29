using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.UI.Sdk;
using R3;

namespace NexusMods.App.UI.Pages.Sorting;

/// <summary>
/// The content of the dialog that lets the player accept or refuse the recommended changes to the order of the mods.
/// </summary>
public interface IRecommendedOrderViewModel : IViewModelInterface
{
    IReadOnlyList<RecommendedOrderSection> Sections { get; }

    /// <summary>
    /// The conflicts that only the player can change, one line each.
    /// </summary>
    IReadOnlyList<RecommendedOrderNote> Notes { get; }

    /// <summary>
    /// What couldn't be checked.
    /// </summary>
    IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// What else changes with the accepted suggestions.
    /// </summary>
    IReadOnlyBindableReactiveProperty<string> Consequences { get; }

    IReadOnlyBindableReactiveProperty<string> ToggleAllText { get; }

    /// <summary>
    /// Accepts all the suggestions, or none if they all are.
    /// </summary>
    ReactiveCommand<Unit> ToggleAllCommand { get; }
}

/// <summary>
/// The suggestions that have the same kind of reason.
/// </summary>
public record RecommendedOrderSection(string Title, string Description, IReadOnlyList<RecommendedOrderItem> Items);

/// <summary>
/// A suggestion that the player can accept or refuse.
/// </summary>
public class RecommendedOrderItem
{
    public ModOrderSuggestion Suggestion { get; }

    public string Name => Suggestion.WinnerName;

    /// <summary>
    /// The mods that it should win over and why, one line each.
    /// </summary>
    public IReadOnlyList<string> Changes { get; }

    public BindableReactiveProperty<bool> IsAccepted { get; }

    public RecommendedOrderItem(ModOrderSuggestion suggestion)
    {
        Suggestion = suggestion;
        Changes = suggestion.Changes
            .Select(change => $"Should win over {change.LoserName}{(change.Conflicts.Length == 0 ? "" : $" ({change.Conflicts})")}. {change.Explanation}")
            .ToArray();

        // The player may as well not need these mods anymore: nothing tells which one is right
        IsAccepted = new BindableReactiveProperty<bool>(suggestion.Reason != ModOrderReason.Hidden);
    }
}

/// <summary>
/// A conflict that only the player can change.
/// </summary>
public record RecommendedOrderNote(string Name, string Description);
