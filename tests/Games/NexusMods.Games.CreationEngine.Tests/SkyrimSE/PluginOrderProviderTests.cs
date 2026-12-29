using System.Net;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.CreationEngine.Tests.SkyrimSE;

public class PluginOrderProviderTests(ITestOutputHelper helper) : ASkyrimPluginTest<PluginOrderProviderTests>(helper)
{
    private const string Skyrim = "Skyrim.esm";

    private readonly FakeMasterlist _masterlist = new();

    protected override IServiceCollection AddServices(IServiceCollection services)
        => base.AddServices(services).AddSingleton(new HttpClient(_masterlist));

    [Fact]
    public async Task PluginsInConflict_FollowTheGroupsOfLoot()
    {
        _masterlist.Content = """
            groups: [ { name: 'default' }, { name: 'Late Loaders', after: [ 'default' ] } ]
            plugins: [ { name: 'Late.esp', group: 'Late Loaders' } ]
            """;
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Late Mod", "Late.esp", 1, 2);
        await AddPlugin(loadout, "Other Mod", "Other.esp", 2);
        await AddPlugin(loadout, "Unrelated Mod", "Unrelated.esp", 5);

        var advice = await GetAdvice(loadout);

        var suggestion = advice.Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Late Mod");
        suggestion.Reason.Should().Be(ModOrderReason.CommunityGroup);
        var change = suggestion.Changes.Should().ContainSingle().Which;
        change.LoserName.Should().Be("Other Mod");
        change.Explanation.Should().Be("LOOT loads Late.esp (Late Loaders) after Other.esp (default).");
        change.Conflicts.Should().Be("1 record");

        await Apply(loadout, advice);
        (await GetPlugins(loadout)).Should().Equal("Other.esp", "Late.esp", "Unrelated.esp");
        (await GetAdvice(loadout)).Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task PrecisePlugins_FollowLootWithoutAnyConflict()
    {
        _masterlist.Content = """
            plugins:
              - name: 'A.esp'
                after:
                  - 'C.esp'
                  - { name: 'D.esp', condition: 'active("Missing.esp")' }
                  - 'Missing.esp'
              - { name: 'E.esp', after: [ 'D.esp' ] }
            """;
        var loadout = await CreateLoadout();
        foreach (var name in (string[])["A", "B", "C", "D", "E"]) await AddPlugin(loadout, name, $"{name}.esp");

        var advice = await GetAdvice(loadout);

        var suggestion = advice.Suggestions.Should().ContainSingle().Which;
        suggestion.Reason.Should().Be(ModOrderReason.CommunityRule);
        suggestion.Changes.Should().ContainSingle().Which.Should().Be(new ModOrderChange(suggestion.Changes[0].Loser, "C", "LOOT loads A.esp after C.esp.", Conflicts: ""));

        await Apply(loadout, advice);
        (await GetPlugins(loadout)).Should().Equal("B.esp", "C.esp", "A.esp", "D.esp", "E.esp");
    }

    [Fact]
    public async Task PluginWithTheFewestRecords_Wins()
    {
        _masterlist.Content = "plugins: []";
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Tweak", "Tweak.esp", 3);
        await AddPlugin(loadout, "Overhaul", "Overhaul.esp", 1, 2, 3, 4);

        var suggestion = (await GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;

        suggestion.WinnerName.Should().Be("Tweak");
        suggestion.Reason.Should().Be(ModOrderReason.MoreSpecific);
        suggestion.Changes[0].Explanation.Should().Be("Tweak.esp changes fewer records than Overhaul.esp: 1 instead of 4.");
    }

    [Fact]
    public async Task MasterPlugins_CannotMoveAfterTheOthers()
    {
        _masterlist.Content = "plugins: [ { name: 'Master.esm', after: [ 'Other.esp' ] } ]";
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Master", "Master.esm", 3);
        await AddPlugin(loadout, "Other", "Other.esp", 1, 2, 3);

        (await GetAdvice(loadout)).Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task ModThatRequiresThePluginOfAnotherOne_WinsForTheirFiles()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Patch", ("Data/Patch.esp", CreatePlugin("Patch.esp", "Base.esp")), ("Data/meshes/a.nif", [1]), ("Data/meshes/b.nif", [1]));
        await AddMod(loadout, "Base", ("Data/Base.esp", CreatePlugin("Base.esp")), ("Data/meshes/a.nif", [2]));

        var suggestion = (await GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;

        suggestion.WinnerName.Should().Be("Patch");
        suggestion.Reason.Should().Be(ModOrderReason.RequiredPlugin);
        suggestion.Changes.Should().ContainSingle().Which.Should().Be(new ModOrderChange(suggestion.Changes[0].Loser, "Base", "Patch.esp requires Base.esp.", "1 file"));
    }

    [Fact]
    public async Task WithoutTheListOfLoot_ThePlayerIsTold()
    {
        _masterlist.Content = null;
        var loadout = await CreateLoadout();
        await AddPlugin(loadout, "Tweak", "Tweak.esp", 3);
        await AddPlugin(loadout, "Overhaul", "Overhaul.esp", 1, 2, 3, 4);

        var advice = await GetAdvice(loadout);

        advice.Suggestions.Should().BeEmpty("LOOT may have another rule for them");
        advice.Warnings.Should().ContainSingle().Which.Should().Contain("LOOT couldn't be downloaded");
    }

    private Task AddPlugin(Loadout.ReadOnly loadout, string mod, string fileName, params uint[] records)
    {
        var plugin = CreatePlugin(fileName, [Skyrim], skyrimMod =>
        {
            foreach (var record in records) skyrimMod.Weapons.Add(new Weapon(new FormKey(ModKey.FromFileName(Skyrim), 0x12000 + record), SkyrimRelease.SkyrimSE) { Name = mod });
        });
        return AddMod(loadout, mod, ($"Data/{fileName}", plugin));
    }

    private Task<ModOrderAdvice> GetAdvice(Loadout.ReadOnly loadout) => ServiceProvider.GetRequiredService<IModOrderAdvisor>().GetAdvice(loadout);

    private Task Apply(Loadout.ReadOnly loadout, ModOrderAdvice advice)
        => ServiceProvider.GetRequiredService<IModOrderAdvisor>().Apply(loadout, advice.GetPreview(advice.Suggestions).Order);

    private async Task<string[]> GetPlugins(Loadout.ReadOnly loadout)
    {
        loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));
        var content = await loadout.InstallationInstance.Locations.ToAbsolutePath(Game.PluginsFile).ReadAllTextAsync();
        return content.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[1..].Select(line => line[1..]).ToArray();
    }

    private class FakeMasterlist : HttpMessageHandler
    {
        public string? Content { get; set; } = "plugins: []";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri!.ToString().Should().Be("https://raw.githubusercontent.com/loot/skyrimse/master/masterlist.yaml");
            return Task.FromResult(Content is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage { Content = new StringContent(Content) });
        }
    }
}
