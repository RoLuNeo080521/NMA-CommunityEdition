using FluentAssertions;
using NexusMods.Sdk.Settings;

namespace NexusMods.Networking.NexusWebApi.Tests;

public class NxmHandlerSettingsTests(ISettingsManager settingsManager)
{
    [Fact]
    public void HandlesNxmLinksByDefault_ExceptOnWindows()
    {
        // On Windows, Vortex and Mod Organizer 2 may handle these links: the user turns the setting on
        var handlesNxmLinks = settingsManager.GetDefault<NxmHandlerSettings>().HandleNxmLinks;

        if (OperatingSystem.IsWindows())
            handlesNxmLinks.Should().BeFalse();
        else
            handlesNxmLinks.Should().BeTrue();
    }
}
