using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using NexusMods.Abstractions.GuidedInstallers;
using NexusMods.Abstractions.GuidedInstallers.ValueObjects;
using NexusMods.Abstractions.Library.Installers;
using NexusMods.Abstractions.Loadouts;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Paths;
using NexusMods.Paths.Trees.Traits;
using NexusMods.Sdk.Library;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Jobs;
using NexusMods.Sdk.Loadouts;

namespace NexusMods.Games.RedEngine.ModInstallers;

/// <summary>
/// Installs The Witcher 3 mods: the game loads each mod from a <c>Mods/modXxx/content</c> folder, and each DLC from a
/// <c>DLC/dlcXxx/content</c> folder.
/// </summary>
public class Witcher3ModInstaller : ALibraryArchiveInstaller
{
    private const string ModsFolder = "Mods";
    private const string DlcFolder = "DLC";
    private const string BinFolder = "bin";
    private const string ContentFolder = "content";

    // The folders of bin that mods add files to: plugins like asi loaders, and the xml files of menu mods
    private static readonly string[] BinSubFolders = ["x64", "x64_dx12", "config"];

    public Witcher3ModInstaller(IServiceProvider serviceProvider) :
        base(serviceProvider, serviceProvider.GetRequiredService<ILogger<Witcher3ModInstaller>>())
    {
    }

    public override async ValueTask<InstallerResult> ExecuteAsync(
        LibraryArchive.ReadOnly libraryArchive,
        LoadoutItemGroup.New loadoutGroup,
        ITransaction tx,
        Loadout.ReadOnly loadout,
        CancellationToken cancellationToken)
    {
        var tree = LibraryArchiveTreeExtensions.GetTree(libraryArchive);
        var archiveName = Path.GetFileNameWithoutExtension(libraryArchive.AsLibraryFile().FileName.ToString());
        var archiveModName = ModFolderName(new string(archiveName.Where(char.IsLetterOrDigit).ToArray()));

        var targets = tree.GetFiles()
            .Select(file => (File: file, Target: GetTargetPath(file.Item.Path.ToString().Split('/'), archiveModName)))
            .Where(row => row.Target is not null)
            .Select(row => (row.File, Target: row.Target!))
            .ToArray();
        if (targets.Length == 0) return new NotSupported(Reason: "Archive contains no Witcher 3 mod folders");

        // Archives often bundle variants of one mod as sibling folders, and the game would load all of them
        var modFolders = targets.Select(row => GetModFolder(row.Target)).OfType<string>().Distinct().ToArray();
        if (modFolders.Length > 1)
        {
            var chosen = await ChooseModFolders(archiveName, modFolders, cancellationToken);
            targets = targets.Where(row => GetModFolder(row.Target) is not { } folder || chosen.Contains(folder)).ToArray();
        }

        foreach (var (file, target) in targets)
            file.ToLoadoutFile(loadout.Id, loadoutGroup.Id, tx, new GamePath(LocationId.Game, target));

        return new Success();
    }

    /// <summary>
    /// Asks which of the archive's Mods/ folders to install, with none ticked so the user picks a variant on purpose.
    /// Several can be picked: some archives bundle mods meant to be installed together.
    /// </summary>
    private async Task<HashSet<string>> ChooseModFolders(string archiveName, string[] modFolders, CancellationToken cancellationToken)
    {
        var options = modFolders
            .Select(folder => new Option { Id = OptionId.From(Guid.NewGuid()), Type = OptionType.Available, Name = folder })
            .ToArray();
        var step = new GuidedInstallationStep
        {
            Id = StepId.From(Guid.NewGuid()),
            Name = "Choose the mod folders to install",
            Groups = [new OptionGroup { Id = GroupId.From(Guid.NewGuid()), Name = "Mod folders", Type = OptionGroupType.AtLeastOne, Options = options }],
        };

        using var guidedInstaller = ServiceProvider.GetRequiredService<IGuidedInstaller>();
        guidedInstaller.SetupInstaller(archiveName);
        try
        {
            var choice = await guidedInstaller.RequestUserChoice(step, Percent.Create(current: 1, maximum: 2), cancellationToken);
            if (!choice.IsGoToNextStep) throw new OperationCanceledException("The user cancelled the installation");

            var selected = choice.AsT2.SelectedOptions.Select(option => option.OptionId).ToHashSet();
            return options.Where(option => selected.Contains(option.Id)).Select(option => option.Name).ToHashSet();
        }
        finally
        {
            guidedInstaller.CleanupInstaller();
        }
    }

    /// <summary>
    /// The Mods/ folder a target path is in, or null for DLC and bin files.
    /// </summary>
    internal static string? GetModFolder(string target)
    {
        var parts = target.Split('/');
        return parts.Length > 2 && Is(parts[0], ModsFolder) ? parts[1] : null;
    }

    /// <summary>
    /// Returns where a file of the archive goes in the game folder, or null for files that aren't part of the mod, like
    /// a readme.
    /// </summary>
    internal static string? GetTargetPath(string[] parts, string archiveModName)
    {
        var directories = parts.Length - 1;

        // The archive already has the game's folders: Mods/, DLC/ or bin/
        for (var i = 0; i < directories; i++)
        {
            if (Is(parts[i], ModsFolder) || Is(parts[i], DlcFolder))
                return Join(Is(parts[i], ModsFolder) ? ModsFolder : DlcFolder, parts[(i + 1)..]);
            if (Is(parts[i], BinFolder) && i + 1 < directories && BinSubFolders.Any(folder => Is(parts[i + 1], folder)))
                return Join(BinFolder, parts[(i + 1)..]);
        }

        // A mod or DLC folder packed without Mods/ or DLC/: the folder that holds a content folder
        for (var i = 0; i + 1 < directories; i++)
        {
            if (!Is(parts[i + 1], ContentFolder)) continue;
            return parts[i].StartsWith("dlc", StringComparison.OrdinalIgnoreCase)
                ? Join(DlcFolder, parts[i..])
                : Join(ModsFolder, [ModFolderName(parts[i]), ..parts[(i + 1)..]]);
        }

        // A content folder alone, named after the archive
        if (directories > 0 && Is(parts[0], ContentFolder))
            return Join(ModsFolder, [archiveModName, ..parts]);

        return null;
    }

    /// <summary>
    /// The game only loads the folders of Mods/ whose name starts with "mod".
    /// </summary>
    private static string ModFolderName(string name) =>
        name.StartsWith("mod", StringComparison.OrdinalIgnoreCase) ? name : "mod" + name;

    private static bool Is(string part, string folder) => part.Equals(folder, StringComparison.OrdinalIgnoreCase);

    private static string Join(string folder, string[] parts) => string.Join('/', parts.Prepend(folder));
}
