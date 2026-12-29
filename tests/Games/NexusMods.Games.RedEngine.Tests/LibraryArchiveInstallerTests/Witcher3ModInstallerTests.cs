using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

using NexusMods.Abstractions.GuidedInstallers;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Games.RedEngine.ModInstallers;
using NexusMods.Games.RedEngine.Witcher3;
using NexusMods.Games.TestFramework;
using NexusMods.Sdk.Jobs;
using NexusMods.StandardGameLocators.TestHelpers;
using Xunit.Abstractions;
using Xunit.DependencyInjection;

namespace NexusMods.Games.RedEngine.Tests.LibraryArchiveInstallerTests;

public class Witcher3ModInstallerTests(ITestOutputHelper outputHelper) : ALibraryArchiveInstallerTests<Witcher3ModInstallerTests, Witcher3Game>(outputHelper)
{
    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddRedEngineGames()
            .AddUniversalGameLocator<Witcher3Game>(new Version("4.04"))
            .AddSingleton<IGuidedInstaller, ChoosingGuidedInstaller>();
    }

    private ChoosingGuidedInstaller GuidedInstaller => (ChoosingGuidedInstaller)ServiceProvider.GetRequiredService<IGuidedInstaller>();

    [Fact]
    public async Task VariantFolders_InstallOnlyTheChosenOnes()
    {
        GuidedInstaller.Choose = options => options.Where(option => option.Name == "mod_Hair4x");
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(["mod_Hair2x/content/blob0.bundle", "mod_Hair4x/content/blob0.bundle", "mod_Hair8x/content/blob0.bundle", "bin/x64/plugins/foo.asi"]);
        var group = await Install(typeof(Witcher3ModInstaller), loadout, archive);

        GuidedInstaller.AskedOptions.Should().OnlyContain(option => option.Type == OptionType.Available)
            .And.Subject.Select(option => option.Name).Should().BeEquivalentTo("mod_Hair2x", "mod_Hair4x", "mod_Hair8x");
        ChildrenFilesAndHashes(group).Select(row => row.GamePath.Path.ToString())
            .Should().BeEquivalentTo("Mods/mod_Hair4x/content/blob0.bundle", "bin/x64/plugins/foo.asi");
    }

    [Fact]
    public async Task OneModFolder_DoesNotAsk()
    {
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(["Mods/modFoo/content/blob0.bundle", "DLC/dlcFoo/content/blob0.bundle", "bin/x64/plugins/foo.asi"]);
        await Install(typeof(Witcher3ModInstaller), loadout, archive);

        GuidedInstaller.AskedOptions.Should().BeNull();
    }

    [Fact]
    public async Task CancelledChoice_CancelsTheInstallation()
    {
        GuidedInstaller.Choose = null;
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(["mod_Hair2x/content/blob0.bundle", "mod_Hair4x/content/blob0.bundle"]);
        var installer = Game.LibraryItemInstallers.OfType<Witcher3ModInstaller>().Single();

        using var tx = Connection.BeginTransaction();
        var group = new LoadoutItemGroup.New(tx, out var groupId)
        {
            IsGroup = true,
            LoadoutItem = new LoadoutItem.New(tx, groupId) { Name = "test", LoadoutId = loadout },
        };
        var install = async () => await installer.ExecuteAsync(archive, group, tx, loadout, CancellationToken.None);

        await install.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("Mods/modFoo/content/blob0.bundle", "modFoo")]
    [InlineData("DLC/dlcFoo/content/blob0.bundle", null)]
    [InlineData("bin/x64/plugins/foo.asi", null)]
    public void ModFolders(string target, string? expected)
    {
        Witcher3ModInstaller.GetModFolder(target).Should().Be(expected);
    }

    // Answers the installer's question with Choose, or cancels when it is null
    private sealed class ChoosingGuidedInstaller : IGuidedInstaller
    {
        public Func<Option[], IEnumerable<Option>>? Choose { get; set; } = options => options;
        public Option[]? AskedOptions { get; private set; }

        public void SetupInstaller(string name) { }
        public void CleanupInstaller() { }
        public void Dispose() { }

        public Task<UserChoice> RequestUserChoice(GuidedInstallationStep installationStep, Percent progress, CancellationToken cancellationToken)
        {
            var group = installationStep.Groups.Single();
            AskedOptions = group.Options;
            if (Choose is null) return Task.FromResult(new UserChoice(new UserChoice.CancelInstallation()));

            var selected = Choose(group.Options).Select(option => new SelectedOption(group.Id, option.Id)).ToArray();
            return Task.FromResult(new UserChoice(new UserChoice.GoToNextStep(selected)));
        }
    }

    public static IEnumerable<object[]> TestCaseData() =>
    [
        ["Mods Folder", new[] { "Mods/modFoo/content/blob0.bundle", "Mods/modFoo/content/scripts/game/player.ws" }],
        ["Lowercase Mods Folder In A Sub Folder", new[] { "My Mod/mods/modFoo/content/blob0.bundle" }],
        ["DLC Folder", new[] { "DLC/dlcFoo/content/blob0.bundle", "readme.txt" }],
        ["Mod Folder At Root", new[] { "modFoo/content/blob0.bundle", "modFoo/content/metadata.store" }],
        ["DLC Folder At Root", new[] { "dlcFoo/content/blob0.bundle" }],
        ["Mod Folder Without Mod Prefix", new[] { "Foo/content/blob0.bundle" }],
        ["Menu Mod", new[] { "Mods/modFoo/content/blob0.bundle", "bin/config/r4game/user_config_matrix/pc/foo.xml" }],
        ["Plugin", new[] { "bin/x64/plugins/foo.asi", "bin/x64_dx12/plugins/foo.asi" }],
    ];

    [Theory]
    [MethodData(nameof(TestCaseData))]
    public async Task FilesAreMappedToCorrectFolders(string testCaseName, string[] archivePaths)
    {
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(archivePaths);
        var group = await Install(typeof(Witcher3ModInstaller), loadout, archive);

        // Sorted: files with the same name (foo.asi) otherwise come in an order that differs between machines
        await Verify(ChildrenFilesAndHashes(group).OrderBy(row => row.FromPath.ToString(), StringComparer.Ordinal).Select(row => new
        {
            FromPath = row.FromPath.ToString(),
            ToGamePath = row.GamePath.ToString(),
        })).UseParameters(testCaseName);
    }

    // A content folder alone is named after the archive, whose name is random in these tests
    [Fact]
    public async Task ContentFolderAtRootIsNamedAfterTheArchive()
    {
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(["content/blob0.bundle", "readme.txt"]);
        var group = await Install(typeof(Witcher3ModInstaller), loadout, archive);

        var gamePaths = ChildrenFilesAndHashes(group).Select(row => row.GamePath.Path.ToString()).ToArray();
        gamePaths.Should().ContainSingle().Which.Should().MatchRegex("^Mods/mod[A-Za-z0-9]+/content/blob0.bundle$");
    }

    [Theory]
    [InlineData("content/blob0.bundle", "Mods/modFoo/content/blob0.bundle")]
    [InlineData("modBar/content/blob0.bundle", "Mods/modBar/content/blob0.bundle")]
    [InlineData("readme.txt", null)]
    [InlineData("bin/readme.txt", null)]
    public void TargetPaths(string archivePath, string? expected)
    {
        Witcher3ModInstaller.GetTargetPath(archivePath.Split('/'), "modFoo").Should().Be(expected);
    }

    [Fact]
    public async Task ArchiveWithoutModFoldersIsNotSupported()
    {
        var loadout = await CreateLoadout();
        var archive = await AddFromPaths(["readme.txt", "images/screenshot.png"]);
        var installer = Game.LibraryItemInstallers.OfType<Witcher3ModInstaller>().Single();

        using var tx = Connection.BeginTransaction();
        var group = new LoadoutItemGroup.New(tx, out var groupId)
        {
            IsGroup = true,
            LoadoutItem = new LoadoutItem.New(tx, groupId) { Name = "test", LoadoutId = loadout },
        };
        var result = await installer.ExecuteAsync(archive, group, tx, loadout, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
    }
}
