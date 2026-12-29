using System.Diagnostics;
using FluentAssertions;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.DataModel.Tests;

/// <summary>
/// The mods are letters in these tests. The ones that win come last.
/// </summary>
public class ModOrderAdviceTests
{
    [Fact]
    public void ModThatShouldWin_IsSuggestedWithItsReason()
    {
        var advice = GetAdvice("ABC", [Conflict('C', 'A', 3), Conflict('C', 'A', 1, "record")], [Rule('A', 'C')]);

        var suggestion = advice.Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Mod A");
        suggestion.Reason.Should().Be(ModOrderReason.Requirement);
        suggestion.Changes.Should().ContainSingle().Which.Should().Be(new ModOrderChange(Id('C'), "Mod C", "Mod A should win over Mod C", "3 files, 1 record"));
        advice.Notes.Should().BeEmpty();

        GetOrder(advice).Should().Be("BCA");
        GetOrder(advice, accept: false).Should().Be("ABC", "nothing changes without the player");
    }

    [Theory]
    [InlineData('C', 'A')] // already followed
    [InlineData('A', 'B')] // not in conflict
    [InlineData('A', 'X')] // not in the loadout
    public void RuleWithNothingToChange_IsNotSuggested(char winner, char loser)
    {
        GetAdvice("ABC", [Conflict('C', 'A')], [Rule(winner, loser)]).Suggestions.Should().BeEmpty();
    }

    [Fact]
    public void ModThatShouldWinOverSeveralOnes_IsSuggestedOnce()
    {
        var advice = GetAdvice("ABCD", [Conflict('B', 'A'), Conflict('D', 'A')], [Rule('A', 'B'), Rule('A', 'D')]);

        advice.Suggestions.Should().ContainSingle().Which.Changes.Select(change => change.LoserName).Should().Equal("Mod B", "Mod D");
        GetOrder(advice).Should().Be("BCDA");
    }

    [Fact]
    public void MostReliableReason_Wins()
    {
        var rules = new[] { Rule('A', 'B', ModOrderReason.Hidden), Rule('B', 'A', ModOrderReason.Requirement) };

        GetAdvice("AB", [Conflict('B', 'A')], rules).Suggestions.Should().BeEmpty();
        GetAdvice("BA", [Conflict('A', 'B')], rules).Suggestions.Should().ContainSingle().Which.Reason.Should().Be(ModOrderReason.Requirement);
    }

    [Fact]
    public void ModsThatRequireEachOther_KeepTheirOrder()
    {
        GetAdvice("AB", [Conflict('B', 'A')], [Rule('A', 'B'), Rule('B', 'A')]).Suggestions.Should().BeEmpty();
    }

    [Fact]
    public void RuleThatContradictsMoreReliableOnes_IsLeftOut()
    {
        // A must win over B, which must win over C: C can't win over A
        var advice = GetAdvice("CBA", [Conflict('A', 'B'), Conflict('B', 'C'), Conflict('A', 'C')],
            [Rule('C', 'A', ModOrderReason.MoreSpecific), Rule('B', 'C'), Rule('A', 'B')]);

        advice.Suggestions.Should().BeEmpty();
    }

    [Fact]
    public void OtherConflicts_KeepTheirWinner()
    {
        // Moving A right after D would make it win over B and C too, unless they move with it
        var advice = GetAdvice("ABCD", [Conflict('D', 'A'), Conflict('B', 'A'), Conflict('C', 'B')], [Rule('A', 'D')]);

        GetOrder(advice).Should().Be("DABC");
        advice.GetPreview(advice.Suggestions).OtherChanges.Should().BeEmpty();
    }

    [Fact]
    public void ConflictsThatCannotKeepTheirWinner_AreReported()
    {
        // B wins over A, and D over B: A can't win over D without winning over B, or without D losing to B
        var advice = GetAdvice("ABD", [Conflict('D', 'A'), Conflict('B', 'A', 5), Conflict('D', 'B', 2)], [Rule('A', 'D')]);

        GetOrder(advice).Should().Be("DAB");
        advice.GetPreview(advice.Suggestions).OtherChanges.Should().ContainSingle("only the smallest conflict changes")
            .Which.Should().Be((NewWinnerName: "Mod B", NewLoserName: "Mod D"));
    }

