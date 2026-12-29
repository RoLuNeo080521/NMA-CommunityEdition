using JetBrains.Annotations;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.References;
using NexusMods.Abstractions.Diagnostics.Values;
using NexusMods.Generators.Diagnostics;

namespace NexusMods.Games.Generic;

internal static partial class Diagnostics
{
    private const string Source = "NexusMods.Games.Generic";

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 1))
        .WithTitle("Missing Requirement")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("'{Mod}' requires '{RequiredModName}', which isn't installed")
        .WithDetails("""
The Nexus Mods page of **{Mod}** lists **{RequiredModName}** as a requirement, but no mod from the page of **{RequiredModName}** is in the loadout. **{Mod}** may not work without it.

{Note}

### How to Resolve
1. Download **{RequiredModName}** from {RequiredModLink}
2. Add **{RequiredModName}** to the loadout

### Technical Details
The requirements come from the mod page on Nexus Mods, where the mod author lists them. Nexus Mods doesn't tell which ones are optional: a requirement counts as required unless the note of the author says otherwise. If **{Mod}** works without **{RequiredModName}**, you can ignore this warning.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("RequiredModName")
            .AddValue<string>("Note")
            .AddValue<NamedLink>("RequiredModLink")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate DisabledNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 2))
        .WithTitle("Disabled Requirement")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("'{Mod}' requires '{RequiredMod}', which is disabled")
        .WithDetails("""
The Nexus Mods page of **{Mod}** lists **{RequiredMod}** as a requirement, but **{RequiredMod}** is disabled in the loadout. **{Mod}** may not work without it.

{Note}

### How to Resolve
Enable **{RequiredMod}**.

### Technical Details
The requirements come from the mod page on Nexus Mods, where the mod author lists them. Nexus Mods doesn't tell which ones are optional: a requirement counts as required unless the note of the author says otherwise. If **{Mod}** works without **{RequiredMod}**, you can ignore this warning.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
            .AddValue<string>("Note")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingRecommendedNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 3))
        .WithTitle("Recommended Mod Missing")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("'{Mod}' recommends '{RequiredModName}', which isn't installed")
        .WithDetails("""
The author of **{Mod}** recommends **{RequiredModName}**, but no mod from the page of **{RequiredModName}** is in the loadout. **{Mod}** should work without it.

{Note}

### How to Add It
1. Download **{RequiredModName}** from {RequiredModLink}
2. Add **{RequiredModName}** to the loadout

### Technical Details
Nexus Mods doesn't tell required, recommended and optional requirements apart: this one counts as recommended because of the note of the author. If the note says otherwise, follow the note.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("RequiredModName")
            .AddValue<string>("Note")
            .AddValue<NamedLink>("RequiredModLink")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingOptionalNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 4))
        .WithTitle("Optional Mod Missing")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("'{Mod}' has an optional requirement, '{RequiredModName}', which isn't installed")
        .WithDetails("""
**{RequiredModName}** is an optional requirement of **{Mod}**, or is only needed for some of its features. No mod from the page of **{RequiredModName}** is in the loadout.

{Note}

### How to Add It
1. Download **{RequiredModName}** from {RequiredModLink}
2. Add **{RequiredModName}** to the loadout

### Technical Details
Nexus Mods doesn't tell required, recommended and optional requirements apart: this one counts as optional because of the note of the author. If the note says otherwise, follow the note.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("RequiredModName")
            .AddValue<string>("Note")
            .AddValue<NamedLink>("RequiredModLink")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate DisabledRecommendedNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 5))
        .WithTitle("Recommended Mod Disabled")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("'{Mod}' recommends '{RequiredMod}', which is disabled")
        .WithDetails("""
The author of **{Mod}** recommends **{RequiredMod}**, but **{RequiredMod}** is disabled in the loadout. **{Mod}** should work without it.

{Note}

### How to Use It
Enable **{RequiredMod}**.

### Technical Details
Nexus Mods doesn't tell required, recommended and optional requirements apart: this one counts as recommended because of the note of the author. If the note says otherwise, follow the note.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
            .AddValue<string>("Note")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate DisabledOptionalNexusRequirementTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 6))
        .WithTitle("Optional Mod Disabled")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("'{Mod}' has an optional requirement, '{RequiredMod}', which is disabled")
        .WithDetails("""
**{RequiredMod}** is an optional requirement of **{Mod}**, or is only needed for some of its features. **{RequiredMod}** is disabled in the loadout.

{Note}

### How to Use It
Enable **{RequiredMod}**.

### Technical Details
Nexus Mods doesn't tell required, recommended and optional requirements apart: this one counts as optional because of the note of the author. If the note says otherwise, follow the note.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
            .AddValue<string>("Note")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate FileConflictsTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 7))
        .WithTitle("File Conflicts")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("{ModCount} enabled mods change the same files")
        .WithDetails("""
Several enabled mods provide a different version of the same files. The game can only use one version of each file: the one of the mod that wins the conflict.

This is often intended, as with a patch or a texture replacer, and then there is nothing to do. If one of the mods below doesn't work as expected, a conflict may be the reason.

### Conflicts
{Conflicts}

### How to Resolve
To choose which mod wins, open the **Rules** tab of your installed mods, then **File Conflicts**. The page lists the files of each conflict, and lets you move a mod so that it wins or loses. Its **Recommended Order** button suggests which mods should win, with the reasons. If you don't need one of the two mods, disable it.

### Technical Details
Only the files with different contents are counted. Mods that change the same thing in the game without sharing a file aren't detected.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddValue<int>("ModCount")
            .AddValue<string>("Conflicts")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingRequiredFileTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 8))
        .WithTitle("Missing Required File")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("'{Mod}' requires {RequiredMods}, which isn't installed")
        .WithDetails("""
On Nexus Mods, the file of **{Mod}** requires another file that isn't in the loadout. **{Mod}** may not work without it.

### How to Resolve
Download the file below and add it to the loadout. If there are several, only one of them is needed: choose the one for your version of the game.

{RequiredFiles}

### Technical Details
The mod author lists the required files on Nexus Mods, with the versions that work.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("RequiredMods")
            .AddValue<string>("RequiredFiles")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate DisabledRequiredFileTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 9))
        .WithTitle("Disabled Required File")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("'{Mod}' requires '{RequiredMod}', which is disabled")
        .WithDetails("""
On Nexus Mods, the file of **{Mod}** requires **{RequiredMod}**, but **{RequiredMod}** is disabled in the loadout. **{Mod}** may not work without it.

### How to Resolve
Enable **{RequiredMod}**. If another version of it is enabled, disable that one.

### Technical Details
The mod author lists the required files on Nexus Mods, with the versions that work.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate RefusedVersionOfRequiredFileTemplate = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 10))
        .WithTitle("Wrong Version of a Required File")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("'{Mod}' requires another version of '{RequiredMod}'")
        .WithDetails("""
On Nexus Mods, the file of **{Mod}** doesn't accept the version of **{RequiredMod}** that is in the loadout, {InstalledVersion}. **{Mod}** may not work with it.

### How to Resolve
1. Download {AcceptedFile}: it's the newest one that **{Mod}** accepts
2. Add it to the loadout, in place of the version that you have

### Technical Details
The mod author lists the required files on Nexus Mods, with the versions that work. If **{RequiredMod}** is newer than what **{Mod}** accepts, there may also be an update of **{Mod}**.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
            .AddValue<string>("InstalledVersion")
            .AddValue<string>("AcceptedFile")
        )
        .Finish();
}
