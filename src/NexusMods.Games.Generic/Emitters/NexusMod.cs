using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Extensions;
using NexusMods.Abstractions.NexusModsLibrary;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// A mod of a loadout that comes from Nexus Mods.
/// </summary>
internal record NexusMod(
    LoadoutItemGroup.ReadOnly Group,
    NexusModsModPageMetadata.ReadOnly ModPage,
    NexusModsFileMetadata.ReadOnly File,
    bool IsEnabled,
    bool IsInReadOnlyCollection)
{
    /// <summary>
    /// The mods of the loadout that come from Nexus Mods, enabled or not, in the order they were added.
    /// </summary>
    public static NexusMod[] FindByLoadout(Loadout.ReadOnly loadout)
    {
        return LoadoutItem.FindByLoadout(loadout.Db, loadout)
            .OfTypeLoadoutItemGroup()
            .OfTypeLibraryLinkedLoadoutItem()
            .Select(linkedItem => linkedItem.LibraryItem.TryGetAsNexusModsLibraryItem(out var nexusModsLibraryItem)
                ? new NexusMod(
                    linkedItem.AsLoadoutItemGroup(),
                    nexusModsLibraryItem.ModPageMetadata,
                    nexusModsLibraryItem.FileMetadata,
                    IsEnabled: linkedItem.AsLoadoutItemGroup().AsLoadoutItem().IsEnabled(),
                    IsInReadOnlyCollection: IsFromReadOnlyCollection(linkedItem.AsLoadoutItemGroup().AsLoadoutItem()))
                : null)
            .OfType<NexusMod>()
            .OrderBy(mod => mod.Group.Id)
            .ToArray();
    }

    /// <summary>
    /// Whether the nearest collection of the item is read-only, like a collection installed from Nexus Mods.
    /// </summary>
    private static bool IsFromReadOnlyCollection(LoadoutItem.ReadOnly item)
    {
        foreach (var parent in item.GetThisAndParents())
        {
            if (parent.TryGetAsLoadoutItemGroup(out var group) && group.TryGetAsCollectionGroup(out var collectionGroup))
                return collectionGroup.IsReadOnly;
        }

        return false;
    }
}
