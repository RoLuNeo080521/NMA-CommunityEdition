using JetBrains.Annotations;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Generators.Diagnostics;

namespace NexusMods.Games.RedEngine.Witcher3;

public static partial class Diagnostics
{
    public const string Source = "NexusMods.Games.RedEngine.Witcher3";

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate ScriptConflicts = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 1))
        .WithTitle("Script Conflicts")
        .WithSeverity(DiagnosticSeverity.Warning)
        .WithSummary("{ModCount} enabled mods change the same scripts of the game")
        .WithDetails("""
Several enabled mods have a different version of the same scripts of the game. The game can only use one version of each script, so it ignores what the other mods change in it. It may also show script errors instead of starting.

### Conflicts
{Conflicts}

### How to Resolve
Merge the scripts with [Script Merger](https://www.nexusmods.com/witcher3/mods/8405):
1. Apply your mods, so that they are in the game folder.
2. Run Script Merger, and merge the scripts it lists.
3. Close Script Merger and press **Play** (or **Apply**). **External Changes** then has the merged scripts, and this warning goes away.

Merge again when you install, update or remove one of these mods. If you don't need one of them, you can also disable it.

If the mods that replace scripts are patches made for the others, there is nothing to do.

### Technical Details
The game loads the folders of `Mods` in alphabetical order, and uses the first version of a script it finds in their `content/scripts` folders. A `mods.settings` file in the documents of the game can change this order, but the app doesn't read it.

The scripts in the `mod0000_MergedFiles` folder, where Script Merger puts its files, are already merged and aren't listed.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddValue<int>("ModCount")
            .AddValue<string>("Conflicts")
        )
        .Finish();

    [DiagnosticTemplate]
    [UsedImplicitly]
    internal static IDiagnosticTemplate BundleConflicts = DiagnosticTemplateBuilder
        .Start()
        .WithId(new DiagnosticId(Source, number: 2))
        .WithTitle("Bundle Conflicts")
        .WithSeverity(DiagnosticSeverity.Suggestion)
        .WithSummary("{ModCount} enabled mods change the same meshes, textures or other files of the game")
        .WithDetails("""
Several enabled mods have a different version of the same files of the game, like a mesh or a texture, inside their `.bundle` files. The game can only use one version of each file: the one of the mod it loads first.

This is often intended, as with a patch for another mod, and then there is nothing to do. If one of the mods below doesn't work or look as expected, a conflict may be the reason.

### Conflicts
{Conflicts}

### How to Resolve
If you don't need one of the two mods, disable it. If you want both, look on their pages for a patch or for an optional file that makes them work together. [Script Merger](https://www.nexusmods.com/witcher3/mods/8405) can also merge the text files of the bundles, like the `.xml` ones.

The app can't change which mod wins: it depends on the names of their folders, which are up to the authors of the mods.

### Technical Details
The game loads the folders of `Mods` in alphabetical order. A `mods.settings` file in the documents of the game can change this order, but the app doesn't read it.

Only the files with different contents are counted. The files in the `mod0000_MergedFiles` folder, where Script Merger puts its files, are already merged and aren't listed.
"""
        )
        .WithMessageData(messageBuilder => messageBuilder
            .AddValue<int>("ModCount")
            .AddValue<string>("Conflicts")
        )
        .Finish();
}
