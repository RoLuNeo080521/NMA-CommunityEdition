using FluentAssertions;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.App.UI.Pages.Sorting;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.UI.Tests.Pages;

// The base class starts Avalonia, whose dispatcher the view model needs
public class RecommendedOrderViewModelTests(IServiceProvider provider) : AUiTest(provider)
{
    [Fact]
    public void Suggestions_AreGroupedByKindOfReason()
    {
        var viewModel = GetViewModel("ABCDE",
            [Conflict('B', 'A', 2), Conflict('C', 'A', 0), Conflict('D', 'B', 1), Conflict('E', 'C', 1)],
            [Rule('A', 'B', ModOrderReason.Requirement), Rule('A', 'C', ModOrderReason.Requirement), Rule('B', 'D', ModOrderReason.RequiredPlugin), Rule('C', 'E', ModOrderReason.Hidden)]
        );

        viewModel.Sections.Select(section => section.Title).Should().Equal("Mods made for other ones", "Mods that do nothing");

        var items = viewModel.Sections[0].Items;
        items.Select(item => item.Name).Should().Equal("Mod B", "Mod A");
        items[1].Changes.Should().Equal("Should win over Mod B (2 files). Because of A and B.", "Should win over Mod C. Because of A and C.");
    }

    [Fact]
    public void ModsThatDoNothing_AreNotAcceptedByDefault()
    {
        var viewModel = GetViewModel("ABCD", [Conflict('B', 'A', 1), Conflict('D', 'C', 1)], [Rule('A', 'B', ModOrderReason.Requirement), Rule('C', 'D', ModOrderReason.Hidden)]);

        viewModel.AcceptedSuggestions.Select(suggestion => suggestion.WinnerName).Should().Equal("Mod A");
        viewModel.ToggleAllText.Value.Should().Be("Tick all");

        viewModel.ToggleAllCommand.Execute(R3.Unit.Default);
        viewModel.AcceptedSuggestions.Should().HaveCount(2);

        viewModel.ToggleAllCommand.Execute(R3.Unit.Default);
        viewModel.AcceptedSuggestions.Should().BeEmpty();
    }

    [Fact]
    public void OtherChanges_AreAnnounced()
    {
        // Every kind of reason is known, or the suggestions would be missing from the dialog
        foreach (var reason in Enum.GetValues<ModOrderReason>())
        {
            GetViewModel("AB", [Conflict('B', 'A', 1)], [Rule('A', 'B', reason)]).Sections.Should().ContainSingle(because: $"{reason} has a section");
        }

        GetViewModel("AB", [Conflict('B', 'A', 1)], [Rule('A', 'B', ModOrderReason.Requirement)])
            .Consequences.Value.Should().Be("All the other conflicts keep their winner.");

        GetViewModel("AB", [Conflict('B', 'A', 1)], [Rule('A', 'B', ModOrderReason.Hidden)])
            .Consequences.Value.Should().Be("Nothing is ticked, so the order of your mods stays the same.");

        GetViewModel("ABD", [Conflict('D', 'A', 1), Conflict('B', 'A', 5), Conflict('D', 'B', 2)], [Rule('A', 'D', ModOrderReason.Requirement)])
            .Consequences.Value.Should().Be("No order can keep all the other conflicts as they are: Mod B will win over Mod D.");
    }

    [Fact]
    public void ConflictsThatOnlyThePlayerCanChange_AreNotes()
    {
        var viewModel = GetViewModel("AB", [Conflict('B', 'A', 1) with { ManualFix = "Rename a file." }], [Rule('A', 'B', ModOrderReason.Requirement)]);

        viewModel.Sections.Should().BeEmpty();
        viewModel.Notes.Should().Equal(new RecommendedOrderNote("Mod A", "Loses to Mod B (1 file). Because of A and B. Rename a file."));
    }

    [Fact]
    public void ConflictsWithoutARecommendation_AreUpToThePlayer()
    {
        var viewModel = GetViewModel("ABC", [Conflict('B', 'A', 2) with { FileOrder = new FakeFileOrder() }, Conflict('C', 'B', 1)], [Rule('B', 'C', ModOrderReason.Requirement)]);

        viewModel.Sections.Select(section => section.Title).Should().Equal("Mods made for other ones", "Conflicts without a recommendation");
        var item = viewModel.Sections[1].Items.Should().ContainSingle().Which;
        item.Name.Should().Be("Mod A");
        item.Changes.Should().Equal("Can win over Mod B (2 files).");

        viewModel.AcceptedSuggestions.Select(suggestion => suggestion.WinnerName).Should().Equal("Mod B");
        viewModel.HasRecommendations.Should().BeTrue();
        viewModel.ToggleAllText.Value.Should().Be("Untick all", "there's no reason to tick the other one");
        viewModel.Consequences.Value.Should().Be("All the other conflicts keep their winner.");
    }

    [Fact]
    public void Renames_AreAnnounced()
    {
        var viewModel = GetViewModel("AB", [Conflict('B', 'A', 2) with { FileOrder = new FakeFileOrder() }], [Rule('A', 'B', ModOrderReason.Requirement)]);

        viewModel.Consequences.Value.Split('\n').Should().Equal(
            "All the other conflicts keep their winner.",
            "Some of your choices contradict each other: Mod A won't win over Mod B.",
            "The app will rename files to change their order: a.archive becomes b-a.archive. If you update or reinstall a mod, its files get their original names back."
        );
    }

    private class FakeFileOrder : IModFileOrder
    {
        public ModFileOrderPreview GetPreview(IReadOnlyCollection<(LoadoutItemGroupId Winner, LoadoutItemGroupId Loser)> changes) => new(
            Renames: [new ModFileRename(Id('A'), default(LoadoutItemWithTargetPathId), new GamePath(LocationId.Game, "a.archive"), new GamePath(LocationId.Game, "b-a.archive"))],
            OtherChanges: [],
            Impossible: changes.ToArray()
        );
    }

    private static LoadoutItemGroupId Id(char mod) => LoadoutItemGroupId.From(EntityId.From(mod));

    private static ModOrderConflict Conflict(char winner, char loser, long count) => new(Id(winner), Id(loser), count, "file");

    private static ModOrderRule Rule(char winner, char loser, ModOrderReason reason) => new(Id(winner), Id(loser), reason, $"Because of {winner} and {loser}.");

    private static RecommendedOrderViewModel GetViewModel(string mods, ModOrderConflict[] conflicts, ModOrderRule[] rules)
    {
        return new RecommendedOrderViewModel(new ModOrderAdvice(
            mods.Select(mod => new ModOrderAdvice.Mod(Id(mod), LoadoutItemGroupPriorityId.From(EntityId.From(mod)), $"Mod {mod}")).ToArray(),
            [new ModOrderInfo(conflicts, rules, [])]
        ));
    }
}
