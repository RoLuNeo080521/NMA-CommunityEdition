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

    private static ModUid Page(uint modId, NexusModsGameId? game = null) => new(ModId.From(modId), game ?? Cyberpunk);

    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddDiagnosticWriter()
            .AddSingleton<INexusModRequirements>(_requirements);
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

    private string Format(Diagnostic diagnostic) => diagnostic.FormatSummary(ServiceProvider.GetRequiredService<IDiagnosticWriter>());

    private string FormatDetails(Diagnostic diagnostic) => diagnostic.FormatDetails(ServiceProvider.GetRequiredService<IDiagnosticWriter>());

    /// <summary>
    /// Adds a mod downloaded from the given Nexus Mods page to the loadout, in its own collection unless a parent is given.
    /// </summary>
    private async Task<LoadoutItemGroupId> AddNexusMod(Loadout.ReadOnly loadout, ModUid modPage, string name, bool disabled = false, LoadoutItemGroupId? parent = null)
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
            Uid = new FileUid(FileId.From((uint)Random.Shared.Next(1, int.MaxValue)), modPage.GameId),
            Name = name,
            Version = "1.0",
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
}
