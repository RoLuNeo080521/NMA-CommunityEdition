using System.Collections.Concurrent;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.DataModel;

/// <inheritdoc/>
internal sealed class ModOrderAdvisor(IConnection connection, ILoadoutManager loadoutManager, IEnumerable<IModOrderProvider> providers) : IModOrderAdvisor
{
    private readonly ConcurrentDictionary<LoadoutId, (LoadoutItemGroupPriorityId[] Order, ModFileRename[] Renames)> _previousOrders = new();

    public async Task<ModOrderAdvice> GetAdvice(LoadoutId loadoutId, CancellationToken cancellationToken)
    {
        var loadout = Loadout.Load(connection.Db, loadoutId);
        var synchronizer = loadout.InstallationInstance.GetGame().Synchronizer;
        var syncTree = await Task.Run(() => synchronizer.BuildSyncTreeFromLastScan(loadout), cancellationToken);

        var infos = await Task.WhenAll(providers.Select(provider => Task.Run(() => provider.GetInfo(loadout, syncTree, cancellationToken), cancellationToken)));
        var mods = GetPriorities(loadout.Db, loadoutId)
            .Select(priority => new ModOrderAdvice.Mod(
                priority.TargetId,
                priority.LoadoutItemGroupPriorityId,
                priority.Target.AsLoadoutItem().Name,
                GetReadOnlyCollection(priority.Target)
            ))
            .ToArray();

        return await Task.Run(() => new ModOrderAdvice(mods, infos), cancellationToken);
    }

    public async Task Apply(LoadoutId loadoutId, ModOrderPreview preview)
    {
        var db = connection.Db;
        var previousOrder = GetPriorities(db, loadoutId).Select(priority => priority.LoadoutItemGroupPriorityId).ToArray();

        // The player may have removed a mod in the meantime
        var renames = preview.Renames.Where(rename => HasPath(db, rename.File, rename.CurrentPath)).ToArray();
        await loadoutManager.SetFileConflictOrder(loadoutId, preview.Order, renames.Select(rename => (rename.File, rename.NewPath)));
        _previousOrders[loadoutId] = (previousOrder, renames);
    }

    public bool CanUndo(LoadoutId loadoutId) => _previousOrders.ContainsKey(loadoutId);

    public async Task Undo(LoadoutId loadoutId)
    {
        if (!_previousOrders.TryRemove(loadoutId, out var previous)) return;

        var db = connection.Db;
        var renames = previous.Renames.Where(rename => HasPath(db, rename.File, rename.NewPath));
        await loadoutManager.SetFileConflictOrder(loadoutId, previous.Order, renames.Select(rename => (rename.File, rename.CurrentPath)));
    }

    private static bool HasPath(IDb db, LoadoutItemWithTargetPathId id, GamePath path)
    {
        var file = LoadoutItemWithTargetPath.Load(db, id);
        return file.IsValid() && file.TargetPath == path;
    }

    private static IEnumerable<LoadoutItemGroupPriority.ReadOnly> GetPriorities(IDb db, LoadoutId loadoutId)
        => LoadoutItemGroupPriority.FindByLoadout(db, loadoutId).OrderBy(static priority => priority.Priority);

    private static LoadoutItemGroupId? GetReadOnlyCollection(LoadoutItemGroup.ReadOnly mod)
    {
        var item = mod.AsLoadoutItem();
        return item.HasParent() && item.Parent.TryGetAsCollectionGroup(out var collection) && collection.IsReadOnly
            ? collection.AsLoadoutItemGroup().LoadoutItemGroupId
            : null;
    }
}
