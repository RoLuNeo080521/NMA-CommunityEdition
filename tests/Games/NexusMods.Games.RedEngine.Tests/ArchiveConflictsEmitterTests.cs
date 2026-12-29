using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Text;
using DynamicData.Kernel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Loadouts;
using NexusMods.App.UI.DiagnosticSystem;
using NexusMods.Games.RedEngine.Cyberpunk2077;
using NexusMods.Games.RedEngine.Cyberpunk2077.Archives;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Games.RedEngine.Cyberpunk2077.SortOrder;
using NexusMods.Games.TestFramework;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.MnemonicDB.Abstractions.ElementComparers;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.IO;
using NexusMods.Sdk.Loadouts;
using Xunit.Abstractions;

namespace NexusMods.Games.RedEngine.Tests;

public class ArchiveConflictsEmitterTests(ITestOutputHelper helper) : ACyberpunkIsolatedGameTest<ArchiveConflictsEmitterTests>(helper)
{
    private const string Mesh = @"base\test\a.mesh";
    private const string Texture = @"base\test\a.xbm";

    protected override IServiceCollection AddServices(IServiceCollection services) => base.AddServices(services).AddDiagnosticWriter();

    private ArchiveConflictsEmitter Emitter => Game.DiagnosticEmitters.OfType<ArchiveConflictsEmitter>().Single();

