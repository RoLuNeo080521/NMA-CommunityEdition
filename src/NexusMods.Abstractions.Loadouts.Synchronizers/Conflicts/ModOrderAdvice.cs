using JetBrains.Annotations;
using NexusMods.Abstractions.Loadouts.Sorting;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;

/// <summary>
/// The changes to the order of the mods of a loadout that are worth suggesting.
/// </summary>
[PublicAPI]
public sealed class ModOrderAdvice
{
    /// <summary>
    /// A mod of the loadout.
    /// </summary>
    /// <param name="ReadOnlyCollection">The collection the mod is from, if someone else made it.</param>
    public record Mod(LoadoutItemGroupId Id, LoadoutItemGroupPriorityId PriorityId, string Name, LoadoutItemGroupId? ReadOnlyCollection = null);

    /// <summary>
    /// In their current order: the last ones win.
    /// </summary>
    private readonly Mod[] _mods;

    private readonly Dictionary<LoadoutItemGroupId, int> _positions;

    /// <summary>
    /// The conflicts that depend on the order of the mods, by winner and loser.
    /// </summary>
    private readonly ILookup<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser), ModOrderConflict> _conflicts;

    /// <summary>
    /// The rules about these conflicts, without the ones that contradict a more reliable one.
    /// </summary>
    private readonly ModOrderRule[] _rules;

    /// <summary>
    /// The mods to move.
    /// </summary>
    public IReadOnlyList<ModOrderSuggestion> Suggestions { get; }

    /// <summary>
    /// The conflicts that only the player can change.
    /// </summary>
    public IReadOnlyList<ModOrderNote> Notes { get; }

    /// <summary>
    /// What couldn't be checked, in full sentences.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <param name="mods">All the mods of the loadout in their current order, the ones that win last.</param>
    /// <param name="infos">What is known about them.</param>
    public ModOrderAdvice(IReadOnlyCollection<Mod> mods, IReadOnlyCollection<ModOrderInfo> infos)
    {
        _mods = mods.ToArray();
        _positions = _mods.Index().ToDictionary(row => row.Item.Id, row => row.Index);
        Warnings = infos.SelectMany(info => info.Warnings).ToArray();

        var conflicts = infos
            .SelectMany(info => info.Conflicts)
            .Where(conflict => _positions.ContainsKey(conflict.Winner) && _positions.ContainsKey(conflict.Loser))
            .ToArray();
        _conflicts = conflicts.Where(conflict => conflict.ManualFix is null).ToLookup(conflict => (conflict.Winner, conflict.Loser));

        var rules = GetReliableRules(infos.SelectMany(info => info.Rules));
        _rules = GetConsistentRules(rules);

        Suggestions = _rules
            .Where(IsBroken)
            .GroupBy(rule => (rule.Winner, rule.Reason))
            .Select(group => new ModOrderSuggestion(
                group.Key.Winner,
                GetName(group.Key.Winner),
                group.Key.Reason,
                group.Select(rule => new ModOrderChange(rule.Loser, GetName(rule.Loser), rule.Explanation, Describe(_conflicts[(rule.Loser, rule.Winner)]))).ToArray()
            ))
            .OrderBy(suggestion => suggestion.Reason)
            .ThenBy(suggestion => suggestion.WinnerName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var manualConflicts = conflicts.Where(conflict => conflict.ManualFix is not null).ToLookup(conflict => (conflict.Winner, conflict.Loser));
        Notes = rules
            .SelectMany(rule => manualConflicts[(rule.Loser, rule.Winner)]
                .GroupBy(conflict => conflict.ManualFix!)
                .Select(group => new ModOrderNote(GetName(rule.Winner), GetName(rule.Loser), rule.Explanation, Describe(group), ManualFix: group.Key))
            )
            .ToArray();
    }

    /// <summary>
    /// Computes the order of the mods that follows some suggestions, and changes as few other conflicts as possible.
    /// </summary>
    public ModOrderPreview GetPreview(IEnumerable<ModOrderSuggestion> acceptedSuggestions)
    {
        var acceptedChanges = acceptedSuggestions
            .SelectMany(suggestion => suggestion.Changes.Select(change => (suggestion.Winner, change.Loser)))
            .ToHashSet();

        var graph = new Graph(_mods.Length);
        foreach (var rule in _rules)
        {
            if (!IsBroken(rule) || acceptedChanges.Contains((rule.Winner, rule.Loser))) graph.TryAdd(_positions[rule.Loser], _positions[rule.Winner]);
        }

        // The other conflicts keep their winner, the ones with the most files first in case that isn't possible for all
        var conflictsToKeep = _conflicts
            .Where(conflict => _positions[conflict.Key.Winner] > _positions[conflict.Key.Loser])
            .Where(conflict => !acceptedChanges.Contains((conflict.Key.Loser, conflict.Key.Winner)))
            .OrderByDescending(conflict => conflict.Sum(row => row.Count))
            .ThenBy(conflict => _positions[conflict.Key.Winner])
            .ThenBy(conflict => _positions[conflict.Key.Loser])
            .Select(conflict => (Winner: _positions[conflict.Key.Winner], Loser: _positions[conflict.Key.Loser]))
            .ToArray();
        foreach (var (winner, loser) in conflictsToKeep) graph.TryAdd(loser, winner);

        var order = StableOrder.Sort(Enumerable.Range(0, _mods.Length).ToArray(), graph.Edges);
        var newPositions = new int[order.Length];
        for (var i = 0; i < order.Length; i++) newPositions[order[i]] = i;

        return new ModOrderPreview(
            Order: order.Select(index => _mods[index].PriorityId).ToArray(),
            OtherChanges: conflictsToKeep
                .Where(conflict => newPositions[conflict.Winner] < newPositions[conflict.Loser])
                .Select(conflict => (NewWinnerName: _mods[conflict.Loser].Name, NewLoserName: _mods[conflict.Winner].Name))
                .ToArray()
        );
    }

    /// <summary>
    /// Keeps the most reliable rule for each pair of mods.
    /// </summary>
    private ModOrderRule[] GetReliableRules(IEnumerable<ModOrderRule> rules)
    {
        return rules
            .Where(rule => rule.Winner != rule.Loser && _positions.ContainsKey(rule.Winner) && _positions.ContainsKey(rule.Loser))
            .Where(rule => !IsChoiceOfTheCurator(rule))
            .GroupBy(rule => _positions[rule.Winner] < _positions[rule.Loser] ? (rule.Winner, rule.Loser) : (rule.Loser, rule.Winner))
            .Select(pair =>
            {
                var best = pair.GroupBy(rule => rule.Reason).MinBy(group => group.Key)!.ToArray();

                // Two mods can require each other: nothing tells which one should win then
                return best.All(rule => rule.Winner == best[0].Winner) ? best[0] : null;
            })
            .OfType<ModOrderRule>()
            .OrderBy(rule => rule.Reason)
            .ToArray();
    }

    /// <summary>
    /// The mods of a collection already have the order its curator tested: only rules as precise as theirs change it.
    /// </summary>
    private bool IsChoiceOfTheCurator(ModOrderRule rule)
    {
        if (rule.Reason is not (ModOrderReason.SameModPage or ModOrderReason.Requirement or ModOrderReason.Hidden)) return false;
        var collection = _mods[_positions[rule.Winner]].ReadOnlyCollection;
        return collection is not null && collection == _mods[_positions[rule.Loser]].ReadOnlyCollection;
    }

    /// <summary>
    /// Leaves out the rules that don't matter, and the ones that can't be followed with the more reliable ones.
    /// </summary>
    private ModOrderRule[] GetConsistentRules(ModOrderRule[] rules)
    {
        var graph = new Graph(_mods.Length);
        return rules
            .Where(rule => _conflicts.Contains((rule.Winner, rule.Loser)) || _conflicts.Contains((rule.Loser, rule.Winner)))
            .Where(rule => graph.TryAdd(_positions[rule.Loser], _positions[rule.Winner]))
            .ToArray();
    }

    /// <summary>
    /// Whether the wrong mod wins, and moving the right one changes it.
    /// </summary>
    private bool IsBroken(ModOrderRule rule)
        => _conflicts.Contains((rule.Loser, rule.Winner)) && _positions[rule.Winner] < _positions[rule.Loser];

    private string GetName(LoadoutItemGroupId mod) => _mods[_positions[mod]].Name;

    private static string Describe(IEnumerable<ModOrderConflict> conflicts)
    {
        return string.Join(", ", conflicts
            .GroupBy(conflict => conflict.Unit, conflict => conflict.Count)
            .Select(group => (Unit: group.Key, Count: group.Sum()))
            .Where(row => row.Count > 0)
            .Select(row => $"{row.Count} {row.Unit}{(row.Count == 1 ? "" : "s")}")
        );
    }

    /// <summary>
    /// The mods that must come before others, without any cycle.
    /// </summary>
    private sealed class Graph(int size)
    {
        private readonly List<int>?[] _followers = new List<int>?[size];

        public IEnumerable<(int Before, int After)> Edges
            => _followers.Index().SelectMany(row => (row.Item ?? []).Select(after => (row.Index, after)));

        /// <summary>
        /// Adds an edge, unless it contradicts the ones that are already there.
        /// </summary>
        public bool TryAdd(int before, int after)
        {
            if (HasPath(from: after, to: before)) return false;
            (_followers[before] ??= []).Add(after);
            return true;
        }

        private bool HasPath(int from, int to)
        {
            var visited = new HashSet<int> { from };
            var toVisit = new Stack<int>(visited);
            while (toVisit.TryPop(out var current))
            {
                if (current == to) return true;
                foreach (var follower in _followers[current] ?? [])
                {
                    if (visited.Add(follower)) toVisit.Push(follower);
                }
            }

            return false;
        }
    }
}
