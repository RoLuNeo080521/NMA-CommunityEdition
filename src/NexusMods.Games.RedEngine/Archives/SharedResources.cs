using NexusMods.Games.Generic.Emitters;
using NexusMods.MnemonicDB.Abstractions;

namespace NexusMods.Games.RedEngine.Archives;

/// <summary>
/// The resources that several mods have in their archives. Gives the conflicts between the mods for any order of the
/// archives, without reading them again.
/// </summary>
internal sealed class SharedResources
{
    /// <summary>
    /// An archive that has a resource.
    /// </summary>
    /// <param name="Archive">The index of the archive.</param>
    /// <param name="Version">The archives with the same content for the resource have the same version.</param>
    public readonly record struct Holder(int Archive, int Version);

    private readonly ResourceConflictFinder.ModArchive[] _archives;

    /// <summary>
    /// The archives that have the same resources, with the number of these resources.
    /// </summary>
    private readonly (Holder[] Holders, long Count)[] _groups;

    /// <param name="archives">The archives in the order of priority: the game uses the resource of the first one that has it.</param>
    /// <param name="holders">The archives that have each resource.</param>
    public SharedResources(ResourceConflictFinder.ModArchive[] archives, IEnumerable<Holder[]> holders)
    {
        _archives = archives;
        _groups = holders
            .GroupBy(row => string.Join(' ', row.Select(holder => $"{holder.Archive}:{holder.Version}")))
            .Select(group => (group.First(), group.LongCount()))
            .ToArray();
    }

    /// <summary>
    /// Returns the pairs of mods in conflict, the ones with the most resources first.
    /// </summary>
    /// <param name="positions">The position of each archive in another order. Null for the current order.</param>
    public ModConflict[] GetConflicts(int[]? positions = null)
    {
        var counts = new Dictionary<(EntityId Winner, EntityId Loser), long>();
        foreach (var (holders, count) in _groups)
        {
            foreach (var (winner, loser) in GetConflicts(holders, positions).Select(pair => (_archives[pair.Winner].Mod, _archives[pair.Loser].Mod)).Distinct())
            {
                counts[(winner, loser)] = counts.GetValueOrDefault((winner, loser)) + count;
            }
        }

        return counts
            .Select(row => new ModConflict(row.Key.Winner, row.Key.Loser, row.Value))
            .OrderByDescending(conflict => conflict.Count)
            .ThenBy(conflict => conflict.Winner)
            .ThenBy(conflict => conflict.Loser)
            .ToArray();
    }

    /// <summary>
    /// Returns the pairs of archives that make a mod win over another one in the current order.
    /// </summary>
    public IEnumerable<(int Winner, int Loser)> GetArchivesInConflict(EntityId winner, EntityId loser)
    {
        return _groups
            .SelectMany(group => GetConflicts(group.Holders, positions: null))
            .Where(pair => _archives[pair.Winner].Mod == winner && _archives[pair.Loser].Mod == loser)
            .Distinct();
    }

    private IEnumerable<(int Winner, int Loser)> GetConflicts(Holder[] holders, int[]? positions)
    {
        var winner = holders.MinBy(holder => positions?[holder.Archive] ?? holder.Archive);
        if (_archives[winner.Archive].IsMerge) yield break;

        foreach (var holder in holders)
        {
            if (holder.Version != winner.Version && _archives[holder.Archive].Mod != _archives[winner.Archive].Mod) yield return (winner.Archive, holder.Archive);
        }
    }
}
