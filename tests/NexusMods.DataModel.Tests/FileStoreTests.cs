using System.Text;
using DynamicData.Kernel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.GC;
using NexusMods.Abstractions.Library;
using NexusMods.Games.TestFramework;
using NexusMods.Hashing.xxHash3;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Sdk.FileStore;
using NexusMods.Sdk.IO;
using NexusMods.Sdk.Library;
using Xunit.Abstractions;

namespace NexusMods.DataModel.Tests;

public class FileStoreTests : ACyberpunkIsolatedGameTest<FileStoreTests>
{
    private readonly ILibraryService _libraryService;
    private readonly IFileStore _fileStore;
    private readonly IConnection _connection;
    private readonly IGarbageCollectorRunner _gcRunner;

    public FileStoreTests(ITestOutputHelper helper) : base(helper)
    {
        _libraryService = ServiceProvider.GetRequiredService<ILibraryService>();
        _fileStore = ServiceProvider.GetRequiredService<IFileStore>();
        _connection = ServiceProvider.GetRequiredService<IConnection>();
        _gcRunner = ServiceProvider.GetRequiredService<IGarbageCollectorRunner>();
    }
    
    
    [Fact]
    [GithubIssue(2944)]
    public async Task DeletingModWithSharedFileDoesNotCorrupt()
    {
        // Arrange
        var pathA = FileSystem.GetKnownPath(KnownPath.CurrentDirectory).Combine("Resources").Combine("Lookup Anything 1.48.1-541-1-48-1-1739333325.zip");
        var pathB = FileSystem.GetKnownPath(KnownPath.CurrentDirectory).Combine("Resources").Combine("Lookup Anything 1.49.0-541-1-49-0-1740624009.zip");

        var libraryItemA = await _libraryService.AddLocalFile(pathA);
        var libraryItemB = await _libraryService.AddLocalFile(pathB);

        // Get the hashes of the files in the library for item B
        var hashesBBefore = LibraryArchiveFileEntry.FindByParent(_connection.Db, libraryItemB)
            .Select(x => x.AsLibraryFile());
        var dataFileBBefore = hashesBBefore.FirstOrOptional(x => x.FileName == "data.json");
        dataFileBBefore.HasValue.Should().BeTrue();
        
        var dataFileBHashBefore = dataFileBBefore.Value.Hash;
        
        // Act
        await _libraryService.RemoveLibraryItems([libraryItemA.AsLibraryFile().AsLibraryItem()], GarbageCollectorRunMode.RunSynchronously);
        
        // Assert
        // Changing A should not affect B

        var hashesBAfter = LibraryArchiveFileEntry.FindByParent(_connection.Db, libraryItemB)
            .Select(x => x.AsLibraryFile());
        
        var dataFileBAfter = hashesBAfter.FirstOrOptional(x => x.FileName == "data.json");
        dataFileBAfter.HasValue.Should().BeTrue();
        
        dataFileBAfter.Value.Hash.Should().Be(dataFileBHashBefore, "Hash should be the same after changing A");

        {
            await using var dataFileBStreamAfter = await _fileStore.GetFileStream(dataFileBAfter.Value.Hash);
            var dataFileBCheckedHashAfter = await dataFileBStreamAfter.xxHash3Async();
            dataFileBCheckedHashAfter.Should().Be(dataFileBHashBefore, "Hash should be the same after changing A");
        }
    }

    [Fact]
    public async Task Test_ArchiveValidation()
    {
        var bytes = "Hello World"u8.ToArray();
        var ms = new MemoryStream(buffer: bytes);
        var entry = new ArchivedFileEntry(new MemoryStreamFactory("", ms), Hash: Hash.Zero, Size.FromLong(ms.Length));

        // The fork logs and skips files whose hash doesn't match instead of failing the whole backup.
        var act = async () => await _fileStore.BackupFiles([entry], deduplicate: false);
        await act.Should().NotThrowAsync();

        (await _fileStore.HaveFile(Hash.Zero)).Should().BeFalse(because: "file requested to be backed up doesn't exist in the archive due to bad hash");
    }

    [Fact]
    public async Task BackupFiles_RefusesFilesLargerThanTheFreeSpace()
    {
        var hash = Hash.From(0x5EEDBAC4F11E5u);
        var bytes = "a file that claims to be 1 EiB"u8.ToArray();
        using var streamFactory = new MemoryStreamFactory("huge.archive", new MemoryStream(bytes, writable: false));
        var archivedFile = new ArchivedFileEntry(streamFactory, hash, Size.From(1UL << 60));

        var act = () => _fileStore.BackupFiles([archivedFile], deduplicate: false);

        (await act.Should().ThrowAsync<NotEnoughDiskSpaceException>()).Which.Required.Should().Be(Size.From(1UL << 60));
        (await _fileStore.HaveFile(hash)).Should().BeFalse();
    }

    [Fact]
    public void GetAvailableFreeSpace_ReadsTheDriveOfAFolder()
    {
        var folder = FileSystem.GetKnownPath(KnownPath.TempDirectory);

        var available = NxFileStore.GetAvailableFreeSpace(folder);

        available.Should().NotBeNull();
        available!.Value.Value.Should().BeGreaterThan(0);
    }
}
