using System.Collections.Frozen;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Loadouts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Games.CreationEngine.Emitters;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.CreationEngine.Tests.SkyrimSE;

public class DamagedPluginTests(ITestOutputHelper helper) : ASkyrimPluginTest<DamagedPluginTests>(helper)
{
    protected override IServiceCollection AddServices(IServiceCollection services) => base.AddServices(services).AddDiagnosticWriter();

    public static TheoryData<string, byte[]> DamagedPlugins()
    {
        var plugin = CreatePlugin("a.esp", ["Skyrim.esm"], mod => mod.Weapons.Add(new Weapon(FormKey.Factory("012EB7:Skyrim.esm"), SkyrimRelease.SkyrimSE)));
        return new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "zeros", new byte[1000] },
            { "text", Encoding.UTF8.GetBytes(new string('x', 1000)) },
            { "without the end of its header", plugin[..30] },
            { "without the end of its last record", plugin[..^1] },
            { "with something after its last record", [..plugin, 0] },
        };
    }

    [Theory]
    [MemberData(nameof(DamagedPlugins))]
    public void Reader_ThrowsInvalidData(string reason, byte[] content)
    {
        var act = () => PluginRecords.Read(new MemoryStream(content), onlyHeader: false);
        act.Should().Throw<InvalidDataException>(because: reason);
    }

    [Theory]
    [MemberData(nameof(DamagedPlugins))]
    public async Task DamagedPlugin_IsReportedAndLeftOut(string reason, byte[] content)
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("Data/A.esp", CreatePlugin("A.esp")));
        await AddMod(loadout, "Damaged Mod", ("Data/Damaged.esp", content));
        await AddMod(loadout, "Mod B", ("Data/B.esp", CreatePlugin("B.esp", "Damaged.esp")));

        // Neither the health check nor applying the loadout stop because of it
        loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));
        var diagnostics = await Diagnose(loadout);

        var pluginsFile = await loadout.InstallationInstance.Locations.ToAbsolutePath(Game.PluginsFile).ReadAllTextAsync();
        pluginsFile.Split(Environment.NewLine)[1..].Should().Equal(["*A.esp", "*B.esp", ""], because: reason);

        var diagnostic = diagnostics.Should().ContainSingle("the master of B is there, although it's damaged").Which;
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning, "the game works without it");
        diagnostic.FormatSummary(ServiceProvider.GetRequiredService<IDiagnosticWriter>()).Should().Be("The plugin Damaged.esp of Damaged Mod is damaged");
    }

    [Fact]
    public async Task OtherPlugins_AreNotReported()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("Data/A.esp", CreatePlugin("A.esp")), ("Data/Optional/B.esp", []));
        await DisableItem(await AddMod(loadout, "Damaged Mod", ("Data/Damaged.esp", [])));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task MissingMasters_AreStillReported()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("Data/A.esp", CreatePlugin("A.esp", "Missing.esm", "Disabled’s.esm")));
        await DisableItem(await AddMod(loadout, "Mod B", ("Data/Disabled’s.esm", CreatePlugin("Disabled’s.esm"))));

        var writer = ServiceProvider.GetRequiredService<IDiagnosticWriter>();
        (await Diagnose(loadout)).Select(diagnostic => diagnostic.FormatSummary(writer)).Should().BeEquivalentTo(
            "A.esp requires Missing.esm which is not installed",
            "A.esp requires Disabled’s.esm which is installed in Mod B but is disabled"
        );
    }

    private async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout)
    {
        loadout = Loadout.Load(Connection.Db, loadout.Id);
        var syncTree = (await Synchronizer.BuildSyncTree(loadout)).ToFrozenDictionary();
        return await Game.DiagnosticEmitters
            .OfType<ILoadoutDiagnosticEmitter>()
            .Where(emitter => emitter is DamagedPluginEmitter or MissingMasterEmitter)
            .ToAsyncEnumerable()
            .SelectMany(emitter => emitter.Diagnose(loadout, syncTree, CancellationToken.None))
            .ToArrayAsync();
    }
}
