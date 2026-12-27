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
    private static readonly ModUid UnknownMod = new(ModId.From(999_999_999), StardewValley);

    [Fact]
    public async Task RequirementsOfAModPage_AreTheModsItLists()
    {
        var result = await requirements.GetRequirements([MailFrameworkMod, Smapi]);

        result[MailFrameworkMod].Should().ContainSingle().Which.Should().Be(new NexusModRequirement(Smapi, "SMAPI - Stardew Modding API"));
        result[Smapi].Should().BeEmpty();
    }

    [Fact]
    public async Task PageRequirementsReplacedByFileRequirements_AreIncluded()
    {
        // The author of Generic Mod Config Menu moved to file requirements, which disabled its page-level requirement
        // on SMAPI: it still holds
        var result = await requirements.GetRequirements([GenericModConfigMenu]);

        result[GenericModConfigMenu].Select(requirement => requirement.ModPage).Should().Contain(Smapi);
    }

    [Fact]
    public async Task UnknownModPage_HasNoRequirements()
    {
        var result = await requirements.GetRequirements([UnknownMod]);

        result[UnknownMod].Should().BeEmpty();
    }
}
