using Microsoft.Extensions.DependencyInjection;
using NexusMods.Paths;
using NexusMods.Sdk.Games;

namespace NexusMods.Backend.Tests.Games;

public class GameLocatorsServicesTests
{
    [Test]
    public async Task Test_LocatorsOfTheCurrentOS_AreCreated()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IFileSystem>(FileSystem.Shared)
            .AddGameLocators()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        var locators = provider.GetServices<IGameLocator>().ToArray();

        await Assert.That(locators).IsNotEmpty();
    }
}
