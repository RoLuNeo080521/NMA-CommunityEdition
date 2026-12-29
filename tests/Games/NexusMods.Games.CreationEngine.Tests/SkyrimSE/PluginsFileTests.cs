using FluentAssertions;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.CreationEngine.Tests.SkyrimSE;

public class PluginsFileTests(ITestOutputHelper helper) : ASkyrimPluginTest<PluginsFileTests>(helper)
{
    [Fact]
    public async Task UnrelatedPlugins_FollowThePriorityOfTheirMods()
    {
        // Without an order of their own, these plugins would be in another one each time the app starts
        string[] names = ["Hotel", "Alpha", "Golf", "Bravo", "Foxtrot", "Charlie", "Echo", "Delta"];

        var loadout = await CreateLoadout();
        foreach (var name in names) await AddMod(loadout, name, ($"Data/{name}.esp", CreatePlugin($"{name}.esp")));

        (await GetPluginsFile(loadout)).Should().Equal(names.Select(name => $"*{name}.esp"), "the last installed mod wins");

        var hotel = GetPriority("Hotel");
        await LoadoutManager.WinAllFileConflicts([hotel]);

        (await GetPluginsFile(loadout)).Should().Equal([..names[1..].Select(name => $"*{name}.esp"), "*Hotel.esp"], "the player chose another order");
        return;

        LoadoutItemGroupPriorityId GetPriority(string mod) => LoadoutItemGroupPriority
            .FindByLoadout(Connection.Db, loadout)
            .Single(priority => priority.Target.AsLoadoutItem().Name == mod)
            .LoadoutItemGroupPriorityId;
    }

    [Fact]
    public async Task PluginsOfTheSameMod_AreInAlphabeticalOrder()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod", ("Data/c.esp", CreatePlugin("c.esp")), ("Data/A.esp", CreatePlugin("A.esp")), ("Data/b.esp", CreatePlugin("b.esp")));

        (await GetPluginsFile(loadout)).Should().Equal("*A.esp", "*b.esp", "*c.esp");
    }

    [Fact]
    public async Task MastersComeFirst_WhateverThePriority()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Patch", ("Data/Patch.esp", CreatePlugin("Patch.esp", "Mod.esp", "Library.esm")));
        await AddMod(loadout, "Mod", ("Data/Mod.esp", CreatePlugin("Mod.esp", "Library.esm", "Missing.esm")));
        await AddMod(loadout, "Light", ("Data/Light.esl", CreatePlugin("Light.esl")));
        await AddMod(loadout, "Library", ("Data/Library.esm", CreatePlugin("Library.esm")));

        (await GetPluginsFile(loadout)).Should().Equal("*Library.esm", "*Light.esl", "*Mod.esp", "*Patch.esp");
    }

    [Fact]
    public async Task ExternalChanges_ComeAfterTheMods()
    {
        var loadout = await CreateLoadout();
        await AddExternalChanges(loadout, ("Data/A.esp", CreatePlugin("A.esp")));
        await AddMod(loadout, "Mod", ("Data/B.esp", CreatePlugin("B.esp")));

        (await GetPluginsFile(loadout)).Should().Equal("*B.esp", "*A.esp");
    }

    [Fact]
    public async Task EachSynchronization_WritesTheFile()
    {
        var loadout = await CreateLoadout();
        foreach (var name in (string[])["A.esp", "B.esp", "C.esp"])
        {
            await AddMod(loadout, name, ($"Data/{name}", CreatePlugin(name)));
            loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));

            var content = await loadout.InstallationInstance.Locations.ToAbsolutePath(Game.PluginsFile).ReadAllTextAsync();
            content.Should().EndWith($"*{name}{Environment.NewLine}", "the synchronization just before changed the file too, which isn't a change of the player");
        }
    }

    [Fact]
    public async Task FileChangedOutsideOfTheApp_IsKeptUntilTheNextSynchronization()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod", ("Data/A.esp", CreatePlugin("A.esp")));
        loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));

        var file = loadout.InstallationInstance.Locations.ToAbsolutePath(Game.PluginsFile);
        var content = await file.ReadAllTextAsync();
        await file.WriteAllTextAsync("*Other.esp");

        loadout = await Synchronizer.Synchronize(loadout);
        (await file.ReadAllTextAsync()).Should().Be("*Other.esp");

        await Synchronizer.Synchronize(loadout);
        (await file.ReadAllTextAsync()).Should().Be(content);
    }

    private async Task<string[]> GetPluginsFile(Loadout.ReadOnly loadout)
    {
        loadout = Loadout.Load(Connection.Db, loadout.Id);
        var pluginsFile = ((ALoadoutSynchronizer)Synchronizer).IntrinsicFiles(loadout)[Game.PluginsFile];

        var stream = new MemoryStream();
        await pluginsFile.Write(stream, loadout, await Synchronizer.BuildSyncTree(loadout));

        stream.Position = 0;
        return (await new StreamReader(stream).ReadToEndAsync()).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[1..];
    }
}
