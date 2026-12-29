using System.Collections.Frozen;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Backend;
using NexusMods.CrossPlatform;
using NexusMods.Games.Generic;
using NexusMods.Games.TestFramework;
using NexusMods.Sdk.Games;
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
    // Initialized before the base constructor calls AddServices
    private readonly FakeRules _rules = new();

    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddOSInterop()
            .AddRuntimeDependencies()
            .AddGenericGameSupport()
            .AddRedEngineGames()
            .AddDiagnosticWriter()
            .AddSingleton<IModOrderProvider>(_rules);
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

    /// <summary>
    /// Gets the recommended order when a mod requires another one.
    /// </summary>
    protected Task<ModOrderAdvice> GetAdvice(Loadout.ReadOnly loadout, LoadoutItemGroupId winner, LoadoutItemGroupId loser)
    {
        _rules.Rule = new ModOrderRule(winner, loser, ModOrderReason.Requirement, "One requires the other.");
        return ServiceProvider.GetRequiredService<IModOrderAdvisor>().GetAdvice(loadout);
    }

    private class FakeRules : IModOrderProvider
    {
        public ModOrderRule? Rule { get; set; }

        public Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
            => Task.FromResult(ModOrderInfo.Empty with { Rules = Rule is null ? [] : [Rule] });
    }

    protected Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, params (string Path, string Content)[] files)
        => AddMod(loadout, name, files.Select(file => (file.Path, Encoding.UTF8.GetBytes(file.Content))).ToArray());
}
