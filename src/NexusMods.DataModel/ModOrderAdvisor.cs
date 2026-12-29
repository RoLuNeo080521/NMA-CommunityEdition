using System.Collections.Concurrent;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.DataModel;

/// <inheritdoc/>
internal sealed class ModOrderAdvisor(IConnection connection, ILoadoutManager loadoutManager, IEnumerable<IModOrderProvider> providers) : IModOrderAdvisor
{
    private readonly ConcurrentDictionary<LoadoutId, LoadoutItemGroupPriorityId[]> _previousOrders = new();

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

    public async Task Apply(LoadoutId loadoutId, LoadoutItemGroupPriorityId[] order)
    {
        var previousOrder = GetPriorities(connection.Db, loadoutId).Select(priority => priority.LoadoutItemGroupPriorityId).ToArray();
        await loadoutManager.SetFileConflictOrder(loadoutId, order);
        _previousOrders[loadoutId] = previousOrder;
    }

    public bool CanUndo(LoadoutId loadoutId) => _previousOrders.ContainsKey(loadoutId);

    public async Task Undo(LoadoutId loadoutId)
    {
        if (!_previousOrders.TryRemove(loadoutId, out var previousOrder)) return;
        await loadoutManager.SetFileConflictOrder(loadoutId, previousOrder);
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
