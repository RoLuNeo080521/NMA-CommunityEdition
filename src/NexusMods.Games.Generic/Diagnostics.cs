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
}
