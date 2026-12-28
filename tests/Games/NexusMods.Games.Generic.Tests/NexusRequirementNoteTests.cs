using FluentAssertions;
using NexusMods.Games.Generic.Emitters;

namespace NexusMods.Games.Generic.Tests;

/// <summary>
/// The notes are real ones, from the requirements of popular mods on Nexus Mods.
/// </summary>
public class NexusRequirementNoteTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Latest version")]
    [InlineData("Required.")]
    [InlineData("Needed by ArchiveXL")]
    [InlineData("Hard Requirement - Won't work without this")]
    [InlineData("Required for proper elevator restrictions")]
    [InlineData("If you do not have this, Atelier will not work.")]
    [InlineData("Not required, but won't do anything without it.")]
    [InlineData("This is technically not required as a master, but download it anyways; my mod is useless without it.")]
    [InlineData("This mod does not work without CET")]
    [InlineData("This is not optional")]
    [InlineData("No longer optional")]
    [InlineData("Required, the latest version is recommended")]
    public void Required(string note) => NexusRequirementNote.GetImportance(note).Should().Be(NexusRequirementImportance.Required);

    [Theory]
    [InlineData("Recommended")]
    [InlineData("HIGHLY RECOMMENDED but not required")]
    [InlineData("Not a hard requirement anymore but still recommended.")]
    [InlineData("Not mandatory but recommanded")]
    [InlineData("Not Required, but highly reccomended!")]
    [InlineData("Not necessary but highly suggested")]
    [InlineData("Optional but recommended")]
    [InlineData("recommended if using gamepads")]
    public void Recommended(string note) => NexusRequirementNote.GetImportance(note).Should().Be(NexusRequirementImportance.Recommended);

    [Theory]
    [InlineData("Optional")]
    [InlineData("(Optional)")]
    [InlineData("Optional but needed for Mod Settings")]
    [InlineData("Soft requirement - to get access to UI features")]
    [InlineData("SOFT REQ - for body changing")]
    [InlineData("Not required. Allows the tile under the player to be swappable.")]
    [InlineData("Doesn&#39;t need this, but works with it")]
    [InlineData("Isn’t required")]
    [InlineData("Not strictly required, but you need it to progress armor stages")]
    [InlineData("Only required if you are using the patch for this armor mod.")]
    [InlineData("Required if using the optional DBVO pack for this mod under the optional files section")]
    [InlineData("Only needed for the GFH Office")]
    [InlineData("If you use Enhanced Vanilla Bodies")]
    public void Optional(string note) => NexusRequirementNote.GetImportance(note).Should().Be(NexusRequirementImportance.Optional);

    [Fact]
    public void ToMarkdown_ShowsTheNoteAsItIs()
    {
        NexusRequirementNote.ToMarkdown("For Tom &amp; Jerry,\n  the main file").Should().Be("Note from the mod author: \"For Tom & Jerry, the main file\"");
        NexusRequirementNote.ToMarkdown(" ").Should().Be("The mod author left no note about this requirement.");
    }

    [Fact]
    public void ToMarkdown_NeutralizesMarkup()
    {
        var markdown = NexusRequirementNote.ToMarkdown("**Bold** ![image](https://example.com/a.png) [link](https://example.com) `code`");

        markdown.Should().NotContain("](").And.NotContain("`");
        markdown.Should().Contain(@"\*\*Bold\*\*");
    }
}
