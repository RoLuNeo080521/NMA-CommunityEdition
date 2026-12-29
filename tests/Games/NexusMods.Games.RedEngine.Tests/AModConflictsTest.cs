using System.Collections.Frozen;
using System.Text;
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
}
