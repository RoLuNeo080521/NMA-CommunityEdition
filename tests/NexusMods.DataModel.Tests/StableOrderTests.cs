using FluentAssertions;
using NexusMods.Abstractions.Loadouts.Sorting;

namespace NexusMods.DataModel.Tests;

public class StableOrderTests
{
    [Theory]
    [InlineData("ABCDE", "", "ABCDE")]
    [InlineData("ABCDE", "AB BC AE", "ABCDE")] // already followed
    [InlineData("ABCDE", "DB", "ACDBE")] // B moves right after D
    [InlineData("ABCDE", "DB BA", "CDBAE")] // A follows B, which follows D
    [InlineData("ABCDE", "CA EA", "BCDEA")]
    [InlineData("ABCDE", "XA AX DB", "ACDBE")] // X isn't in the list
    [InlineData("ABCDE", "DB DB", "ACDBE")]
    [InlineData("ABCDE", "AB BA ED", "CEDAB")] // A and B wait for each other
    [InlineData("", "AB", "")]
    public void Sort_KeepsTheOrderWhereTheRulesAllowIt(string items, string rules, string expected)
    {
        var parsedRules = rules.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(rule => (Before: rule[0], After: rule[1]));
        string.Concat(StableOrder.Sort(items.ToArray(), parsedRules)).Should().Be(expected);
    }
}
