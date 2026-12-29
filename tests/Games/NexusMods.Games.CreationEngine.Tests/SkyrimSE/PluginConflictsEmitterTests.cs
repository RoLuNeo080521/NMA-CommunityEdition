using System.Collections.Frozen;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Fallout4;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Skyrim;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Games.CreationEngine.Emitters;
using NexusMods.Games.CreationEngine.Plugins;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

using IKeywordGetter = Mutagen.Bethesda.Skyrim.IKeywordGetter;
using NavigationMeshInfoMap = Mutagen.Bethesda.Skyrim.NavigationMeshInfoMap;
using Weapon = Mutagen.Bethesda.Skyrim.Weapon;
using Worldspace = Mutagen.Bethesda.Skyrim.Worldspace;

namespace NexusMods.Games.CreationEngine.Tests.SkyrimSE;

public class PluginConflictsEmitterTests(ITestOutputHelper helper) : ASkyrimPluginTest<PluginConflictsEmitterTests>(helper)
{
    private const string Skyrim = "Skyrim.esm";
    private static readonly FormKey Sword = FormKey.Factory("012EB7:Skyrim.esm");
    private static readonly FormKey Axe = FormKey.Factory("013790:Skyrim.esm");

    protected override IServiceCollection AddServices(IServiceCollection services) => base.AddServices(services).AddDiagnosticWriter();

