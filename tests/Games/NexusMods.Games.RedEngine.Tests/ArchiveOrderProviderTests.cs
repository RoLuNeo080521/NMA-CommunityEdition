using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Games.RedEngine.Cyberpunk2077;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;
using NexusMods.StandardGameLocators.TestHelpers;
using Xunit.Abstractions;

namespace NexusMods.Games.RedEngine.Tests;

public class ArchiveOrderProviderTests(ITestOutputHelper helper) : AModConflictsTest<ArchiveOrderProviderTests, Cyberpunk2077Game, ArchiveConflictsEmitter>(helper)
{
    private const string Mesh = @"base\test\a.mesh";
    private const string Texture = @"base\test\a.xbm";

    private IModOrderAdvisor Advisor => ServiceProvider.GetRequiredService<IModOrderAdvisor>();

    protected override IServiceCollection AddServices(IServiceCollection services)
        => base.AddServices(services).AddUniversalGameLocator<Cyberpunk2077Game>(new Version("1.61"));

    [Fact]
    public async Task ArchiveOfAPatch_IsRenamedToWin()
    {
        var loadout = await CreateLoadout();
        var baseMod = await AddArchive(loadout, "Base", "base.archive", Mesh);
        var patch = await AddArchive(loadout, "Patch", "patch.archive", Mesh);
        loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));

        var advice = await GetAdvice(loadout, winner: patch, loser: baseMod);

        var suggestion = advice.Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Patch");
        suggestion.Reason.Should().Be(ModOrderReason.Requirement);
        suggestion.Changes.Should().ContainSingle().Which.Conflicts.Should().Be("1 resource");
        advice.Notes.Should().BeEmpty();

        var preview = advice.GetPreview(advice.Suggestions);
        preview.Impossible.Should().BeEmpty();
        preview.OtherChanges.Should().BeEmpty();
        (await GetArchives(loadout)).Should().Equal(["base.archive", "patch.archive"], "nothing changes before the player accepts");

        await Advisor.Apply(loadout, preview);
        (await GetArchives(loadout)).Should().Equal("base-patch.archive", "base.archive");
        (await GetAdvice(loadout, winner: patch, loser: baseMod)).Suggestions.Should().BeEmpty();

        await Advisor.Undo(loadout);
        (await GetArchives(loadout)).Should().Equal("base.archive", "patch.archive");
    }

    [Fact]
    public async Task ConflictWithoutAnyRule_IsUpToThePlayer()
    {
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod B", "b.archive", Mesh);

        var suggestion = (await Advisor.GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Mod B");
        suggestion.Reason.Should().Be(ModOrderReason.PlayerChoice);

        await AcceptChoice(loadout, "Mod B");
        (await GetArchives(loadout)).Should().Equal("a-b.archive", "a.archive");

        await AcceptChoice(loadout, "Mod A");
        (await GetArchives(loadout)).Should().Equal(["a.archive", "b.archive"], "the file gets its name back when the player changes their mind");
    }

    [Fact]
    public async Task OriginalName_IsNotRestoredIfAnotherConflictNeedsTheNewOne()
    {
        // Mod C wins over Mod A thanks to its new name
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod B", "b.archive", Texture);
        await AddArchive(loadout, "Mod C", "c.archive", Mesh);
        await AddMod(loadout, "Mod D", ("archive/pc/mod/d.archive", CreateArchive("Mod D", Mesh)));
        await AcceptChoice(loadout, "Mod C");
        (await GetArchives(loadout)).Should().Equal("a-c.archive", "a.archive", "b.archive", "d.archive");

        await AcceptChoice(loadout, "Mod D");

        (await GetArchives(loadout)).Should().Equal("a-c-d.archive", "a-c.archive", "a.archive", "b.archive");
    }

    [Fact]
    public async Task OnlyTheChosenConflicts_Change()
    {
        // Without a precise place, "z" could win over "a" and "m" too
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod M", "m.archive", Texture);
        await AddArchive(loadout, "Mod N", "n.archive", @"base\n.mesh", Texture);
        await AddArchive(loadout, "Mod Z", "z.archive", Mesh, @"base\n.mesh");

        var advice = await Advisor.GetAdvice(loadout);
        var choice = advice.Suggestions.Single(suggestion => suggestion.WinnerName == "Mod Z" && suggestion.Changes[0].LoserName == "Mod N");
        var preview = advice.GetPreview([choice]);

        preview.OtherChanges.Should().BeEmpty();
        preview.Renames.Should().ContainSingle().Which.NewPath.FileName.ToString().Should().Be("n-z.archive");
    }

    [Fact]
    public async Task OtherConflictsThatChange_AreReported()
    {
        // Mod C can't win over Mod A without winning over Mod B, which comes after
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod B", "b.archive", Texture);
        await AddArchive(loadout, "Mod C", "c.archive", Mesh, Texture);

        var advice = await Advisor.GetAdvice(loadout);
        var preview = advice.GetPreview([advice.Suggestions.Single(suggestion => suggestion.Changes[0].LoserName == "Mod A")]);

        preview.OtherChanges.Should().Equal(("Mod C", "Mod B"));
    }

    [Fact]
    public async Task ChoicesThatDependOnEachOther_AreAllFollowed()
    {
        // The three archives have to be in the opposite order
        var loadout = await CreateLoadout();
        foreach (var name in (string[])["a", "b", "c"]) await AddArchive(loadout, $"Mod {name}", $"{name}.archive", Mesh, name == "a" ? Texture : @"base\n.mesh");

        var advice = await Advisor.GetAdvice(loadout);
        await Advisor.Apply(loadout, advice.GetPreview(advice.Suggestions));

        var archives = await GetArchives(loadout);
        archives.Should().HaveCount(3);
        archives[2].Should().Be("a.archive");
        archives[..2].Should().OnlyContain(name => name.StartsWith("a-"));
    }

    [Fact]
    public async Task SeveralArchivesOfAMod_AreRenamedOnlyIfTheyLose()
    {
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Base", "m.archive", Mesh, Texture);
        await AddMod(loadout, "Patch",
            ("archive/pc/mod/z1.archive", CreateArchive("Patch", Mesh)),
            ("archive/pc/mod/z2.archive", CreateArchive("Patch", Texture)),
            ("archive/pc/mod/z2.archive.xl", [1]),
            ("archive/pc/mod/z3.archive", CreateArchive("Patch", @"base\other.mesh"))
        );

        await AcceptChoice(loadout, "Patch");

        (await GetArchives(loadout)).Should().Equal("m-z1.archive", "m-z2.archive", "m.archive", "z3.archive");
    }

    [Theory]
    [InlineData("r6/scripts/a.lua", "if ModArchiveExists(\"b.archive\") then", "The app can't rename b.archive to change it: a script looks for this name.")]
    [InlineData("r6/scripts/a.reds", "let name = 'B.ARCHIVE';", "The app can't rename b.archive to change it: a script looks for this name.")]
    [InlineData("archive/pc/mod/modlist.txt", "a.archive", "The modlist.txt file in archive/pc/mod sets the order of the archives. Delete it to let the app change the order, or edit it.")]
    [InlineData("r6/scripts/a.lua", "if ModArchiveExists(\"other-b.archive\") then", null)]
    [InlineData("docs/readme.txt", "b.archive", null)]
    public async Task ArchiveWhoseNameMatters_IsNotRenamed(string path, string content, string? expectedFix)
    {
        var loadout = await CreateLoadout();
        var modA = await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        var modB = await AddArchive(loadout, "Mod B", "b.archive", Mesh);
        await AddMod(loadout, "Script", (path, Encoding.UTF8.GetBytes(content)));

        var advice = await GetAdvice(loadout, winner: modB, loser: modA);

        advice.Suggestions.Should().HaveCount(expectedFix is null ? 1 : 0);
        advice.Notes.Select(note => note.ManualFix).Should().Equal(expectedFix is null ? [] : [expectedFix]);
    }

    [Fact]
    public async Task RedMod_IsNotRenamed()
    {
        var loadout = await CreateLoadout();
        var archive = await AddArchive(loadout, "Archive", "a.archive", Mesh);
        var redMod = await AddMod(loadout, "REDmod",
            ("mods/B/info.json", "{}"u8.ToArray()),
            ("mods/B/archives/b.archive", CreateArchive("REDmod", Mesh))
        );

        var advice = await GetAdvice(loadout, winner: redMod, loser: archive);

        advice.Suggestions.Should().BeEmpty();
        advice.Notes.Should().ContainSingle().Which.ManualFix.Should().StartWith("REDmod is a REDmod");
    }

    [Fact]
    public async Task ArchivesOfRedModsWithTheSameName_DoNotMatter()
    {
        var loadout = await CreateLoadout();
        foreach (var name in (string[])["One", "Two"])
        {
            await AddMod(loadout, name, ($"mods/{name}/info.json", "{}"u8.ToArray()), ($"mods/{name}/archives/a.archive", CreateArchive(name, Texture)));
        }

        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod B", "b.archive", Mesh);

        await AcceptChoice(loadout, "Mod B");

        (await GetArchives(loadout)).Should().Equal("a-b.archive", "a.archive");
    }

    [Fact]
    public async Task FileThatAnotherModAlsoHas_IsNotRenamed()
    {
        // Without the file of the second version, the game would load the one of the first version
        var loadout = await CreateLoadout();
        var modA = await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        var oldVersion = await AddArchive(loadout, "Mod B 1.0", "b.archive", Mesh);
        var newVersion = await AddArchive(loadout, "Mod B 2.0", "b.archive", Mesh);

        (await GetAdvice(loadout, winner: newVersion, loser: modA)).Notes.Should().ContainSingle()
            .Which.ManualFix.Should().Be("Another mod also has b.archive. Disable one of them to let the app change the order.");

        await DisableItem(oldVersion);
        (await GetAdvice(loadout, winner: newVersion, loser: modA)).Suggestions.Should().ContainSingle();
    }

    [Fact]
    public async Task NameOfADisabledMod_IsNotTaken()
    {
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        await AddArchive(loadout, "Mod B", "b.archive", Mesh);
        await DisableItem(await AddArchive(loadout, "Mod C", "a-b.archive", Texture));

        await AcceptChoice(loadout, "Mod B");

        (await GetArchives(loadout)).Should().Equal("a--b.archive", "a.archive");
    }

    [Fact]
    public async Task LongNames_StayShort()
    {
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Base", $"{new string('b', 120)}.archive", Mesh);
        await AddArchive(loadout, "Patch", "patch.archive", Mesh);

        await AcceptChoice(loadout, "Patch");

        (await GetArchives(loadout))[0].Should().Be($"{new string('b', 40)}-patch.archive");
    }

    [Fact]
    public async Task RemovedMod_DoesNotPreventTheUndo()
    {
        var loadout = await CreateLoadout();
        await AddArchive(loadout, "Mod A", "a.archive", Mesh);
        var modB = await AddArchive(loadout, "Mod B", "b.archive", Mesh);
        await AcceptChoice(loadout, "Mod B");

        await LoadoutManager.RemoveItems([modB]);
        await Advisor.Undo(loadout);

        (await GetArchives(loadout)).Should().Equal("a.archive");
    }

    private Task<LoadoutItemGroupId> AddArchive(Loadout.ReadOnly loadout, string mod, string fileName, params string[] resources)
        => AddMod(loadout, mod, ($"archive/pc/mod/{fileName}", CreateArchive(mod, resources)));

    private static byte[] CreateArchive(string content, params string[] resources)
        => ArchiveConflictsEmitterTests.CreateArchive(resources.Select(resource => (resource, content)).ToArray());

    private async Task AcceptChoice(Loadout.ReadOnly loadout, string winner)
    {
        var advice = await Advisor.GetAdvice(loadout);
        await Advisor.Apply(loadout, advice.GetPreview(advice.Suggestions.Where(suggestion => suggestion.WinnerName == winner)));
    }

    /// <summary>
    /// The archives in the folder of the game, in its load order.
    /// </summary>
    private async Task<string[]> GetArchives(Loadout.ReadOnly loadout)
    {
        loadout = await Synchronizer.Synchronize(Loadout.Load(Connection.Db, loadout.Id));
        return loadout.InstallationInstance.Locations.ToAbsolutePath(new GamePath(LocationId.Game, "archive/pc/mod"))
            .EnumerateFiles("*.archive")
            .Select(file => file.FileName)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
