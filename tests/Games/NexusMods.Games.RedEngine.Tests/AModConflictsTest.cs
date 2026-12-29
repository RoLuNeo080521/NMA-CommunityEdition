using System.Collections.Frozen;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Backend;
using NexusMods.CrossPlatform;
using NexusMods.Games.Generic;
using NexusMods.Games.TestFramework;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.MnemonicDB.Abstractions.ElementComparers;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.IO;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.RedEngine.Tests;

/// <summary>
/// Base class for the tests of the emitters that read the archives of the mods.
/// </summary>
public abstract class AModConflictsTest<TTest, TGame, TEmitter>(ITestOutputHelper helper) : AIsolatedGameTest<TTest, TGame>(helper)
    where TGame : IGame
    where TEmitter : ILoadoutDiagnosticEmitter
{
    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddOSInterop()
            .AddRuntimeDependencies()
            .AddGenericGameSupport()
            .AddRedEngineGames()
            .AddDiagnosticWriter();
    }

    /// <summary>
    /// The emitter of the game itself, to check that it's registered.
    /// </summary>
    private TEmitter Emitter => Game.DiagnosticEmitters.OfType<TEmitter>().Single();

    protected async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout)
    {
        loadout = Loadout.Load(Connection.Db, loadout.Id);
        var syncTree = (await Synchronizer.BuildSyncTree(loadout)).ToFrozenDictionary();
        return await Emitter.Diagnose(loadout, syncTree, CancellationToken.None).ToArrayAsync();
    }

    protected Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, params (string Path, string Content)[] files)
        => AddMod(loadout, name, files.Select(file => (file.Path, Encoding.UTF8.GetBytes(file.Content))).ToArray());

    protected async Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, params (string Path, byte[] Content)[] files)
    {
        LoadoutItemGroupId mod;
        using (var tx = Connection.BeginTransaction())
        {
            var group = AddEmptyGroup(tx, loadout, name);
            var result = await tx.Commit();
            mod = LoadoutItemGroupId.From(result[group.Value]);
        }

        await AddFiles(loadout, mod, files);
        return mod;
    }

    protected async Task AddExternalChanges(Loadout.ReadOnly loadout, params (string Path, byte[] Content)[] files)
    {
        LoadoutItemGroupId overrides;
        using (var tx = Connection.BeginTransaction())
        {
            var group = new LoadoutOverridesGroup.New(tx, out var id)
            {
                OverridesForId = loadout,
                LoadoutItemGroup = new LoadoutItemGroup.New(tx, id)
                {
                    IsGroup = true,
                    LoadoutItem = new LoadoutItem.New(tx, id) { Name = "Overrides", LoadoutId = loadout },
                },
            };
            var result = await tx.Commit();
            overrides = LoadoutItemGroupId.From(result.Remap(group).Id);
        }

        await AddFiles(loadout, overrides, files);
    }

    protected async Task Disable(LoadoutItemGroupId mod)
    {
        using var tx = Connection.BeginTransaction();
        tx.Add(mod, LoadoutItem.Disabled, Null.Instance);
        await tx.Commit();
    }

    private async Task AddFiles(Loadout.ReadOnly loadout, LoadoutItemGroupId mod, (string Path, byte[] Content)[] files)
    {
        await FileStore.BackupFiles(files.Select(file => new ArchivedFileEntry(
            new MemoryStreamFactory(file.Path, new MemoryStream(file.Content)),
            file.Content.xxHash3(),
            Size.FromLong(file.Content.Length)
        )));

        using var tx = Connection.BeginTransaction();
        foreach (var (path, content) in files)
        {
            _ = new LoadoutFile.New(tx, out var id)
            {
                Hash = content.xxHash3(),
                Size = Size.FromLong(content.Length),
                LoadoutItemWithTargetPath = new LoadoutItemWithTargetPath.New(tx, id)
                {
                    TargetPath = new GamePath(LocationId.Game, path).ToGamePathParentTuple(loadout),
                    LoadoutItem = new LoadoutItem.New(tx, id)
                    {
                        LoadoutId = loadout,
                        Name = path,
                        ParentId = mod,
                    },
                },
            };
        }

        await tx.Commit();
    }
}
