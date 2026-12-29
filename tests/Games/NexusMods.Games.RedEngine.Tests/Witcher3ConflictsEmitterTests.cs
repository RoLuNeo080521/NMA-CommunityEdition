using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Games.RedEngine.Witcher3;
using NexusMods.Games.RedEngine.Witcher3.Archives;
using NexusMods.Games.RedEngine.Witcher3.Emitters;
using NexusMods.Sdk.Loadouts;
using NexusMods.StandardGameLocators.TestHelpers;
using Xunit.Abstractions;

namespace NexusMods.Games.RedEngine.Tests;

public class Witcher3ConflictsEmitterTests(ITestOutputHelper helper)
    : AModConflictsTest<Witcher3ConflictsEmitterTests, Witcher3Game, ModFolderConflictsEmitter>(helper)
{
    private const string Script = "content/scripts/game/player/r4Player.ws";
    private const string Bundle = "content/blob0.bundle";
    private const string Mesh = @"characters\models\geralt.w2mesh";
    private const string Texture = @"characters\models\geralt.xbm";

    protected override IServiceCollection AddServices(IServiceCollection services)
        => base.AddServices(services).AddUniversalGameLocator<Witcher3Game>(new Version("4.04"));

    [Fact]
    public async Task SameScript_IsAWarning()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Script}", "A"), ("Mods/modA/content/scripts/game/a.ws", "A"));
        await AddMod(loadout, "Mod B", ($"Mods/modB/{Script}", "B"), ("Mods/modB/content/scripts/game/b.ws", "B"));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning, "the game may not start");
        var writer = ServiceProvider.GetRequiredService<IDiagnosticWriter>();
        diagnostic.FormatSummary(writer).Should().Be("2 enabled mods change the same scripts of the game");
        diagnostic.FormatDetails(writer).Should().Contain("- **Mod A** replaces 1 script of **Mod B**");
    }

    [Fact]
    public async Task ModFolderThatTheWrongModWins_IsANoteOfTheRecommendedOrder()
    {
        var loadout = await CreateLoadout();
        var baseMod = await AddMod(loadout, "Base", ($"Mods/modA/{Script}", "base"));
        var patch = await AddMod(loadout, "Patch", ($"Mods/modB/{Script}", "patch"));

        var advice = await GetAdvice(loadout, winner: patch, loser: baseMod);

        advice.Suggestions.Should().BeEmpty("the priority of the mods makes no difference");
        var note = advice.Notes.Should().ContainSingle().Which;
        (note.WinnerName, note.LoserName, note.Conflicts).Should().Be(("Patch", "Base", "1 script"));
        note.ManualFix.Should().Contain("rename the one of Patch in Mods");
    }

    [Fact]
    public async Task IdenticalScripts_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Script}", "same"));
        await AddMod(loadout, "Mod B", ($"Mods/modB/{Script}", "same"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task Scripts_FollowTheOrderOfTheGame()
    {
        // Digits come first, then underscores, then letters whatever their case
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Letter", ($"Mods/modA/{Script}", "letter"));
        await AddMod(loadout, "Underscore", ($"Mods/MOD_Z/{Script}", "underscore"));
        await AddMod(loadout, "Digit", ($"Mods/mod9/{Script.ToUpperInvariant()}", "digit"));

        (await GetScriptConflicts(loadout)).Should().BeEquivalentTo(
            "- **Digit** replaces 1 script of **Letter**",
            "- **Digit** replaces 1 script of **Underscore**"
        );

        await AddMod(loadout, "Lower case", ("Mods/modb/content/scripts/b.ws", "lower"));
        await AddMod(loadout, "Upper case", ("Mods/modC/content/scripts/b.ws", "upper"));
        await AddMod(loadout, "Also underscore", ("Mods/mod_b/content/scripts/b.ws", "underscore"));

        (await GetScriptConflicts(loadout)).Should().Contain([
            "- **Also underscore** replaces 1 script of **Lower case**",
            "- **Also underscore** replaces 1 script of **Upper case**",
        ]);
    }

    [Fact]
    public async Task FilesTheGameDoesNotLoadAsScripts_AreIgnored()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Script}", "A"));
        await AddMod(loadout, "Wrong folder name", ($"Mods/Foo/{Script}", "B"));
        await AddMod(loadout, "Outside of scripts", ("Mods/modC/content/game/player/r4Player.ws", "C"));
        await AddMod(loadout, "Outside of Mods", ($"{Script}", "D"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task ScriptsOfTheSameModOrOfADisabledOne_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Script}", "A"), ($"Mods/modAOptional/{Script}", "A2"));
        await DisableItem(await AddMod(loadout, "Mod B", ($"Mods/modB/{Script}", "B")));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task MergedFiles_ResolveTheConflicts()
    {
        const string otherScript = "content/scripts/game/other.ws";

        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A",
            ($"Mods/modA/{Script}", "A"u8.ToArray()),
            ($"Mods/modA/{otherScript}", "A"u8.ToArray()),
            ($"Mods/modA/{Bundle}", CreateBundle(false, (Mesh, "A")))
        );
        await AddMod(loadout, "Mod B",
            ($"Mods/modB/{Script}", "B"u8.ToArray()),
            ($"Mods/modB/{otherScript}", "B"u8.ToArray()),
            ($"Mods/modB/{Bundle}", CreateBundle(false, (Mesh, "B")))
        );
        await AddExternalChanges(loadout,
            ($"Mods/mod0000_MergedFiles/{Script}", "A and B"u8.ToArray()),
            ($"Mods/mod0000_MergedFiles/{Bundle}", CreateBundle(false, (Mesh, "A and B")))
        );

        (await Diagnose(loadout)).Should().ContainSingle("only one script isn't merged");
        (await GetScriptConflicts(loadout)).Should().Equal("- **Mod A** replaces 1 script of **Mod B**");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SameFilesInBundles_AreASuggestion(bool isFirstRemastered, bool isSecondRemastered)
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Bundle}", CreateBundle(isFirstRemastered, (Mesh, "A"), (Texture, "same"), ("only.a", "A"))));
        await AddMod(loadout, "Mod B", ($"Mods/modB/{Bundle}", CreateBundle(isSecondRemastered, ("only.b", "B"), (Texture, "same"), (Mesh.ToUpperInvariant(), "B"))));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion, "most conflicts are intended");
        var writer = ServiceProvider.GetRequiredService<IDiagnosticWriter>();
        diagnostic.FormatSummary(writer).Should().Be("2 enabled mods change the same meshes, textures or other files of the game");
        diagnostic.FormatDetails(writer).Should().Contain("- **Mod A** replaces 1 file of **Mod B**");
    }

    [Fact]
    public async Task DamagedBundle_DoesNotHideTheOtherConflicts()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Damaged", ($"Mods/mod0/{Bundle}", CreateBundle(false, (Mesh, "0"))[..^1]));
        await AddMod(loadout, "Mod A", ($"Mods/modA/{Bundle}", CreateBundle(false, (Mesh, "A"))));
        await AddMod(loadout, "Mod B", ($"Mods/modB/{Bundle}", CreateBundle(false, (Mesh, "B"))));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Should().BeOfType<Diagnostic<Diagnostics.BundleConflictsMessageData>>()
            .Which.MessageData.Conflicts.Should().Be("- **Mod A** replaces 1 file of **Mod B**");
    }

    public static TheoryData<string, byte[]> DamagedBundles()
    {
        var bundle = CreateBundle(false, (Mesh, "A"));
        return new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "another format", new byte[1000] },
            { "without the end of its list", bundle[..200] },
            { "without its contents", bundle[..^1] },
            { "file without a name", CreateBundle(false, ("", "A")) },
        };
    }

    [Theory]
    [MemberData(nameof(DamagedBundles))]
    public async Task DamagedBundle_ThrowsInvalidData(string reason, byte[] content)
    {
        var act = () => BundleReader.ReadAsync(new MemoryStream(content), CancellationToken.None);
        await act.Should().ThrowAsync<InvalidDataException>(because: reason);
    }

    [Fact]
    public async Task EmptyBundle_HasNoFile()
    {
        var bundle = await BundleReader.ReadAsync(new MemoryStream(CreateBundle(false)), CancellationToken.None);
        bundle.Resources.Should().BeEmpty();
    }

    private async Task<string[]> GetScriptConflicts(Loadout.ReadOnly loadout)
    {
        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;
        return diagnostic.Should().BeOfType<Diagnostic<Diagnostics.ScriptConflictsMessageData>>().Which.MessageData.Conflicts.Split('\n');
    }

    /// <summary>
    /// Creates a bundle: a header of 32 bytes, the list of the files, then their contents.
    /// </summary>
    private static byte[] CreateBundle(bool isRemastered, params (string Path, string Content)[] files)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        var tableSize = files.Length * (isRemastered ? 304 : 320);
        var contents = files.Select(file => Encoding.UTF8.GetBytes(file.Content)).ToArray();
        var offset = 32 + tableSize;

        writer.Write("POTATO70"u8);
        writer.Write((uint)(offset + contents.Sum(content => content.Length)));
        writer.Write(0u);
        writer.Write((uint)tableSize);
        writer.Write(new byte[12]);

        for (var i = 0; i < files.Length; i++)
        {
            var name = new byte[256];
            Encoding.Latin1.GetBytes(files[i].Path, name);
            writer.Write(name);
            writer.Write(new byte[16]); // hash

            if (isRemastered)
            {
                writer.Write((ulong)offset);
                writer.Write((uint)contents[i].Length);
                writer.Write((uint)contents[i].Length); // compressed size
                writer.Write(0u); // CRC
                writer.Write(0u); // compression
                writer.Write(new byte[8]);
            }
            else
            {
                writer.Write(0u);
                writer.Write((uint)contents[i].Length);
                writer.Write((uint)contents[i].Length); // compressed size
                writer.Write((uint)offset);
                writer.Write(0UL); // timestamp
                writer.Write(new byte[16]);
                writer.Write(0u); // CRC
                writer.Write(0u); // compression
            }

            offset += contents[i].Length;
        }

        foreach (var content in contents) writer.Write(content);
        return stream.ToArray();
    }
}
