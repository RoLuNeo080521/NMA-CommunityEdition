using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Games.TestFramework;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.MnemonicDB.Abstractions.ElementComparers;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.Generic.Tests;

public class FileConflictsEmitterTests(ITestOutputHelper helper) : ACyberpunkIsolatedGameTest<FileConflictsEmitterTests>(helper)
{
    protected override IServiceCollection AddServices(IServiceCollection services) => base.AddServices(services).AddDiagnosticWriter();

    private async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout)
    {
        return await new FileConflictsEmitter().Diagnose(Loadout.Load(Connection.Db, loadout.Id), CancellationToken.None).ToArrayAsync();
    }

    private async Task<string> GetConflicts(Loadout.ReadOnly loadout)
    {
        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle("the conflicts of a loadout are a single entry").Which;
        return diagnostic.Should().BeOfType<Diagnostic<Diagnostics.FileConflictsMessageData>>().Which.MessageData.Conflicts;
    }

    [Fact]
    public async Task ModsWithoutCommonFiles_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("a.txt", "A"));
        await AddMod(loadout, "Mod B", ("b.txt", "B"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task SameVersionOfAFile_IsNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("shared.txt", "same"));
        await AddMod(loadout, "Mod B", ("shared.txt", "same"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task DifferentVersionsOfAFile_AreAConflictTheLastModWins()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("shared.txt", "A"), ("a.txt", "A"));
        await AddMod(loadout, "Mod B", ("shared.txt", "B"), ("b.txt", "B"));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion, "most conflicts are intended");
        diagnostic.FormatSummary(ServiceProvider.GetRequiredService<IDiagnosticWriter>()).Should().Be("2 enabled mods change the same files");
        diagnostic.Should().BeOfType<Diagnostic<Diagnostics.FileConflictsMessageData>>()
            .Which.MessageData.Conflicts.Should().Be("- **Mod B** replaces 1 file of **Mod A**");
    }

    [Fact]
    public async Task WinnerFollowsTheFileConflictsPage()
    {
        var loadout = await CreateLoadout();
        var modA = await AddMod(loadout, "Mod A", ("shared.txt", "A"));
        await AddMod(loadout, "Mod B", ("shared.txt", "B"));

        // What the "move up" button of the page does
        var priority = LoadoutItemGroupPriority.FindByTarget(Connection.Db, modA).Single();
        await LoadoutManager.WinAllFileConflicts([priority.LoadoutItemGroupPriorityId]);

        (await GetConflicts(loadout)).Should().Be("- **Mod A** replaces 1 file of **Mod B**");
    }

    [Fact]
    public async Task DisabledMods_AreIgnored()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("shared.txt", "A"));
        var modB = await AddMod(loadout, "Mod B", ("shared.txt", "B"));

        using (var tx = Connection.BeginTransaction())
        {
            tx.Add(modB, LoadoutItem.Disabled, Null.Instance);
            await tx.Commit();
        }

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task ModsOfDifferentCollections_AreChecked()
    {
        var loadout = await CreateLoadout();
        var collection = await CreateCollection(loadout, "Some Collection");
        await AddMod(loadout, "Mod A", ("shared.txt", "A"));
        await AddMod(loadout, "Mod B", collection.AsLoadoutItemGroup().LoadoutItemGroupId, ("shared.txt", "B"));

        (await GetConflicts(loadout)).Should().Be("- **Mod B** replaces 1 file of **Mod A**");
    }

    [Fact]
    public async Task OtherLoadouts_AreIgnored()
    {
        var loadout = await CreateLoadout();
        var otherLoadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("shared.txt", "A"));
        await AddMod(otherLoadout, "Mod B", ("shared.txt", "B"));

        (await Diagnose(loadout)).Should().BeEmpty();
        (await Diagnose(otherLoadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task SeveralConflicts_AreListedByNumberOfFiles()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("1.txt", "A"), ("2.txt", "A"), ("3.txt", "A"));
        await AddMod(loadout, "Mod B", ("1.txt", "B"));
        // Same version of 1.txt as Mod A: it replaces nothing of Mod A there
        await AddMod(loadout, "Mod_C", ("1.txt", "A"), ("2.txt", "C"), ("3.txt", "C"));

        (await GetConflicts(loadout)).Split('\n').Should().Equal(
            @"- **Mod\_C** replaces 2 files of **Mod A**",
            @"- **Mod\_C** replaces 1 file of **Mod B**"
        );
    }

    [Fact]
    public async Task ManyConflicts_AreCutShort()
    {
        var loadout = await CreateLoadout();
        for (var i = 0; i <= FileConflictsEmitter.MaxListedConflicts + 1; i++)
        {
            await AddMod(loadout, $"Mod {i}", ("shared.txt", $"{i}"));
        }

        var lines = (await GetConflicts(loadout)).Split('\n');
        lines.Should().HaveCount(FileConflictsEmitter.MaxListedConflicts + 1);
        lines.Last().Should().Be("- and 1 more");
    }

    private Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, params (string Path, string Content)[] files)
    {
        var collection = Loadout.Load(Connection.Db, loadout.Id).MutableCollections().First();
        return AddMod(loadout, name, LoadoutItemGroupId.From(collection.CollectionId), files);
    }

    /// <summary>
    /// Adds a mod like the app does, so that it wins over the mods added before it.
    /// </summary>
    private async Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, LoadoutItemGroupId parent, params (string Path, string Content)[] files)
    {
        await LoadoutManager.InstallItemWrapper(loadout, tx =>
        {
            var group = AddEmptyGroup(tx, loadout, name, parent);
            foreach (var (path, content) in files)
            {
                AddFile(tx, loadout, group, new GamePath(LocationId.Game, path), content);
            }

            return Task.FromResult(group);
        });

        return LoadoutItem.FindByLoadout(Connection.Db, loadout)
            .OfTypeLoadoutItemGroup()
            .Single(group => group.AsLoadoutItem().Name == name)
            .LoadoutItemGroupId;
    }
}
