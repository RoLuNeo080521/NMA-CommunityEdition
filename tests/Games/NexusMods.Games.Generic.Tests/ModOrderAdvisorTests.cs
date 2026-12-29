using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Collections;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Abstractions.NexusModsLibrary;
using NexusMods.Abstractions.NexusModsLibrary.Models;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Abstractions.NexusWebApi.Types;
using NexusMods.Games.TestFramework;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Library;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.NexusModsApi;
using Xunit.Abstractions;

namespace NexusMods.Games.Generic.Tests;

public class ModOrderAdvisorTests(ITestOutputHelper helper) : ACyberpunkIsolatedGameTest<ModOrderAdvisorTests>(helper)
{
    private static readonly NexusModsGameId Cyberpunk = NexusModsGameId.From(3333);

    // Initialized before the base constructor calls AddServices
    private readonly FakeNexus _nexus = new();

    private IModOrderAdvisor Advisor => ServiceProvider.GetRequiredService<IModOrderAdvisor>();

    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddSingleton<INexusModRequirements>(_nexus)
            .AddSingleton<INexusFileRequirements>(_nexus)
            .AddSingleton<INexusFileCategories>(_nexus);
    }

    [Fact]
    public async Task ModThatRequiresAnotherOne_ShouldWin()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Patch", modId: 1, fileId: 10, "shared.txt", "patch.txt");
        await AddMod(loadout, "Base", modId: 2, fileId: 20, "shared.txt", "base.txt");
        await AddMod(loadout, "Unrelated", modId: 3, fileId: 30, "other.txt");
        _nexus.ModRequirements[1] = [2, 3];

        var suggestion = (await Advisor.GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;

        suggestion.WinnerName.Should().Be("Patch");
        suggestion.Reason.Should().Be(ModOrderReason.Requirement);
        var change = suggestion.Changes.Should().ContainSingle("the other required mod has no file in common").Which;
        change.LoserName.Should().Be("Base");
        change.Explanation.Should().Be("Patch requires Base.");
        change.Conflicts.Should().Be("1 file");
    }

    [Fact]
    public async Task FileThatRequiresAnotherOne_ShouldWin()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Patch", modId: 1, fileId: 10, "shared.txt", "patch.txt");
        await AddMod(loadout, "Base", modId: 2, fileId: 21, "shared.txt", "base.txt");
        _nexus.FileRequirements[10] = (ModId: 2, FileId: 20);

        (await Advisor.GetAdvice(loadout)).Suggestions.Should().ContainSingle("it's another version of the required file")
            .Which.Changes[0].Explanation.Should().Be("Patch requires Base.");
    }

    [Fact]
    public async Task OptionalFileOfAModPage_ShouldWinOverTheMainFile()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Optional", modId: 1, fileId: 10, "shared.txt", "a.txt");
        await AddMod(loadout, "Main", modId: 1, fileId: 11, "shared.txt", "b.txt");
        await AddMod(loadout, "Old", modId: 1, fileId: 12, "shared.txt", "c.txt");
        _nexus.Categories[10] = NexusFileCategory.Optional;
        _nexus.Categories[11] = NexusFileCategory.Main;
        _nexus.Categories[12] = NexusFileCategory.Old;

        var advice = await Advisor.GetAdvice(loadout);
        advice.Suggestions.Should().BeEmpty("the old file hides both of them");

        await DisableItem(LoadoutItem.FindByLoadout(Connection.Db, loadout).Single(item => item.Name == "Old").Id);
        var suggestion = (await Advisor.GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Optional");
        suggestion.Reason.Should().Be(ModOrderReason.SameModPage);
        suggestion.Changes.Should().ContainSingle().Which.Explanation.Should().Be("Optional is an optional file from the mod page of Main.");
    }

    [Fact]
    public async Task ModThatALargerOneHides_ShouldWinOrBeDisabled()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Small", modId: 1, fileId: 10, "a.txt", "b.txt");
        await AddMod(loadout, "Large", modId: 2, fileId: 20, "a.txt", "b.txt", "c.txt");

        var suggestion = (await Advisor.GetAdvice(loadout)).Suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be("Small");
        suggestion.Reason.Should().Be(ModOrderReason.Hidden);
        suggestion.Changes[0].Explanation.Should().Be("It does nothing now: all its files are replaced.");
    }

    [Theory]
    [InlineData("Small", 2, new[] { "a.txt", "b.txt" })] // from the same mod page
    [InlineData("Large-2-1-1.zip", 1, new[] { "a.txt", "b.txt" })] // another version
    [InlineData("Small", 1, new[] { "a.txt", "d.txt" })] // still has a file
    [InlineData("Small", 1, new[] { "a.txt", "b.txt", "c.txt" })] // as large
    public async Task OtherModsWithReplacedFiles_AreNotSuggested(string name, uint modId, string[] files)
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, name, modId, fileId: 10, files);
        await AddMod(loadout, "Large-2-1-2.zip", modId: 2, fileId: 20, "a.txt", "b.txt", "c.txt");

        (await Advisor.GetAdvice(loadout)).Suggestions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(CollectionDownloadRuleType.After, "Collection Mod A")]
    [InlineData(CollectionDownloadRuleType.Before, null)]
    public async Task RulesOfTheCollections_AreFollowed(CollectionDownloadRuleType ruleType, string? expectedWinner)
    {
        var loadout = await CreateLoadout();
        await AddCollection(loadout, ruleType, "Collection Mod A", "Collection Mod B");

        var suggestions = (await Advisor.GetAdvice(loadout)).Suggestions;

        if (expectedWinner is null)
        {
            suggestions.Should().BeEmpty();
            return;
        }

        var suggestion = suggestions.Should().ContainSingle().Which;
        suggestion.WinnerName.Should().Be(expectedWinner);
        suggestion.Reason.Should().Be(ModOrderReason.Collection);
        suggestion.Changes[0].Explanation.Should().Be("It's a rule of the collection Some Collection.");
    }

    [Fact]
    public async Task WithoutNexusMods_ThePlayerIsTold()
    {
        _nexus.IsOnline = false;
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", modId: 1, fileId: 10, "a.txt");
        await AddMod(loadout, "Mod B", modId: 1, fileId: 11, "b.txt");

        (await Advisor.GetAdvice(loadout)).Warnings.Should().Equal(
            "The requirements of some mods couldn't be downloaded from Nexus Mods.",
            "The kinds of some files couldn't be downloaded from Nexus Mods."
        );
    }

    [Fact]
    public async Task Apply_CanBeUndone()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Patch", modId: 1, fileId: 10, "shared.txt", "patch.txt");
        await AddMod(loadout, "Base", modId: 2, fileId: 20, "shared.txt", "base.txt");
        await AddMod(loadout, "Unrelated", modId: 3, fileId: 30, "other.txt");
        _nexus.ModRequirements[1] = [2];

        Advisor.CanUndo(loadout).Should().BeFalse();
        await Advisor.Undo(loadout);
        GetOrder().Should().Equal("Patch", "Base", "Unrelated");

        var advice = await Advisor.GetAdvice(loadout);
        await Advisor.Apply(loadout, advice.GetPreview(advice.Suggestions).Order);
        GetOrder().Should().Equal("Base", "Patch", "Unrelated");
        (await Advisor.GetAdvice(loadout)).Suggestions.Should().BeEmpty();

        // A mod installed in the meantime still wins over the others
        await AddMod(loadout, "New", modId: 4, fileId: 40, "new.txt");
        Advisor.CanUndo(loadout).Should().BeTrue();
        await Advisor.Undo(loadout);
        GetOrder().Should().Equal("Patch", "Base", "Unrelated", "New");
        Advisor.CanUndo(loadout).Should().BeFalse();
        return;

        IEnumerable<string> GetOrder() => LoadoutItemGroupPriority
            .FindByLoadout(Connection.Db, loadout)
            .OrderBy(priority => priority.Priority)
            .Select(priority => priority.Target.AsLoadoutItem().Name);
    }

    /// <summary>
    /// Adds a mod downloaded from Nexus Mods like the app does, so that it wins over the mods added before it.
    /// </summary>
    private async Task AddMod(Loadout.ReadOnly loadout, string name, uint modId, uint fileId, params string[] files)
    {
        var parent = LoadoutItemGroupId.From(Loadout.Load(Connection.Db, loadout.Id).MutableCollections().First().CollectionId);
        var modPage = new ModUid(ModId.From(modId), Cyberpunk);

        await LoadoutManager.InstallItemWrapper(loadout, tx =>
        {
            // The mods of the same page share it, as in the app
            var existingPage = NexusModsModPageMetadata.FindByUid(Connection.Db, modPage).FirstOrDefault();
            var modPageId = existingPage.IsValid() ? existingPage.Id : new NexusModsModPageMetadata.New(tx)
            {
                Uid = modPage,
                Name = name,
                GameDomain = GameDomain.From("cyberpunk2077"),
                UpdatedAt = DateTimeOffset.UnixEpoch,
                DataUpdatedAt = DateTimeOffset.UnixEpoch,
            }.Id;

            var file = new NexusModsFileMetadata.New(tx)
            {
                Uid = new FileUid(FileId.From(fileId), Cyberpunk),
                Name = name,
                Version = "1.0",
                UploadedAt = DateTimeOffset.UnixEpoch,
                ModPageId = modPageId,
            };

            var libraryItem = new NexusModsLibraryItem.New(tx, out var libraryItemId)
            {
                FileMetadataId = file.Id,
                ModPageMetadataId = modPageId,
                LibraryItem = new LibraryItem.New(tx, libraryItemId) { Name = name },
            };

            _ = new LibraryLinkedLoadoutItem.New(tx, out var groupId)
            {
                LibraryItemId = libraryItem.Id,
                LoadoutItemGroup = new LoadoutItemGroup.New(tx, groupId)
                {
                    IsGroup = true,
                    LoadoutItem = new LoadoutItem.New(tx, groupId) { LoadoutId = loadout.Id, Name = name, ParentId = parent },
                },
            };

            foreach (var path in files) AddFile(tx, loadout, groupId, new GamePath(LocationId.Game, path), $"{name} {path}");
            return Task.FromResult(LoadoutItemGroupId.From(groupId));
        });
    }

    /// <summary>
    /// Adds a collection made by someone else, with a rule between its first two mods. They have a file in common.
    /// </summary>
    private async Task AddCollection(Loadout.ReadOnly loadout, CollectionDownloadRuleType ruleType, params string[] mods)
    {
        using var tx = Connection.BeginTransaction();
        _ = new CollectionGroup.New(tx, out var collectionId)
        {
            IsReadOnly = true,
            LoadoutItemGroup = new LoadoutItemGroup.New(tx, collectionId)
            {
                IsGroup = true,
                LoadoutItem = new LoadoutItem.New(tx, collectionId) { LoadoutId = loadout, Name = "Some Collection" },
            },
        };

        var revisionId = tx.TempId();
        var downloads = mods.Select((mod, index) => new CollectionDownload.New(tx) { CollectionRevisionId = revisionId, Name = mod, IsOptional = false, ArrayIndex = index }).ToArray();
        _ = new CollectionDownloadRules.New(tx) { SourceId = downloads[0].Id, OtherId = downloads[1].Id, RuleType = ruleType, ArrayIndex = 0 };
        var result = await tx.Commit();

        foreach (var (index, mod) in mods.Index())
        {
            await LoadoutManager.InstallItemWrapper(loadout, itemTx =>
            {
                _ = new NexusCollectionItemLoadoutGroup.New(itemTx, out var id)
                {
                    DownloadId = result[downloads[index].Id],
                    IsRequired = true,
                    LoadoutItemGroup = new LoadoutItemGroup.New(itemTx, id)
                    {
                        IsGroup = true,
                        LoadoutItem = new LoadoutItem.New(itemTx, id) { LoadoutId = loadout, Name = mod, ParentId = result[collectionId] },
                    },
                };
                AddFile(itemTx, loadout, id, new GamePath(LocationId.Game, "shared.txt"), mod);
                AddFile(itemTx, loadout, id, new GamePath(LocationId.Game, $"{mod}.txt"), mod);
                return Task.FromResult(LoadoutItemGroupId.From(id));
            });
        }
    }

    private sealed class FakeNexus : INexusModRequirements, INexusFileRequirements, INexusFileCategories
    {
        public bool IsOnline { get; set; } = true;
        public Dictionary<uint, uint[]> ModRequirements { get; } = new();
        public Dictionary<uint, (uint ModId, uint FileId)> FileRequirements { get; } = new();
        public Dictionary<uint, NexusFileCategory> Categories { get; } = new();

        public ValueTask<IReadOnlyDictionary<ModUid, NexusModRequirement[]>> GetRequirements(IReadOnlyCollection<ModUid> modPages, CancellationToken cancellationToken)
            => ToResult(modPages, page => true, page => ModRequirements.GetValueOrDefault(page.ModId.Value, []).Select(id => new NexusModRequirement(new ModUid(ModId.From(id), Cyberpunk), $"Mod {id}")).ToArray());

        public ValueTask<IReadOnlyDictionary<FileUid, NexusFileRequirement[]>> GetRequirements(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
            => ToResult(files, file => FileRequirements.ContainsKey(file.FileId.Value), file =>
            {
                var (modId, fileId) = FileRequirements[file.FileId.Value];
                return new[] { new NexusFileRequirement(new NexusAcceptedFile(new FileUid(FileId.From(fileId), Cyberpunk), new ModUid(ModId.From(modId), Cyberpunk), "main", 1, NexusFileAvailability.Current)) };
            });

        public ValueTask<IReadOnlyDictionary<FileUid, NexusFileCategory>> GetCategories(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
            => ToResult(files, file => Categories.ContainsKey(file.FileId.Value), file => Categories[file.FileId.Value]);

        public ValueTask<IReadOnlyDictionary<FileUid, NexusFileDetails>> GetFileDetails(IReadOnlyCollection<FileUid> files, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<ModUid, string>> GetModNames(IReadOnlyCollection<ModUid> modPages, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        private ValueTask<IReadOnlyDictionary<TKey, TValue>> ToResult<TKey, TValue>(IEnumerable<TKey> keys, Func<TKey, bool> isKnown, Func<TKey, TValue> getValue) where TKey : notnull
            => ValueTask.FromResult<IReadOnlyDictionary<TKey, TValue>>(keys.Where(key => IsOnline && isKnown(key)).ToDictionary(key => key, getValue));
    }
}
