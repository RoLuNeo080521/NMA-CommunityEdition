using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.NexusModsLibrary;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Abstractions.NexusWebApi.Types;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Games.TestFramework;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Library;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.NexusModsApi;
using Xunit.Abstractions;

namespace NexusMods.Games.Generic.Tests;

public class MissingNexusRequirementsEmitterTests(ITestOutputHelper helper) : ACyberpunkIsolatedGameTest<MissingNexusRequirementsEmitterTests>(helper)
{
    private static readonly NexusModsGameId Cyberpunk = NexusModsGameId.From(3333);
    private static readonly GameDomain CyberpunkDomain = GameDomain.From("cyberpunk2077");

    private static readonly ModUid Framework = Page(1);
    private static readonly ModUid Mod = Page(2);
    private static readonly ModUid OtherMod = Page(3);

    // Initialized before the base constructor calls AddServices
    private readonly FakeNexusModRequirements _requirements = new();
    private readonly FakeNexusFileRequirements _fileRequirements = new();

    private static readonly FileUid ModFile = File(20);

    private static ModUid Page(uint modId, NexusModsGameId? game = null) => new(ModId.From(modId), game ?? Cyberpunk);

    private static FileUid File(uint fileId) => new(FileId.From(fileId), Cyberpunk);

    private static NexusAcceptedFile FrameworkFile(uint fileId, string group = "main", int position = 1, NexusFileAvailability availability = NexusFileAvailability.Current, ModUid? page = null)
        => new(File(fileId), page ?? Framework, group, position, availability);

    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddDiagnosticWriter()
            .AddSingleton<INexusModRequirements>(_requirements)
            .AddSingleton<INexusFileRequirements>(_fileRequirements);
    }

    private async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout, IEnumerable<ModId>? requirementsCheckedElsewhere = null)
    {
        var emitter = new MissingNexusRequirementsEmitter(ServiceProvider, requirementsCheckedElsewhere);
        return await emitter.Diagnose(Loadout.Load(Connection.Db, loadout.Id), CancellationToken.None).ToArrayAsync();
    }

    [Fact]
    public async Task RequirementNotInTheLoadout_IsMissing()
    {
        var loadout = await CreateLoadout();
        var mod = await AddNexusMod(loadout, Mod, "Some Mod");
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        var data = diagnostic.Should().BeOfType<Diagnostic<Diagnostics.MissingNexusRequirementMessageData>>().Which.MessageData;
        data.Mod.DataId.Should().Be(mod);
        data.RequiredModName.Should().Be("Some Framework");
        data.RequiredModLink.Uri.ToString().Should().StartWith("https://www.nexusmods.com/cyberpunk2077/mods/1");
        Format(diagnostic).Should().Be("'Some Mod' requires 'Some Framework', which isn't installed");
    }

    [Fact]
    public async Task RequirementDisabledInTheLoadout_IsDisabled()
    {
        var loadout = await CreateLoadout();
        var mod = await AddNexusMod(loadout, Mod, "Some Mod");
        var framework = await AddNexusMod(loadout, Framework, "Some Framework", disabled: true);
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        var data = diagnostic.Should().BeOfType<Diagnostic<Diagnostics.DisabledNexusRequirementMessageData>>().Which.MessageData;
        data.Mod.DataId.Should().Be(mod);
        data.RequiredMod.DataId.Should().Be(framework);
        Format(diagnostic).Should().Be("'Some Mod' requires 'Some Framework', which is disabled");
    }

    [Theory]
    [InlineData("Not required but recommended", "'Some Mod' recommends 'Some Framework', which isn't installed")]
    [InlineData("Optional", "'Some Mod' has an optional requirement, 'Some Framework', which isn't installed")]
    public async Task RequirementNotNeededByItsNote_IsOnlySuggested(string note, string expectedSummary)
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework", note));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion);
        Format(diagnostic).Should().Be(expectedSummary);
        FormatDetails(diagnostic).Should().Contain($"Note from the mod author: \"{note}\"");
    }

    [Theory]
    [InlineData("Not required but recommended", "'Some Mod' recommends 'Some Framework', which is disabled")]
    [InlineData("Optional", "'Some Mod' has an optional requirement, 'Some Framework', which is disabled")]
    public async Task DisabledRequirementNotNeededByItsNote_IsOnlySuggested(string note, string expectedSummary)
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        await AddNexusMod(loadout, Framework, "Some Framework", disabled: true);
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework", note));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion);
        Format(diagnostic).Should().Be(expectedSummary);
        FormatDetails(diagnostic).Should().Contain($"Note from the mod author: \"{note}\"");
    }

    [Fact]
    public async Task RequirementListedSeveralTimes_IsReportedOnceWithTheStrictestNote()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        _requirements.Set(Mod,
            new NexusModRequirement(Framework, "Some Framework", "Optional"),
            new NexusModRequirement(Framework, "Some Framework", "Required for the main file")
        );

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        FormatDetails(diagnostic).Should().Contain("Note from the mod author: \"Required for the main file\"");
    }

    [Fact]
    public async Task RequirementInTheLoadout_IsMet()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        await AddNexusMod(loadout, Framework, "Some Framework");
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task RequirementFromACollection_IsMet()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        var collection = await AddReadOnlyCollection(loadout);
        await AddNexusMod(loadout, Framework, "Some Framework", parent: collection);
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task ModsOfACollection_AreNotChecked()
    {
        var loadout = await CreateLoadout();
        var collection = await AddReadOnlyCollection(loadout);
        await AddNexusMod(loadout, Mod, "Some Mod", parent: collection);
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        (await Diagnose(loadout)).Should().BeEmpty("the curator of the collection chose what it includes");
        _requirements.RequestedModPages.Should().NotContain(Mod);
    }

    [Fact]
    public async Task DisabledMods_AreNotChecked()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", disabled: true);
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task RequirementOfAnotherGame_IsIgnored()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        // A tool on the site's own pages, like a mod manager
        _requirements.Set(Mod, new NexusModRequirement(Page(1, NexusModsGameId.From(2295)), "Some Tool"));

        (await Diagnose(loadout)).Should().BeEmpty("a loadout only holds mods of its game");
    }

    [Fact]
    public async Task RequirementCheckedElsewhere_IsIgnored()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod");
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"), new NexusModRequirement(OtherMod, "Other Mod"));

        var diagnostics = await Diagnose(loadout, requirementsCheckedElsewhere: [Framework.ModId]);

        diagnostics.Should().ContainSingle()
            .Which.Should().BeOfType<Diagnostic<Diagnostics.MissingNexusRequirementMessageData>>()
            .Which.MessageData.RequiredModName.Should().Be("Other Mod");
    }

    [Fact]
    public async Task SeveralFilesOfTheSamePage_AreCheckedOnce()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod - Main File");
        await AddNexusMod(loadout, Mod, "Some Mod - Optional File");
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"));

        (await Diagnose(loadout)).Should().ContainSingle();
    }

    [Fact]
    public async Task WithoutNexusMods_NothingIsFetched()
    {
        var loadout = await CreateLoadout();

        (await Diagnose(loadout)).Should().BeEmpty();
        _requirements.RequestedModPages.Should().BeEmpty();
    }

    [Fact]
    public async Task RequiredFileNotInTheLoadout_IsMissing()
    {
        var loadout = await CreateLoadout();
        var mod = await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(
            FrameworkFile(10, position: 1, availability: NexusFileAvailability.Old),
            FrameworkFile(12, position: 3),
            FrameworkFile(11, position: 2),
            FrameworkFile(13, position: 4, availability: NexusFileAvailability.Unavailable)
        ));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.Should().BeOfType<Diagnostic<Diagnostics.MissingRequiredFileMessageData>>().Which.MessageData.Mod.DataId.Should().Be(mod);
        Format(diagnostic).Should().Be("'Some Mod' requires 'Mod 1', which isn't installed");
        FormatDetails(diagnostic).Should().Contain("- **Mod 1**: [File 12](https://www.nexusmods.com/cyberpunk2077/mods/1?tab=files&file_id=12&nmm=1");
    }

    [Fact]
    public async Task MissingRequiredFile_ListsTheAlternatives()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(
            FrameworkFile(10, group: "steam"),
            FrameworkFile(11, group: "gog"),
            FrameworkFile(12, group: "retired", availability: NexusFileAvailability.Old),
            FrameworkFile(13, group: "old 1", availability: NexusFileAvailability.Old, page: OtherMod),
            FrameworkFile(14, group: "old 2", availability: NexusFileAvailability.Old, page: OtherMod)
        ));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        Format(diagnostic).Should().Be("'Some Mod' requires 'Mod 1' or 'Mod 3', which isn't installed");
        var files = diagnostic.Should().BeOfType<Diagnostic<Diagnostics.MissingRequiredFileMessageData>>().Which.MessageData.RequiredFiles.Split('\n');
        files.Should().HaveCount(3);
        files[0].Should().StartWith("- **Mod 1**: [File 10](");
        files[1].Should().StartWith("- **Mod 1**: [File 11](");
        files[2].Should().StartWith("- **Mod 3**: a current file from [the mod page](https://www.nexusmods.com/cyberpunk2077/mods/3?");
    }

    [Fact]
    public async Task AcceptedFileInTheLoadout_MeetsTheRequirement()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        await AddNexusMod(loadout, OtherMod, "Other Mod", file: File(11));
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10), FrameworkFile(11, group: "other", page: OtherMod)));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task OtherFileOfTheRequiredPage_MeetsTheRequirement()
    {
        // Like the versions of Cyber Engine Tweaks: the newest ones aren't in the update group that other mods require
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        await AddNexusMod(loadout, Framework, "Some Framework", file: File(11));
        _fileRequirements.SetDetails(File(11), new NexusFileDetails("New File", "2.0", "new group"));
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10, availability: NexusFileAvailability.Old)));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task RequiredFileRemovedFromNexusMods_MeetsTheRequirement()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        await AddNexusMod(loadout, Framework, "Some Framework", file: File(11));
        _fileRequirements.SetDetails(File(11), details: null);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10)));

        (await Diagnose(loadout)).Should().BeEmpty("nothing tells that the version is refused");
    }

    [Fact]
    public async Task OtherVersionOfTheRequiredFile_IsRefused()
    {
        var loadout = await CreateLoadout();
        var mod = await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        var framework = await AddNexusMod(loadout, Framework, "Some Framework", file: File(9), version: "0.9");
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10, position: 1), FrameworkFile(11, position: 2), FrameworkFile(12, group: "other", position: 3)));

        // Being reported elsewhere only covers missing mods, not their version
        foreach (var checkedElsewhere in new ModId[][] { [], [Framework.ModId] })
        {
            var diagnostic = (await Diagnose(loadout, checkedElsewhere)).Should().ContainSingle().Which;

            var data = diagnostic.Should().BeOfType<Diagnostic<Diagnostics.RefusedVersionOfRequiredFileMessageData>>().Which.MessageData;
            data.Mod.DataId.Should().Be(mod);
            data.RequiredMod.DataId.Should().Be(framework);
            data.InstalledVersion.Should().Be("0.9");
            data.AcceptedFile.Should().StartWith("[File 11](");
            Format(diagnostic).Should().Be("'Some Mod' requires another version of 'Some Framework'");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequiredFileDisabledInTheLoadout_IsDisabled(bool withOtherVersionEnabled)
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        if (withOtherVersionEnabled) await AddNexusMod(loadout, Framework, "Old Framework", file: File(9));
        var framework = await AddNexusMod(loadout, Framework, "Some Framework", file: File(10), disabled: true);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10)));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        diagnostic.Should().BeOfType<Diagnostic<Diagnostics.DisabledRequiredFileMessageData>>().Which.MessageData.RequiredMod.DataId.Should().Be(framework);
        Format(diagnostic).Should().Be("'Some Mod' requires 'Some Framework', which is disabled");
    }

    [Fact]
    public async Task OtherVersionOfAReplacedFile_IsRefused()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        await AddNexusMod(loadout, Framework, "Some Framework", file: File(9), version: "0.9");
        _fileRequirements.Set(ModFile, new NexusFileRequirement(
            FrameworkFile(10, availability: NexusFileAvailability.Old),
            FrameworkFile(11, group: "new group")
        ));

        (await Diagnose(loadout)).Should().ContainSingle()
            .Which.Should().BeOfType<Diagnostic<Diagnostics.RefusedVersionOfRequiredFileMessageData>>()
            .Which.MessageData.AcceptedFile.Should().StartWith("[File 10](");
    }

    [Theory]
    [InlineData(NexusFileAvailability.Current, "'Some Mod' requires 'Mod 1', which isn't installed")]
    [InlineData(NexusFileAvailability.Old, "'Some Mod' requires 'Other File', which is disabled")]
    public async Task OtherFileOfTheRequiredPageDisabled_OnlyCountsIfTheRequiredFileWasReplaced(NexusFileAvailability availability, string expectedSummary)
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        await AddNexusMod(loadout, Framework, "Other File", file: File(11), disabled: true);
        _fileRequirements.SetDetails(File(11), new NexusFileDetails("Other File", "1.0", "other group"));
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10, availability: availability)));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;

        Format(diagnostic).Should().Be(expectedSummary);
    }

    [Fact]
    public async Task RequiredFileOfTheSamePage_IsMissing()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Patch", file: ModFile);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10, page: Mod)));

        (await Diagnose(loadout)).Should().ContainSingle();
    }

    [Fact]
    public async Task FileRequirementThatCannotBeChecked_IsIgnored()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        _fileRequirements.Set(ModFile,
            // A tool on the site's own pages, like a mod manager
            new NexusFileRequirement(FrameworkFile(10), FrameworkFile(11, page: Page(1, NexusModsGameId.From(2295)))),
            // Files that can't be downloaded anymore
            new NexusFileRequirement(FrameworkFile(12, group: "removed", availability: NexusFileAvailability.Unavailable))
        );

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task FileRequirementCheckedElsewhere_IsIgnored()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10)));

        (await Diagnose(loadout, requirementsCheckedElsewhere: [Framework.ModId])).Should().BeEmpty();

        await AddNexusMod(loadout, Framework, "Some Framework", file: File(10), disabled: true);
        (await Diagnose(loadout, requirementsCheckedElsewhere: [Framework.ModId])).Should().BeEmpty();
    }

    [Fact]
    public async Task RequirementOfAModPageAndItsFiles_IsReportedOnce()
    {
        var loadout = await CreateLoadout();
        await AddNexusMod(loadout, Mod, "Some Mod - Main File", file: ModFile);
        await AddNexusMod(loadout, Mod, "Some Mod - Optional File", file: File(21));
        _requirements.Set(Mod, new NexusModRequirement(Framework, "Some Framework"), new NexusModRequirement(OtherMod, "Other Mod"));
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10)));
        _fileRequirements.Set(File(21), new NexusFileRequirement(FrameworkFile(10)));

        var diagnostics = await Diagnose(loadout);

        diagnostics.Select(Format).Should().BeEquivalentTo(
            "'Some Mod - Main File' requires 'Mod 1', which isn't installed",
            "'Some Mod - Main File' requires 'Other Mod', which isn't installed"
        );
    }

    [Fact]
    public async Task FilesOfACollectionAndDisabledFiles_AreNotChecked()
    {
        var loadout = await CreateLoadout();
        var collection = await AddReadOnlyCollection(loadout);
        await AddNexusMod(loadout, Mod, "Some Mod", file: ModFile, parent: collection);
        await AddNexusMod(loadout, OtherMod, "Other Mod", file: File(21), disabled: true);
        _fileRequirements.Set(ModFile, new NexusFileRequirement(FrameworkFile(10)));
        _fileRequirements.Set(File(21), new NexusFileRequirement(FrameworkFile(10)));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    private string Format(Diagnostic diagnostic) => diagnostic.FormatSummary(ServiceProvider.GetRequiredService<IDiagnosticWriter>());

    private string FormatDetails(Diagnostic diagnostic) => diagnostic.FormatDetails(ServiceProvider.GetRequiredService<IDiagnosticWriter>());

    /// <summary>
    /// Adds a mod downloaded from the given Nexus Mods page to the loadout, in its own collection unless a parent is given.
    /// </summary>
    private async Task<LoadoutItemGroupId> AddNexusMod(Loadout.ReadOnly loadout, ModUid modPage, string name, bool disabled = false, LoadoutItemGroupId? parent = null, FileUid? file = null, string version = "1.0")
    {
        var parentId = parent ?? LoadoutItemGroupId.From(Loadout.Load(Connection.Db, loadout.Id).MutableCollections().First().CollectionId);

        using var tx = Connection.BeginTransaction();

        var modPageMetadata = new NexusModsModPageMetadata.New(tx)
        {
            Uid = modPage,
            Name = name,
            GameDomain = CyberpunkDomain,
            UpdatedAt = DateTimeOffset.UnixEpoch,
            DataUpdatedAt = DateTimeOffset.UnixEpoch,
        };

        var fileMetadata = new NexusModsFileMetadata.New(tx)
        {
            Uid = file ?? new FileUid(FileId.From((uint)Random.Shared.Next(1_000, int.MaxValue)), modPage.GameId),
            Name = name,
            Version = version,
            UploadedAt = DateTimeOffset.UnixEpoch,
            ModPageId = modPageMetadata.Id,
        };

        var libraryItem = new NexusModsLibraryItem.New(tx, out var libraryItemId)
        {
            FileMetadataId = fileMetadata.Id,
            ModPageMetadataId = modPageMetadata.Id,
            LibraryItem = new LibraryItem.New(tx, libraryItemId)
            {
                Name = name,
            },
        };

        var linkedItem = new LibraryLinkedLoadoutItem.New(tx, out var groupId)
        {
            LibraryItemId = libraryItem.Id,
            LoadoutItemGroup = new LoadoutItemGroup.New(tx, groupId)
            {
                IsGroup = true,
                LoadoutItem = new LoadoutItem.New(tx, groupId)
                {
                    LoadoutId = loadout.Id,
                    Name = name,
                    ParentId = parentId,
                    IsDisabled = disabled,
                },
            },
        };

        var result = await tx.Commit();
        return result.Remap(linkedItem).AsLoadoutItemGroup().LoadoutItemGroupId;
    }

    /// <summary>
    /// Adds a read-only collection to the loadout, like a collection installed from Nexus Mods.
    /// </summary>
    private async Task<LoadoutItemGroupId> AddReadOnlyCollection(Loadout.ReadOnly loadout)
    {
        using var tx = Connection.BeginTransaction();
        var collection = new CollectionGroup.New(tx, out var id)
        {
            IsReadOnly = true,
            LoadoutItemGroup = new LoadoutItemGroup.New(tx, id)
            {
                IsGroup = true,
                LoadoutItem = new LoadoutItem.New(tx, id)
                {
                    Name = "Some Collection",
                    LoadoutId = loadout.Id,
                },
            },
        };

        var result = await tx.Commit();
        return result.Remap(collection).AsLoadoutItemGroup().LoadoutItemGroupId;
    }

    private sealed class FakeNexusModRequirements : INexusModRequirements
    {
        private readonly Dictionary<ModUid, NexusModRequirement[]> _requirements = new();

        public List<ModUid> RequestedModPages { get; } = [];

        public void Set(ModUid modPage, params NexusModRequirement[] requirements) => _requirements[modPage] = requirements;

        public ValueTask<IReadOnlyDictionary<ModUid, NexusModRequirement[]>> GetRequirements(IReadOnlyCollection<ModUid> modPages, CancellationToken cancellationToken)
        {
            RequestedModPages.AddRange(modPages);
            IReadOnlyDictionary<ModUid, NexusModRequirement[]> result = modPages
                .Where(_requirements.ContainsKey)
                .ToDictionary(modPage => modPage, modPage => _requirements[modPage]);
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Unless set otherwise, a file is called "File {id}" and is in the update group "main", and a mod is called "Mod {id}".
    /// </summary>
    private sealed class FakeNexusFileRequirements : INexusFileRequirements
    {
        private readonly Dictionary<FileUid, NexusFileRequirement[]> _requirements = new();
        private readonly Dictionary<FileUid, NexusFileDetails?> _details = new();

        public void Set(FileUid file, params NexusFileRequirement[] requirements) => _requirements[file] = requirements;

        public void SetDetails(FileUid file, NexusFileDetails? details) => _details[file] = details;

        public ValueTask<IReadOnlyDictionary<FileUid, NexusFileRequirement[]>> GetRequirements(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
            => ToResult(files, file => _requirements.GetValueOrDefault(file, []));

        public ValueTask<IReadOnlyDictionary<FileUid, NexusFileDetails>> GetFileDetails(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
            => ToResult(files, file => _details.TryGetValue(file, out var details) ? details : new NexusFileDetails($"File {file.FileId}", $"{file.FileId}.0", "main"));

        public ValueTask<IReadOnlyDictionary<ModUid, string>> GetModNames(IReadOnlyCollection<ModUid> modPages, CancellationToken cancellationToken)
            => ToResult(modPages, modPage => $"Mod {modPage.ModId}");

        private static ValueTask<IReadOnlyDictionary<TKey, TValue>> ToResult<TKey, TValue>(IReadOnlyCollection<TKey> keys, Func<TKey, TValue?> getValue)
            where TKey : notnull
            where TValue : class
        {
            IReadOnlyDictionary<TKey, TValue> result = keys
                .Select(key => (Key: key, Value: getValue(key)))
                .Where(tuple => tuple.Value is not null)
                .ToDictionary(tuple => tuple.Key, tuple => tuple.Value!);
            return ValueTask.FromResult(result);
        }
    }
}
