using JetBrains.Annotations;

namespace NexusMods.Abstractions.Loadouts.Sorting;

/// <summary>
/// Changes an existing order as little as possible so that it follows some rules.
/// </summary>
[PublicAPI]
public static class StableOrder
{
    /// <summary>
    /// Moves each item that isn't after the ones it should follow, right after the last of them. The other items keep
    /// their order.
    /// </summary>
    /// <param name="items">The items in their current order.</param>
    /// <param name="rules">
    /// The items that come before others. Items that aren't in the list are ignored, and so are some of the rules when
    /// they contradict each other.
    /// </param>
    public static T[] Sort<T>(IReadOnlyCollection<T> items, IEnumerable<(T Before, T After)> rules) where T : notnull
    {
        var currentOrder = items.ToArray();
        var indices = new Dictionary<T, int>(currentOrder.Length);
        for (var i = 0; i < currentOrder.Length; i++) indices.Add(currentOrder[i], i);

        var followers = new List<int>?[currentOrder.Length];
        var numAwaited = new int[currentOrder.Length];
        foreach (var (before, after) in rules.Distinct())
        {
            if (!indices.TryGetValue(before, out var beforeIndex) || !indices.TryGetValue(after, out var afterIndex)) continue;
            (followers[beforeIndex] ??= []).Add(afterIndex);
            numAwaited[afterIndex]++;
        }

        // The first item, in the current order, that has nothing left to wait for always comes next
        var available = new PriorityQueue<int, int>();
        for (var i = 0; i < currentOrder.Length; i++)
        {
            if (numAwaited[i] == 0) available.Enqueue(i, i);
        }

        var result = new List<T>(currentOrder.Length);
        var isPlaced = new bool[currentOrder.Length];
        var firstRemaining = 0;
        while (result.Count < currentOrder.Length)
        {
            if (!available.TryDequeue(out var index, out _))
            {
                // The remaining items all wait for each other
                while (isPlaced[firstRemaining]) firstRemaining++;
                index = firstRemaining;
            }

            if (isPlaced[index]) continue;
            isPlaced[index] = true;
            result.Add(currentOrder[index]);

            foreach (var follower in followers[index] ?? [])
            {
                if (--numAwaited[follower] == 0) available.Enqueue(follower, follower);
            }
        }

        return result.ToArray();
    }
}
