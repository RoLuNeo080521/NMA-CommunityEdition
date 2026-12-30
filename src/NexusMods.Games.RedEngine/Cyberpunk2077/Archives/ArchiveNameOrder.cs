using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.RedEngine.Archives;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.Cyberpunk2077.Archives;

/// <summary>
/// The order of the archives in archive/pc/mod. The game loads them in the ASCII order of their names, and uses the
/// resource of the first one that has it.
/// </summary>
internal sealed class ArchiveNameOrder : IModFileOrder
{
    /// <summary>
    /// How much of the name of another archive a new name starts with, if possible. Windows limits the length of paths.
    /// </summary>
    private const int MaxPrefixLength = 40;

    private const string Extension = ".archive";

    /// <param name="OriginalName">The name that the author of the mod gave to the file.</param>
    /// <param name="IsRedMod">Whether it's in a REDmod: they load after the others, whatever their names.</param>
    public record Archive(LoadoutItemGroupId Mod, LoadoutItemWithTargetPathId File, GamePath Path, string OriginalName, bool IsRedMod);

    private readonly Archive[] _archives;
    private readonly SharedResources _resources;
    private readonly IReadOnlySet<string> _otherNames;

    /// <param name="archives">The archives, in their current order.</param>
    /// <param name="resources">The resources that they share.</param>
    /// <param name="otherNames">The names of the archives that the game doesn't load, like the ones of the disabled mods.</param>
    public ArchiveNameOrder(Archive[] archives, SharedResources resources, IReadOnlySet<string> otherNames)
    {
        _otherNames = otherNames;
        _archives = archives;
        _resources = resources;
    }

    public ModFileOrderPreview GetPreview(IReadOnlyCollection<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> changes)
    {
        var names = _archives.Select(archive => archive.Path.FileName.ToString()).ToArray();
        var losers = changes.ToLookup(change => change.Winner, change => change.Loser);

        // A mod moves before its losers, so the ones that move too have to do it first
        var visited = new HashSet<LoadoutItemGroupId>();
        foreach (var mod in losers.Select(group => group.Key)) Move(mod);

        var conflictsBefore = GetConflicts(positions: null);
        var conflictsAfter = GetConflicts(GetPositions(names));

        return new ModFileOrderPreview(
            Renames: _archives.Index()
                .Where(row => names[row.Index] != row.Item.Path.FileName.ToString())
                .Select(row => new ModFileRename(row.Item.Mod, row.Item.File, row.Item.Path, new GamePath(row.Item.Path.LocationId, row.Item.Path.Parent.Path.Join(names[row.Index]))))
                .ToArray(),
            OtherChanges: GetFlippedConflicts(conflictsBefore, conflictsAfter).Except(changes).ToArray(),
            Impossible: changes.Where(change => conflictsAfter.ContainsKey((change.Loser, change.Winner))).ToArray()
        );

        void Move(LoadoutItemGroupId mod)
        {
            if (!visited.Add(mod)) return;
            foreach (var loser in losers[mod]) Move(loser);

            // The archives of the mod keep their order
            var toMove = losers[mod]
                .SelectMany(loser => _resources.GetArchivesInConflict(winner: loser, loser: mod))
                .GroupBy(pair => pair.Loser, pair => pair.Winner)
                .OrderBy(group => group.Key);

            foreach (var group in toMove)
            {
                // The winners that aren't in a REDmod are before all the REDmods
                if (_archives[group.Key].IsRedMod) continue;

                if (IsBefore(names, group.Key, group)) continue;
                names = GetNewNames(group.Key, group.ToArray());
            }
        }

        // Changes as few other conflicts as possible
        string[] GetNewNames(int archive, int[] nextArchives)
        {
            var conflicts = GetConflicts(GetPositions(names));
            return GetCandidates(names, archive, nextArchives)
                .Where(HasUniqueNames)
                .Where(newNames => IsBefore(newNames, archive, nextArchives))
                .MinBy(newNames => GetFlippedConflicts(conflicts, GetConflicts(GetPositions(newNames))).Except(changes).Count()) ?? names;
        }
    }

    /// <summary>
    /// Whether no file replaces another one. The REDmods are in other folders.
    /// </summary>
    private bool HasUniqueNames(string[] names)
    {
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, archive) in _archives.Index())
        {
            if (archive.IsRedMod) continue;
            if (!usedNames.Add(names[index])) return false;

            var isRenamed = names[index] != archive.Path.FileName.ToString();
            if (isRenamed && _otherNames.Contains(names[index])) return false;
        }

        return true;
    }

    private static bool IsBefore(string[] names, int archive, IEnumerable<int> nextArchives)
        => nextArchives.All(next => string.CompareOrdinal(names[archive], names[next]) < 0);

    /// <summary>
    /// The names that could put an archive before others, the best ones first. Some of them may not.
    /// </summary>
    private IEnumerable<string[]> GetCandidates(string[] names, int archive, int[] nextArchives)
    {
        // Undo what the app did before
        yield return Rename(archive, _archives[archive].OriginalName);

        var restoredNames = names.ToArray();
        foreach (var next in nextArchives) restoredNames[next] = _archives[next].OriginalName;
        yield return restoredNames;

        var nextName = nextArchives.Select(next => names[next]).Min(StringComparer.Ordinal)!;
        foreach (var name in GetNamesBefore(nextName, _archives[archive].OriginalName)) yield return Rename(archive, name);

        string[] Rename(int index, string name)
        {
            var newNames = names.ToArray();
            newNames[index] = name;
            return newNames;
        }
    }

    /// <summary>
    /// Names that come before another one. The first ones are the best.
    /// </summary>
    /// <remarks>
    /// A dash comes before the dot of the extension: <c>base-patch.archive</c> is right before <c>base.archive</c>.
    /// </remarks>
    private static IEnumerable<string> GetNamesBefore(string nextName, string originalName)
    {
        var prefix = nextName[..^Extension.Length];
        var shortPrefix = prefix[..Math.Min(prefix.Length, MaxPrefixLength)].TrimEnd();

        yield return $"{shortPrefix}-{originalName}";
        yield return $"{prefix}-{originalName}";

        // In case the others are taken
        yield return $"{prefix}--{originalName}";
        yield return $"{prefix}---{originalName}";
    }

    /// <summary>
    /// The conflicts that have another winner, by new winner and new loser.
    /// </summary>
    private static IEnumerable<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> GetFlippedConflicts(
        Dictionary<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser), long> before,
        Dictionary<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser), long> after)
    {
        return after
            .Where(conflict => conflict.Value > before.GetValueOrDefault(conflict.Key))
            .Select(conflict => conflict.Key)
            .Where(pair => after.GetValueOrDefault((pair.Loser, pair.Winner)) < before.GetValueOrDefault((pair.Loser, pair.Winner)));
    }

    private Dictionary<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser), long> GetConflicts(int[]? positions)
        => _resources.GetConflicts(positions).ToDictionary(conflict => (LoadoutItemGroupId.From(conflict.Winner), LoadoutItemGroupId.From(conflict.Loser)), conflict => conflict.Count);

    /// <summary>
    /// The position of each archive with these names.
    /// </summary>
    private int[] GetPositions(string[] names)
    {
        var positions = new int[_archives.Length];
        var order = _archives.Index()
            .OrderBy(row => row.Item.IsRedMod ? 1 : 0)
            .ThenBy(row => row.Item.IsRedMod ? "" : names[row.Index], StringComparer.Ordinal);
        foreach (var (position, (index, _)) in order.Index()) positions[index] = position;
        return positions;
    }
}
