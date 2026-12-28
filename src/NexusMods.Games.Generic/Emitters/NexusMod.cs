using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.NexusModsLibrary;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// A mod of a loadout that comes from Nexus Mods.
/// </summary>
internal record NexusMod(
    LoadoutItemGroup.ReadOnly Group,
    NexusModsModPageMetadata.ReadOnly ModPage,
    NexusModsFileMetadata.ReadOnly File,
    bool IsEnabled,
    bool IsInReadOnlyCollection);
