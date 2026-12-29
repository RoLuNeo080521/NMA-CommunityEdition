using FluentAssertions;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi.Tests;

[Trait("RequiresNetworking", "True")]
public class NexusFileCategoriesTests(INexusFileCategories categories)
{
    [Fact]
    public async Task Files_HaveTheSectionOfTheirModPage()
    {
        // From https://www.nexusmods.com/skyrimspecialedition/mods/152, which hasn't changed since 2018
        var (oldVersion, main, patch, unknown) = (File(440), File(1544), File(4314), File(uint.MaxValue - 1));

        var result = await categories.GetCategories([oldVersion, main, patch, unknown, main]);

        result.Should().BeEquivalentTo(new Dictionary<FileUid, NexusFileCategory>
        {
            [oldVersion] = NexusFileCategory.Old,
            [main] = NexusFileCategory.Main,
            [patch] = NexusFileCategory.Optional,
        });
        return;

        static FileUid File(uint fileId) => new(FileId.From(fileId), NexusModsGameId.From(1704));
    }
}
