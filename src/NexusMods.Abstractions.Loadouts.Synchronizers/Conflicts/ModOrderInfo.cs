using JetBrains.Annotations;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;

/// <summary>
/// Knows some of the conflicts between the mods of a loadout, or which mods should win over others.
/// </summary>
[PublicAPI]
public interface IModOrderProvider
{
    /// <summary>
    /// Gets what the provider knows about the enabled mods of a loadout.
    /// </summary>
    Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken);
}

/// <summary>
/// What a provider knows about the order of the mods.
/// </summary>
/// <param name="Conflicts">The conflicts between the mods, with the ones that win now.</param>
/// <param name="Rules">The mods that should win over others. A rule only matters if both mods are in conflict.</param>
/// <param name="Warnings">What couldn't be checked, in full sentences for the player.</param>
[PublicAPI]
public record ModOrderInfo(IReadOnlyCollection<ModOrderConflict> Conflicts, IReadOnlyCollection<ModOrderRule> Rules, IReadOnlyCollection<string> Warnings)
{
    /// <summary>
    /// Nothing to say.
    /// </summary>
    public static readonly ModOrderInfo Empty = new([], [], []);
}

/// <summary>
/// Two enabled mods that have different versions of the same things.
/// </summary>
/// <param name="Winner">The mod whose version the game uses.</param>
/// <param name="Loser">The mod whose version is ignored.</param>
/// <param name="Count">The number of things in conflict, or zero when only the order matters.</param>
/// <param name="Unit">What they are, like a file.</param>
/// <param name="ManualFix">What the player can do when the app can't change the winner. Null when it can.</param>
/// <param name="FileOrder">Changes the winner when it depends on the names of the files, instead of the priority of the mods.</param>
[PublicAPI]
public record ModOrderConflict(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser, long Count, string Unit, string? ManualFix = null, IModFileOrder? FileOrder = null);

/// <summary>
/// An order that depends on the names of some files of the mods.
/// </summary>
[PublicAPI]
public interface IModFileOrder
{
    /// <summary>
    /// Finds the files to rename so that mods win conflicts that they lose now. It doesn't rename them.
    /// </summary>
    ModFileOrderPreview GetPreview(IReadOnlyCollection<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> changes);
}

/// <summary>
/// What it takes for mods to win conflicts that depend on the names of their files.
/// </summary>
/// <param name="Renames">The files to rename.</param>
/// <param name="OtherChanges">The other conflicts that get another winner.</param>
/// <param name="Impossible">The changes that can't be made with the other ones.</param>
[PublicAPI]
public record ModFileOrderPreview(
    IReadOnlyList<ModFileRename> Renames,
    IReadOnlyList<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> OtherChanges,
    IReadOnlyList<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> Impossible);

/// <summary>
/// A file of a mod to rename.
/// </summary>
[PublicAPI]
public record ModFileRename(LoadoutItemGroupId Mod, LoadoutItemWithTargetPathId File, GamePath CurrentPath, GamePath NewPath);

/// <summary>
/// A mod that should win over another one.
/// </summary>
/// <param name="Winner">The mod that should win.</param>
/// <param name="Loser">The mod that should lose.</param>
/// <param name="Reason">Why.</param>
/// <param name="Explanation">The reason in a full sentence for the player.</param>
[PublicAPI]
public record ModOrderRule(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser, ModOrderReason Reason, string Explanation);

/// <summary>
/// Why a mod should win over another one. The first ones are the most reliable: they win over the next ones when
/// the reasons contradict each other.
/// </summary>
[PublicAPI]
public enum ModOrderReason
{
    /// <summary>
    /// The curator of the collection that has both mods says so.
    /// </summary>
    Collection,

    /// <summary>
    /// The mod has a plugin that requires one of the other mod.
    /// </summary>
    RequiredPlugin,

    /// <summary>
    /// The mod is an update or an optional file for the other one, from the same mod page.
    /// </summary>
    SameModPage,

    /// <summary>
    /// The mod requires the other one.
    /// </summary>
    Requirement,

    /// <summary>
    /// A community list has a rule for these mods.
    /// </summary>
    CommunityRule,

    /// <summary>
    /// A community list has a rule for the kinds of mods they are.
    /// </summary>
    CommunityGroup,

    /// <summary>
    /// The mod changes fewer things than the other one.
    /// </summary>
    MoreSpecific,

    /// <summary>
    /// The other mod replaces everything in this one. The player may as well not need the mod anymore.
    /// </summary>
    Hidden,

    /// <summary>
    /// There is no reason: the mod can win if the player wants it to.
    /// </summary>
    PlayerChoice,
}