    [Fact]
    public async Task ArchivesOfWolvenKit_AreComparedByContent()
    {
        // Packed with WolvenKit 9.1.0. Both have the resources same.mesh, with the same content, different.mesh, with
        // contents of different sizes, and samesize.wem, with different contents of the same size.
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("archive/pc/mod/moda.archive", await ReadResource("moda.archive")));
        await AddMod(loadout, "Mod B", ("archive/pc/mod/modb.archive", await ReadResource("modb.archive")));

        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle("the conflicts of a loadout are a single entry").Which;

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Suggestion, "most conflicts are intended");
        var writer = ServiceProvider.GetRequiredService<IDiagnosticWriter>();
        diagnostic.FormatSummary(writer).Should().Be("2 enabled mods change the same meshes, textures or other resources of the game");
        diagnostic.FormatDetails(writer).Should().Contain("- **Mod A** replaces 2 resources of **Mod B**");
    }

    [Fact]
    public async Task ArchiveOfWolvenKit_HasItsResources()
    {
        var archive = await ResourceArchive.ReadAsync(new MemoryStream(await ReadResource("moda.archive")), CancellationToken.None);

        archive.Resources.Should().BeEquivalentTo([
            HashPath(@"base\test\same.mesh"),
            HashPath(@"base\test\different.mesh"),
            HashPath(@"base\test\samesize.wem"),
            HashPath(@"base\test\onlya.mesh"),
        ]);
    }

    [Fact]
    public async Task DifferentResources_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Texture, "B"))));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task FirstArchiveInAsciiOrder_Wins()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Lower", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "lower"))));
        await AddMod(loadout, "Upper", ("archive/pc/mod/B.archive", CreateArchive((Mesh, "upper"))));
        await AddMod(loadout, "Symbol", ("archive/pc/mod/#z.archive", CreateArchive((Texture, "symbol"), (Mesh, "symbol"))));

        (await GetConflicts(loadout)).Should().BeEquivalentTo(
            "- **Symbol** replaces 1 resource of **Lower**",
            "- **Symbol** replaces 1 resource of **Upper**"
        );
    }

    [Fact]
    public async Task UpperCaseName_WinsOverLowerCaseName()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Lower", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "lower"))));
        await AddMod(loadout, "Upper", ("archive/pc/mod/B.archive", CreateArchive((Mesh, "upper"))));

        (await GetConflicts(loadout)).Should().Equal("- **Upper** replaces 1 resource of **Lower**");
    }

    [Fact]
    public async Task ModList_ChangesTheOrder()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B"))));
        await AddMod(loadout, "Mod C", ("archive/pc/mod/c.archive", CreateArchive((Mesh, "C"))));
        await AddMod(loadout, "List", ("archive/pc/mod/modlist.txt", Encoding.UTF8.GetBytes("c.archive\r\nb.archive\r\n")));

        (await GetConflicts(loadout)).Should().BeEquivalentTo(
            "- **Mod C** replaces 1 resource of **Mod A**",
            "- **Mod C** replaces 1 resource of **Mod B**"
        );
    }

    [Fact]
    public async Task Archives_WinOverRedMods()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "REDmod",
            ("mods/A/info.json", "{}"u8.ToArray()),
            ("mods/A/archives/a.archive", CreateArchive((Mesh, "REDmod")))
        );
        await AddMod(loadout, "Archive", ("archive/pc/mod/z.archive", CreateArchive((Mesh, "archive"))));

        (await GetConflicts(loadout)).Should().Equal("- **Archive** replaces 1 resource of **REDmod**");
    }

    [Fact]
    public async Task RedMods_FollowTheirLoadOrder()
    {
        var loadout = await CreateLoadout();
        foreach (var name in new[] { "One", "Two" })
        {
            await AddMod(loadout, name,
                ($"mods/{name}/info.json", "{}"u8.ToArray()),
                ($"mods/{name}/archives/{name}.archive", CreateArchive((Mesh, name)))
            );
        }

        var order = ServiceProvider.GetRequiredService<RedModSortOrderVariety>().GetRedModOrder(loadout, Optional.None<CollectionGroupId>(), Connection.Db);
        order.Should().HaveCount(2);

        (await GetConflicts(loadout)).Should().Equal($"- **{order[0]}** replaces 1 resource of **{order[1]}**");
    }

    [Fact]
    public async Task ArchivesTheGameDoesNotLoad_AreIgnored()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        await AddMod(loadout, "In a folder", ("archive/pc/mod/folder/b.archive", CreateArchive((Mesh, "B"))));
        await AddMod(loadout, "REDmod without info.json", ("mods/C/archives/c.archive", CreateArchive((Mesh, "C"))));

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task ArchivesOfTheSameMod_HaveNoConflict()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A",
            ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))),
            ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B")))
        );

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task DisabledMods_AreIgnored()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        var modB = await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B"))));

        using (var tx = Connection.BeginTransaction())
        {
            tx.Add(modB, LoadoutItem.Disabled, Null.Instance);
            await tx.Commit();
        }

        (await Diagnose(loadout)).Should().BeEmpty();
    }

    [Fact]
    public async Task DamagedArchive_DoesNotHideTheOtherConflicts()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Damaged", ("archive/pc/mod/0.archive", "not an archive, and longer than the header of one"u8.ToArray()));
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B"))));

        (await GetConflicts(loadout)).Should().Equal("- **Mod A** replaces 1 resource of **Mod B**");
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(uint.MaxValue)]
    public async Task ArchiveWithDamagedContents_DoesNotHideTheOtherConflicts(uint offset)
    {
        // Its list is fine, but the position of the resource is outside of the file
        var damaged = CreateArchive((Mesh, "0"));
        damaged = Replace(damaged, damaged.Length - 16, offset);
        damaged = Replace(damaged, damaged.Length - 12, offset);

        var loadout = await CreateLoadout();
        await AddMod(loadout, "Damaged", ("archive/pc/mod/z.archive", damaged));
        await AddMod(loadout, "Mod A", ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));
        await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B"))));

        (await GetConflicts(loadout)).Should().Equal("- **Mod A** replaces 1 resource of **Mod B**");
    }

    [Fact]
    public async Task ExternalChanges_HaveTheNameOfTheApp()
    {
        var loadout = await CreateLoadout();
        await AddMod(loadout, "Mod B", ("archive/pc/mod/b.archive", CreateArchive((Mesh, "B"))));

        LoadoutItemGroupId overrides;
        using (var tx = Connection.BeginTransaction())
        {
            var group = new LoadoutOverridesGroup.New(tx, out var id)
            {
                OverridesForId = loadout,
                LoadoutItemGroup = new LoadoutItemGroup.New(tx, id)
                {
                    IsGroup = true,
                    LoadoutItem = new LoadoutItem.New(tx, id) { Name = "Overrides", LoadoutId = loadout },
                },
            };
            var result = await tx.Commit();
            overrides = LoadoutItemGroupId.From(result.Remap(group).Id);
        }

        await AddFiles(loadout, overrides, ("archive/pc/mod/a.archive", CreateArchive((Mesh, "A"))));

        (await GetConflicts(loadout)).Should().Equal("- **External Changes** replaces 1 resource of **Mod B**");
    }

    public static TheoryData<string, byte[]> DamagedArchives()
    {
        var archive = CreateArchive((Mesh, "A"));
        return new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "shorter than the header", archive[..20] },
            { "another format", Replace(archive, 0, 0) },
            { "without its index", archive[..^10] },
            { "index too small for a table", Replace(archive, 16, 8) },
            { "too many entries", Replace(archive, 40 + 1 + 16, uint.MaxValue) },
            { "segment outside of the table", Replace(archive, 40 + 1 + 28 + 24, 2) },
        };
    }

    [Theory]
    [MemberData(nameof(DamagedArchives))]
    public async Task DamagedArchive_ThrowsInvalidData(string reason, byte[] content)
    {
        var act = () => ResourceArchive.ReadAsync(new MemoryStream(content), CancellationToken.None);
        await act.Should().ThrowAsync<InvalidDataException>(because: reason);
    }

    private static byte[] Replace(byte[] archive, int offset, uint value)
    {
        var copy = archive.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    private static Task<byte[]> ReadResource(string name)
        => File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Resources", "Archives", name));

    private async Task<Diagnostic[]> Diagnose(Loadout.ReadOnly loadout)
    {
        loadout = Loadout.Load(Connection.Db, loadout.Id);
        var syncTree = (await Synchronizer.BuildSyncTree(loadout)).ToFrozenDictionary();
        return await Emitter.Diagnose(loadout, syncTree, CancellationToken.None).ToArrayAsync();
    }

    private async Task<string[]> GetConflicts(Loadout.ReadOnly loadout)
    {
        var diagnostic = (await Diagnose(loadout)).Should().ContainSingle().Which;
        return diagnostic.Should().BeOfType<Diagnostic<Diagnostics.ArchiveConflictsMessageData>>().Which.MessageData.Conflicts.Split('\n');
    }

    private async Task<LoadoutItemGroupId> AddMod(Loadout.ReadOnly loadout, string name, params (string Path, byte[] Content)[] files)
    {
        LoadoutItemGroupId mod;
        using (var tx = Connection.BeginTransaction())
        {
            var group = AddEmptyGroup(tx, loadout, name);
            var result = await tx.Commit();
            mod = LoadoutItemGroupId.From(result[group.Value]);
        }

        await AddFiles(loadout, mod, files);
        return mod;
    }

    private async Task AddFiles(Loadout.ReadOnly loadout, LoadoutItemGroupId mod, params (string Path, byte[] Content)[] files)
    {
        await FileStore.BackupFiles(files.Select(file => new ArchivedFileEntry(
            new MemoryStreamFactory(file.Path, new MemoryStream(file.Content)),
            file.Content.xxHash3(),
            Size.FromLong(file.Content.Length)
        )));

        using var tx = Connection.BeginTransaction();
        foreach (var (path, content) in files)
        {
            _ = new LoadoutFile.New(tx, out var id)
            {
                Hash = content.xxHash3(),
                Size = Size.FromLong(content.Length),
                LoadoutItemWithTargetPath = new LoadoutItemWithTargetPath.New(tx, id)
                {
                    TargetPath = new GamePath(LocationId.Game, path).ToGamePathParentTuple(loadout),
                    LoadoutItem = new LoadoutItem.New(tx, id)
                    {
                        LoadoutId = loadout,
                        Name = path,
                        ParentId = mod,
                    },
                },
            };
        }

        await tx.Commit();
    }

    /// <summary>
    /// Creates an archive: a header of 40 bytes, the contents, then the index.
    /// </summary>
    private static byte[] CreateArchive(params (string Path, string Content)[] resources)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        var contents = resources.Select(resource => Encoding.UTF8.GetBytes(resource.Content)).ToArray();
        var indexPosition = 40 + contents.Sum(content => content.Length);
        var indexSize = 28 + resources.Length * (56 + 16);

        writer.Write("RDAR"u8);
        writer.Write(12u); // version
        writer.Write((ulong)indexPosition);
        writer.Write((uint)indexSize);
        writer.Write(0UL); // debug position
        writer.Write(0u); // debug size
        writer.Write((ulong)(indexPosition + indexSize));
        foreach (var content in contents) writer.Write(content);

        writer.Write(8u); // offset of the table
        writer.Write((uint)(indexSize - 8));
        writer.Write(0UL); // CRC
        writer.Write((uint)resources.Length); // entries
        writer.Write((uint)resources.Length); // segments
        writer.Write(0u); // dependencies

        for (var i = 0; i < resources.Length; i++)
        {
            writer.Write(HashPath(resources[i].Path));
            writer.Write(0L); // timestamp
            writer.Write(0u); // inline buffer segments
            writer.Write((uint)i); // first segment
            writer.Write((uint)i + 1); // end of the segments
            writer.Write(0u); // first dependency
            writer.Write(0u); // end of the dependencies
            writer.Write(new byte[20]); // SHA-1
        }

        var offset = 40UL;
        foreach (var content in contents)
        {
            writer.Write(offset);
            writer.Write((uint)content.Length); // compressed size
            writer.Write((uint)content.Length);
            offset += (ulong)content.Length;
        }

        return stream.ToArray();
    }

    /// <summary>
    /// FNV-1a, 64 bits.
    /// </summary>
    private static ulong HashPath(string path)
        => Encoding.UTF8.GetBytes(path).Aggregate(0xcbf29ce484222325, (hash, b) => (hash ^ b) * 0x100000001b3);
}
