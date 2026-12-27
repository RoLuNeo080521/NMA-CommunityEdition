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

### How to Resolve
1. Download **{RequiredModName}** from {RequiredModLink}
2. Add **{RequiredModName}** to the loadout

### Technical Details
The requirements come from the mod page on Nexus Mods, where the mod author lists them. They include the page-level requirements of authors who now list file requirements instead: those mostly stay true, while the file requirements can't be read yet. If **{Mod}** works without **{RequiredModName}**, you can ignore this warning.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("RequiredModName")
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

### How to Resolve
Enable **{RequiredMod}**.

### Technical Details
The requirements come from the mod page on Nexus Mods, where the mod author lists them. If **{Mod}** works without **{RequiredMod}**, you can ignore this warning.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddDataReference<LoadoutItemGroupReference>("RequiredMod")
        )
        .Finish();
}
