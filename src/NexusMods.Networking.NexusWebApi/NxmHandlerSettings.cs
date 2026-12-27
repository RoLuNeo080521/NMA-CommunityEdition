using JetBrains.Annotations;
using NexusMods.Sdk.Settings;

namespace NexusMods.Networking.NexusWebApi;

/// <summary>
/// Whether the app handles the nxm:// links of the "Mod Manager Download" buttons on Nexus Mods.
/// </summary>
/// <remarks>
/// On Windows, Vortex and Mod Organizer 2 take these links over when they start, and the app would too: there, it
/// only does so once the user turns this setting on. Elsewhere, the app always handles them and the setting isn't
/// shown.
/// </remarks>
public record NxmHandlerSettings : ISettings
{
    public bool HandleNxmLinks { get; [UsedImplicitly] set; } = true;

    public static ISettingsBuilder Configure(ISettingsBuilder settingsBuilder)
    {
        settingsBuilder.ConfigureDefault(_ => new NxmHandlerSettings { HandleNxmLinks = !OperatingSystem.IsWindows() });
        if (!OperatingSystem.IsWindows()) return settingsBuilder;

        return settingsBuilder.ConfigureProperty(
            x => x.HandleNxmLinks,
            new PropertyOptions<NxmHandlerSettings, bool>
            {
                Section = Sections.General,
                DisplayName = "Handle Nexus Mods download links",
                DescriptionFactory = _ => "Open the \"Mod Manager Download\" links of Nexus Mods with NMA Community Edition. " +
                                          "Vortex and Mod Organizer 2 take these links over when they start: leave this off if you use them.",
                RequiresRestart = true,
            },
            new BooleanContainerOptions()
        );
    }
}
