using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.UI.Sdk;
using R3;

namespace NexusMods.App.UI.Pages.Sorting;

public class RecommendedOrderViewModel : AViewModel<IRecommendedOrderViewModel>, IRecommendedOrderViewModel
{
    /// <summary>
    /// The other changes to list. There are rarely more than a few.
    /// </summary>
    private const int MaxListedChanges = 5;

    private static readonly (ModOrderReason[] Reasons, string Title, string Description)[] Kinds =
    [
        ([ModOrderReason.Collection], "Rules of your collections", "The curators of your collections chose the order of these mods."),
        ([ModOrderReason.RequiredPlugin, ModOrderReason.Requirement], "Mods made for other ones", "A mod should win over the ones it requires. A patch, for example, does nothing otherwise."),
        ([ModOrderReason.SameModPage], "Updates and optional files", "They should win over the main file of their mod page."),
        ([ModOrderReason.CommunityRule, ModOrderReason.CommunityGroup, ModOrderReason.MoreSpecific], "Recommendations of LOOT", "LOOT is a community tool that knows the best order for many plugins. When it has no rule for two of them, the one that changes the fewest records should win."),
        ([ModOrderReason.Hidden], "Mods that do nothing", "Tick the ones that should win. You can also disable the ones you don't need anymore."),
    ];

    private readonly ModOrderAdvice _advice;
    private readonly RecommendedOrderItem[] _items;

    public IReadOnlyList<RecommendedOrderSection> Sections { get; }
    public IReadOnlyList<RecommendedOrderNote> Notes { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlyBindableReactiveProperty<string> Consequences { get; }
    public IReadOnlyBindableReactiveProperty<string> ToggleAllText { get; }
    public ReactiveCommand<Unit> ToggleAllCommand { get; }

    /// <summary>
    /// The suggestions that the player accepts.
    /// </summary>
    public IReadOnlyList<ModOrderSuggestion> AcceptedSuggestions => _items.Where(item => item.IsAccepted.Value).Select(item => item.Suggestion).ToArray();

    public RecommendedOrderViewModel(ModOrderAdvice advice)
    {
        _advice = advice;
        _items = advice.Suggestions.Select(suggestion => new RecommendedOrderItem(suggestion)).ToArray();

        Sections = Kinds
            .Select(kind => new RecommendedOrderSection(kind.Title, kind.Description, _items.Where(item => kind.Reasons.Contains(item.Suggestion.Reason)).ToArray()))
            .Where(section => section.Items.Count > 0)
            .ToArray();

        Notes = advice.Notes
            .Select(note => new RecommendedOrderNote(note.WinnerName, $"Loses to {note.LoserName} ({note.Conflicts}). {note.Explanation} {note.ManualFix}"))
            .ToArray();
        Warnings = advice.Warnings;

        var acceptedItems = Observable
            .Merge(_items.Select(item => item.IsAccepted.AsUnitObservable()))
            .Debounce(TimeSpan.FromMilliseconds(50))
            .ObserveOnUIThreadDispatcher();
        Consequences = acceptedItems.Select(_ => DescribeConsequences()).ToReadOnlyBindableReactiveProperty(DescribeConsequences());
        ToggleAllText = acceptedItems.Select(_ => GetToggleAllText()).ToReadOnlyBindableReactiveProperty(GetToggleAllText());

        ToggleAllCommand = new ReactiveCommand<Unit>(_ =>
        {
            var isAccepted = !AreAllAccepted();
            foreach (var item in _items) item.IsAccepted.Value = isAccepted;
        });
    }

    private bool AreAllAccepted() => _items.All(item => item.IsAccepted.Value);

    private string GetToggleAllText() => AreAllAccepted() ? "Untick all" : "Tick all";

    private string DescribeConsequences()
    {
        var acceptedSuggestions = AcceptedSuggestions;
        if (acceptedSuggestions.Count == 0) return "Nothing is ticked, so the order of your mods stays the same.";

        var otherChanges = _advice.GetPreview(acceptedSuggestions).OtherChanges;
        if (otherChanges.Count == 0) return "All the other conflicts keep their winner.";

        var changes = string.Join(", ", otherChanges.Take(MaxListedChanges).Select(change => $"{change.NewWinnerName} will win over {change.NewLoserName}"));
        var more = otherChanges.Count > MaxListedChanges ? $", and {otherChanges.Count - MaxListedChanges} more" : "";
        return $"No order can keep all the other conflicts as they are: {changes}{more}.";
    }
}