    [Fact]
    public void AcceptingOnlySomeSuggestions_ChangesNothingElse()
    {
        var advice = GetAdvice("ABCD", [Conflict('B', 'A'), Conflict('D', 'C')], [Rule('A', 'B'), Rule('C', 'D')]);
        advice.Suggestions.Should().HaveCount(2);

        GetOrder(advice, [advice.Suggestions[0]]).Should().Be("BACD");
        GetOrder(advice, [advice.Suggestions[1]]).Should().Be("ABDC");
        GetOrder(advice).Should().Be("BADC");
    }

    [Fact]
    public void ModsOfTheSameCollection_KeepTheOrderOfItsCurator()
    {
        var rules = new[] { Rule('A', 'B') };
        GetAdvice("AB", [Conflict('B', 'A')], rules, collectionOf: _ => 'X').Suggestions.Should().BeEmpty();
        GetAdvice("AB", [Conflict('B', 'A')], rules, collectionOf: mod => mod == 'A' ? 'X' : 'Y').Suggestions.Should().ContainSingle();
        GetAdvice("AB", [Conflict('B', 'A')], [Rule('A', 'B', ModOrderReason.Collection)], collectionOf: _ => 'X').Suggestions.Should().ContainSingle();
    }

    [Fact]
    public void ConflictThatDoesNotDependOnTheOrder_IsANote()
    {
        var advice = GetAdvice("BA", [Conflict('B', 'A', 2, "resource", manualFix: "Rename a file.")], [Rule('A', 'B')]);

        advice.Suggestions.Should().BeEmpty();
        advice.Notes.Should().ContainSingle().Which.Should().Be(new ModOrderNote("Mod A", "Mod B", "Mod A should win over Mod B", "2 resources", "Rename a file."));
    }

    [Fact]
    public void LargeLoadouts_AreFast()
    {
        // Each mod is in conflict with 20 others, and one in ten should win over the one 15 places above it
        const int numMods = 2000;
        var mods = Enumerable.Range(0, numMods).Select(i => new ModOrderAdvice.Mod(Id(i), PriorityId(i), $"Mod {i}")).ToArray();
        var conflicts = Enumerable.Range(0, numMods).SelectMany(i => Enumerable.Range(1, 20).Where(j => i + j < numMods).Select(j => new ModOrderConflict(Id(i + j), Id(i), 1, "file")));
        var rules = Enumerable.Range(0, numMods / 10 - 2).Select(i => new ModOrderRule(Id(i * 10), Id(i * 10 + 15), ModOrderReason.Requirement, ""));

        var stopwatch = Stopwatch.StartNew();
        var advice = new ModOrderAdvice(mods, [new ModOrderInfo(conflicts.ToArray(), rules.ToArray(), [])]);
        var preview = advice.GetPreview(advice.Suggestions);

        preview.Order.Should().HaveCount(numMods).And.OnlyHaveUniqueItems();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "the dialog computes it each time the player accepts or refuses a suggestion");
    }

    private static LoadoutItemGroupId Id(int mod) => LoadoutItemGroupId.From(EntityId.From((ulong)mod + 1));

    private static LoadoutItemGroupPriorityId PriorityId(int mod) => LoadoutItemGroupPriorityId.From(EntityId.From((ulong)mod + 1_000_000));

    private static ModOrderConflict Conflict(char winner, char loser, long count = 1, string unit = "file", string? manualFix = null)
        => new(Id(winner), Id(loser), count, unit, manualFix);

    private static ModOrderRule Rule(char winner, char loser, ModOrderReason reason = ModOrderReason.Requirement)
        => new(Id(winner), Id(loser), reason, $"Mod {winner} should win over Mod {loser}");

    private static ModOrderAdvice GetAdvice(string mods, ModOrderConflict[] conflicts, ModOrderRule[] rules, Func<char, char>? collectionOf = null)
    {
        return new ModOrderAdvice(
            mods.Select(mod => new ModOrderAdvice.Mod(Id(mod), PriorityId(mod), $"Mod {mod}", collectionOf is null ? null : Id(collectionOf(mod)))).ToArray(),
            [new ModOrderInfo(conflicts, [], []), new ModOrderInfo([], rules, [])]
        );
    }

    private static string GetOrder(ModOrderAdvice advice, bool accept = true) => GetOrder(advice, accept ? advice.Suggestions : []);

    private static string GetOrder(ModOrderAdvice advice, IEnumerable<ModOrderSuggestion> suggestions)
        => string.Concat(advice.GetPreview(suggestions).Order.Select(id => (char)(id.Value.Value - 1_000_000)));
}
