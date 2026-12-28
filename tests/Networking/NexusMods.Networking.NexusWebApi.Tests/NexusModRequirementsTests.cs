using FluentAssertions;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Networking.NexusWebApi.Tests;

[Trait("RequiresNetworking", "True")]
public class NexusModRequirementsTests(INexusModRequirements requirements)
{
    private static readonly NexusModsGameId StardewValley = NexusModsGameId.From(1303);
    private static readonly ModUid Smapi = new(ModId.From(2400), StardewValley);
    private static readonly ModUid MailFrameworkMod = new(ModId.From(1536), StardewValley);
    private static readonly ModUid GenericModConfigMenu = new(ModId.From(5098), StardewValley);
    private static readonly ModUid NethersFollowerFramework = new(ModId.From(55653), NexusModsGameId.From(1704));
    private static readonly ModUid UnknownMod = new(ModId.From(999_999_999), StardewValley);

    [Fact]
    public async Task RequirementsOfAModPage_AreTheModsItLists()
    {
        var result = await requirements.GetRequirements([MailFrameworkMod, Smapi]);

        var requirement = result[MailFrameworkMod].Should().ContainSingle().Which;
        requirement.ModPage.Should().Be(Smapi);
        requirement.Name.Should().Be("SMAPI - Stardew Modding API");
        result[Smapi].Should().BeEmpty();
    }

    [Fact]
    public async Task PageRequirementsReplacedByFileRequirements_AreNotIncluded()
    {
        // The author of Generic Mod Config Menu moved to file requirements: the mod page doesn't show the old
        // requirement on SMAPI anymore, but the API still returns it by default
        var result = await requirements.GetRequirements([GenericModConfigMenu]);

        result[GenericModConfigMenu].Should().BeEmpty();
    }

    [Fact]
    public async Task Notes_AreIncluded()
    {
        var result = await requirements.GetRequirements([NethersFollowerFramework]);

        result[NethersFollowerFramework].Should().Contain(requirement => requirement.Note.Contains("recommended", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UnknownModPage_HasNoRequirements()
    {
        var result = await requirements.GetRequirements([UnknownMod]);

        result[UnknownMod].Should().BeEmpty();
    }
}