    [Fact]
    public async Task SameRecords_AreASingleSuggestion()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "A"); AddWeapon(mod, Axe, "A"); });
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "B"); AddWeapon(mod, Axe, "B"); });

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion, "most conflicts are harmless");
        var writer = ServiceProvider.GetRequiredService<IDiagnosticWriter>();
        diagnostic.FormatSummary(writer).Should().Be("2 enabled mods change the same records of the game");
        diagnostic.FormatDetails(writer).Should().Contain("- **Mod B** replaces 2 records of **Mod A**");
    }

    [Fact]
    public async Task Winner_FollowsTheOrderOfTheMods()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "A"));
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "B"));

        var modA = LoadoutItemGroupPriority.FindByLoadout(Connection.Db, loadout).Single(priority => priority.Target.AsLoadoutItem().Name == "Mod A");
        await LoadoutManager.WinAllFileConflicts([modA.LoadoutItemGroupPriorityId]);

        (await GetConflicts(loadout)).Should().Equal("- **Mod A** replaces 1 record of **Mod B**");
    }

    [Fact]
    public async Task PluginsWithTheMasterFlag_LoadBeforeTheOthers()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Normal", "a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "normal"));
        await AddPlugin(loadout, "Flagged", "b.esp", [Skyrim], mod =>
        {
            mod.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Master;
            AddWeapon(mod, Sword, "flagged");
        });

        (await GetConflicts(loadout)).Should().Equal("- **Normal** replaces 1 record of **Flagged**");
    }

    [Fact]
    public async Task DifferentOrIdenticalRecords_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "same"); mod.Weapons.AddNew("NewA").Name = "A"; });
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "same"); mod.Weapons.AddNew("NewB").Name = "B"; });
        await AddPlugin(loadout, "Mod C", "c.esp", [Skyrim], mod => AddWeapon(mod, Axe, "C"));

        (await Diagnose(loadout)).Should().BeEmpty("new records of two mods never collide, even with the same ID");
    }

    [Fact]
    public async Task IdenticalRecords_CanReferToAMasterWithAnotherIndex()
    {
        // The keyword is of Dawnguard.esm: 01 in the first plugin, 02 in the second one
        var keyword = FormKey.Factory("0142C1:Dawnguard.esm");

        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim, "Dawnguard.esm"], mod => AddWeapon(mod, Sword, "same", keyword));
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim, "Update.esm", "Dawnguard.esm"], mod => AddWeapon(mod, Sword, "same", keyword));
        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task RecordsThatReferToDifferentMasters_AreNotTheSame()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim, "Update.esm"], mod => AddWeapon(mod, Sword, "same", FormKey.Factory("0142C1:Skyrim.esm")));
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim, "Update.esm"], mod => AddWeapon(mod, Sword, "same", FormKey.Factory("0142C1:Update.esm")));

        (await GetConflicts(loadout)).Should().Equal("- **Mod B** replaces 1 record of **Mod A**");
    }

    [Fact]
    public async Task RecordsThatReferToNewOnes_AreNeverTheSame()
    {
        // Both plugins add their own keyword, with the first free ID: the bytes of the swords are the same
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "same", mod.Keywords.AddNew("KeywordA").FormKey));
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "same", mod.Keywords.AddNew("KeywordB").FormKey));

        (await GetConflicts(loadout)).Should().Equal("- **Mod B** replaces 1 record of **Mod A**");
    }

    [Fact]
    public async Task Patch_ResolvesTheConflictsOfItsMasters()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "A"); AddWeapon(mod, Axe, "A"); });
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => { AddWeapon(mod, Sword, "B"); AddWeapon(mod, Axe, "B"); });
        await AddPlugin(loadout, "Patch", "patch.esp", [Skyrim, "a.esp", "b.esp"], mod => AddWeapon(mod, Sword, "A and B"));

        (await GetConflicts(loadout)).Should().Equal(["- **Mod B** replaces 1 record of **Mod A**"], "the patch only has the sword");

        await AddPlugin(loadout, "Library", "library.esp", [Skyrim], _ => { });
        await AddPlugin(loadout, "Mod C", "c.esp", [Skyrim, "library.esp"], mod => AddWeapon(mod, Sword, "C"));

        (await GetConflicts(loadout)).Should().BeEquivalentTo(
            ["- **Mod B** replaces 1 record of **Mod A**", "- **Mod C** replaces 1 record of **Patch**"],
            "only the patch loses its sword, which has the ones of the mods it was made for"
        );
    }

    [Fact]
    public async Task PluginsOfTheSameModOrOfADisabledOne_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A",
            ("Data/a.esp", CreatePlugin("a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "A"))),
            ("Data/a2.esp", CreatePlugin("a2.esp", [Skyrim], mod => AddWeapon(mod, Sword, "A2"))),
            ("Data/Optional/b.esp", CreatePlugin("b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "not loaded")))
        );
        await DisableItem(await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "B")));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task DataOfTheCreationKit_IsIgnored()
    {
        var tamriel = FormKey.Factory("00003C:Skyrim.esm");
        var navigation = FormKey.Factory("012FB4:Skyrim.esm");

        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => AddWorld(mod, "Skyrim", 1));
        // More than 64 KB
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => AddWorld(mod, "Skyrim", 100_000));
        (await Diagnose(loadout)).Should().BeEmpty();

        await AddPlugin(loadout, "Mod C", "c.esp", [Skyrim], mod => AddWorld(mod, "Another name", 1));
        (await GetConflicts(loadout)).Should().HaveCount(2);
        return;

        void AddWorld(SkyrimMod mod, string name, int offsetSize)
        {
            mod.Worldspaces.Add(new Worldspace(tamriel, SkyrimRelease.SkyrimSE) { Name = name, OffsetData = new byte[offsetSize] });
            mod.NavigationMeshInfoMaps.Add(new NavigationMeshInfoMap(navigation, SkyrimRelease.SkyrimSE) { NavMeshVersion = (uint)offsetSize });
        }
    }

    [Fact]
    public async Task CompressedRecords_AreCompared()
    {
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Compressed", "a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "same").IsCompressed = true);
        await AddPlugin(loadout, "Not compressed", "b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "same"));
        (await Diagnose(loadout)).Should().BeEmpty();

        await AddPlugin(loadout, "Also compressed", "c.esp", [Skyrim], mod => AddWeapon(mod, Sword, "other").IsCompressed = true);
        (await GetConflicts(loadout)).Should().HaveCount(2);
    }

    [Fact]
    public async Task DamagedPlugin_DoesNotHideTheOtherConflicts()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Damaged", ("Data/0.esp", CreatePlugin("0.esp", [Skyrim], mod => AddWeapon(mod, Sword, "0"))[..^1]));
        await AddPlugin(loadout, "Mod A", "a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "A"));
        await AddPlugin(loadout, "Mod B", "b.esp", [Skyrim], mod => AddWeapon(mod, Sword, "B"));

        // The headers of its records are right, but not the compressed data
        var compressed = CreatePlugin("z.esp", [Skyrim], mod => AddWeapon(mod, Sword, new string('z', 1000)).IsCompressed = true);
        compressed.AsSpan(compressed.Length - 20).Fill(0xFF);
        await AddMod(loadout, "Damaged data", ("Data/z.esp", compressed));

        // The first time, the conflicts with the plugin whose data is damaged are left out
        await Diagnose(loadout);
        (await GetConflicts(loadout)).Should().Equal("- **Mod B** replaces 1 record of **Mod A**");
    }

    [Fact]
    public void PluginsOfFallout4_AreRead()
    {
        var mod = new Fallout4Mod(ModKey.FromFileName("a.esp"), Fallout4Release.Fallout4);
        mod.Weapons.Add(new Mutagen.Bethesda.Fallout4.Weapon(FormKey.Factory("004822:Fallout4.esm"), Fallout4Release.Fallout4));
        mod.Weapons.AddNew("NewWeapon");
        var stream = new MemoryStream();
        mod.WriteToBinary(stream, new BinaryWriteParameters { ModKey = ModKeyOption.NoCheck });

        var plugin = PluginRecords.Read(new MemoryStream(stream.ToArray()), onlyHeader: false);

        plugin.Masters.Should().Equal(ModKey.FromFileName("Fallout4.esm"));
        plugin.Records.Should().ContainSingle("the other weapon isn't one of the game");
    }

    public static TheoryData<string, byte[]> DamagedPlugins()
    {
        var plugin = CreatePlugin("a.esp", [Skyrim], mod => AddWeapon(mod, Sword, "A"));
        return new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "another format", new byte[1000] },
            { "without the end of its header", plugin[..30] },
            { "without the end of its last record", plugin[..^1] },
            { "with something after its last record", [..plugin, 0] },
        };
    }

    [Theory]
    [MemberData(nameof(DamagedPlugins))]
    public void DamagedPlugin_ThrowsInvalidData(string reason, byte[] content)
    {
        var act = () => PluginRecords.Read(new MemoryStream(content), onlyHeader: false);
        act.Should().Throw<InvalidDataException>(because: reason);
    }

    private Task<LoadoutItemGroupId> AddPlugin(Loadout.ReadOnly loadout, string name, string fileName, string[] masters, Action<SkyrimMod> addRecords)
        => AddMod(loadout, name, ($"Data/{fileName}", CreatePlugin(fileName, masters, addRecords)));

    private static Weapon AddWeapon(SkyrimMod mod, FormKey id, string name, FormKey? keyword = null)
    {
        var weapon = new Weapon(id, SkyrimRelease.SkyrimSE) { Name = name };
        if (keyword is not null) weapon.Keywords = [keyword.Value.ToLink<IKeywordGetter>()];
        mod.Weapons.Add(weapon);
        return weapon;
    }

    private async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout)
    {
        loadout = Loadout.Load(Connection.Db, loadout.Id);
        var syncTree = (await Synchronizer.BuildSyncTree(loadout)).ToFrozenDictionary();
        return await Game.DiagnosticEmitters.OfType<PluginConflictsEmitter>().Single().Diagnose(loadout, syncTree, CancellationToken.None).ToArrayAsync();
    }

    private async Task<string[]> GetConflicts(Loadout.ReadOnly loadout)
    {
        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;
        return diagnostic.Should().BeOfType<Diagnostic<Diagnostics.PluginConflictsMessageData>>().Which.MessageData.Conflicts.Split('\n');
    }
}
