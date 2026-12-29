using JetBrains.Annotations;
using Mutagen.Bethesda.Plugins;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.References;
using NexusMods.Abstractions.Diagnostics.Values;
using NexusMods.Generators.Diagnostics;

namespace NexusMods.Games.CreationEngine;

internal static partial class Diagnostics
{
    private const string Source = "NexusMods.Games.CreationEngine";

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingMaster = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 1))
        .WithTitle("Missing Master")
        .WithSeverity(DiagnosticSeverity.Critical)
        .WithSummary("{PluginName} requires {MissingMasterPluginName} which is not installed")
        .WithDetails("""
The mod **{PluginName}** requires **{MissingMasterPluginName}** to function, but **{MissingMasterPluginName}** is not provided by any mods.

This means the plugin can’t find one of its required “master files.” Masters contain important data that other mods depend on—without them, the plugin is left pointing to records that don’t exist.

If you try to launch the game in this state, it won’t start. Bethesda games stop loading when a master is missing to prevent crashes, broken saves, or corrupted load orders. 
To fix this, you’ll need to install the missing master before playing.
""")
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<ModKey>("PluginName")
            .AddValue<ModKey>("MissingMasterPluginName")
        )
        .Finish();

    
    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate MissingMasterIsDisabled = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 2))
        .WithTitle("Disabled Master")
        .WithSeverity(DiagnosticSeverity.Critical)
        .WithSummary("{PluginName} requires {MissingMasterPluginName} which is installed in {MissingMasterMod} but is disabled")
        .WithDetails("""
The mod **{PluginName}** requires **{MissingMasterPluginName}** to function, but it is not provided by any enabled mods. The 
mod **{MissingMasterMod}** provides this file, but it is disabled. Enable the mod to fix this issue.

This means the plugin can’t find one of its required “master files.” Masters contain important data that other mods depend on—without them, the plugin is left pointing to records that don’t exist.

If you try to launch the game in this state, it won’t start. Bethesda games stop loading when a master is missing to prevent crashes, broken saves, or corrupted load orders. 
To fix this, you’ll need to install the missing master before playing.
""")
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<ModKey>("PluginName")
            .AddValue<ModKey>("MissingMasterPluginName")
            .AddValue<LoadoutItemGroupReference>("MissingMasterMod")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate PluginConflicts = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 3))
        .WithTitle("Plugin Conflicts")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("{ModCount} enabled mods change the same records of the game")
        .WithDetails("""
Several enabled mods have plugins with a different version of the same records, like an item, a character or a place. The game can only use one version of each record: the one of the plugin it loads last. It ignores what the other plugins change in it.

This is common, and often goes unnoticed. If one of the mods below doesn't work or look as expected, a conflict may be the reason.

### Conflicts
{Conflicts}

### How to Resolve
If you want both mods, look on their pages for a patch that makes them work together. If you don't need one of them, disable it.

You can also choose which mod wins: open the **Rules** tab of your installed mods, then **File Conflicts** and give the greater priority to the mod that should win. The **Recommended Order** button there suggests changes, with the rules of [LOOT](https://loot.github.io). The new order is used the next time you press **Play** or **Apply**. A plugin always loads after the ones it requires, whatever the priority of the mods.

To see what each mod changes in a record, use [xEdit](https://tes5edit.github.io/).

### Technical Details
Only the records with different contents are counted. The ones that a patch for the replaced mod also has aren't, even when the patch comes with another mod.

A mod can have a record that it doesn't really change. It's counted too, although nothing is lost.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddValue<int>("ModCount")
            .AddValue<string>("Conflicts")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate DamagedPlugin = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 4))
        .WithTitle("Damaged Plugin")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("The plugin {PluginName} of {Mod} is damaged")
        .WithDetails("""
The plugin **{PluginName}** of **{Mod}** can't be read: the file is empty, incomplete or damaged.

It's left out of the load order, so the mod won't work as expected. If another plugin requires this one, the game may not start.

### How to Resolve
1. In the **Library**, delete the mod and download it again. An interrupted download is a common reason.
2. Install the new download, and remove the damaged version from your installed mods if it's still there.

If the new download has the same problem, tell the author of the mod. You can disable the mod in the meantime.

If you made this plugin or changed it with another tool, save it again with that tool.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddDataReference<LoadoutItemGroupReference>("Mod")
            .AddValue<string>("PluginName")
        )
        .Finish();
}
