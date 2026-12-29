using Microsoft.Extensions.DependencyInjection;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using NexusMods.Games.TestFramework;
using NexusMods.HyperDuck;
using NexusMods.Paths;
using NexusMods.StandardGameLocators.TestHelpers;
using Xunit.Abstractions;

namespace NexusMods.Games.CreationEngine.Tests.SkyrimSE;

/// <summary>
/// Base class for the tests that need plugins of Skyrim.
/// </summary>
public abstract class ASkyrimPluginTest<TTest>(ITestOutputHelper helper) : AIsolatedGameTest<TTest, CreationEngine.SkyrimSE.SkyrimSE>(helper), IDisposable
{
    // The game has files in the folder of the user, which the tests don't touch
    private readonly AbsolutePath _userFolder = Paths.FileSystem.Shared.GetKnownPath(KnownPath.TempDirectory).Combine($"skyrim-tests-{Guid.NewGuid():N}");

    protected override IServiceCollection AddServices(IServiceCollection services)
    {
        return base.AddServices(services)
            .AddCreationEngine()
            .AddAdapters()
            .AddUniversalGameLocator<CreationEngine.SkyrimSE.SkyrimSE>(new Version("1.6.1"), knownPaths: new Dictionary<KnownPath, AbsolutePath>
            {
                [KnownPath.LocalApplicationDataDirectory] = _userFolder.Combine("AppData/Local"),
                [KnownPath.MyDocumentsDirectory] = _userFolder.Combine("Documents"),
                [KnownPath.MyGamesDirectory] = _userFolder.Combine("Documents/My Games"),
            });
    }

    public void Dispose()
    {
        if (_userFolder.DirectoryExists()) _userFolder.DeleteDirectory(recursive: true);
    }

    protected static byte[] CreatePlugin(string name, params string[] masters)
        => CreatePlugin(name, masters, _ => { });

    protected static byte[] CreatePlugin(string name, string[] masters, Action<SkyrimMod> addRecords)
    {
        var plugin = new SkyrimMod(ModKey.FromFileName(name), SkyrimRelease.SkyrimSE);
        plugin.ModHeader.MasterReferences.AddRange(masters.Select(master => new MasterReference { Master = ModKey.FromFileName(master) }));
        addRecords(plugin);

        var stream = new MemoryStream();
        plugin.WriteToBinary(stream, new BinaryWriteParameters
        {
            MastersListContent = MastersListContentOption.NoCheck,
            MastersListOrdering = new MastersListOrderingEnumOption { Option = MastersListOrderingOption.NoCheck },
            ModKey = ModKeyOption.NoCheck,
        });
        return stream.ToArray();
    }
}
