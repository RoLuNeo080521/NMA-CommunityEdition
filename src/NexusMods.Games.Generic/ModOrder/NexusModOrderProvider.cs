using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Games.Generic.Emitters;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Games.Generic.ModOrder;

/// <summary>
/// The order that Nexus Mods tells: a mod, like a patch, wins over the ones it requires, and the optional files of a mod
/// page win over the main one.
/// </summary>
internal sealed class NexusModOrderProvider(IServiceProvider serviceProvider) : IModOrderProvider
{
    // Null where the Nexus Mods API isn't registered, as in the tests of other features
    private readonly INexusModRequirements? _requirements = serviceProvider.GetService<INexusModRequirements>();
    private readonly INexusFileRequirements? _fileRequirements = serviceProvider.GetService<INexusFileRequirements>();
    private readonly INexusFileCategories? _categories = serviceProvider.GetService<INexusFileCategories>();

    public async Task<ModOrderInfo> GetInfo(Loadout.ReadOnly loadout, IReadOnlyDictionary<GamePath, SyncNode> syncTree, CancellationToken cancellationToken)
    {
        var mods = NexusMod.FindByLoadout(loadout).Where(mod => mod.IsEnabled).ToArray();
        if (mods.Length < 2) return ModOrderInfo.Empty;

        var warnings = new List<string>();
        var requirements = await GetRequirementRules(mods, warnings, cancellationToken);
        var fileRequirements = await GetFileRequirementRules(mods, cancellationToken);
        var optionalFiles = await GetOptionalFileRules(mods, warnings, cancellationToken);

        return new ModOrderInfo(Conflicts: [], Rules: [..requirements, ..fileRequirements, ..optionalFiles], warnings);
    }

    private async ValueTask<IEnumerable<ModOrderRule>> GetRequirementRules(NexusMod[] mods, List<string> warnings, CancellationToken cancellationToken)
    {
        if (_requirements is null) return [];

        // The health check already fetched the ones of these mods
        var modsToCheck = mods.Where(mod => !mod.IsInReadOnlyCollection).ToArray();
        var modPages = modsToCheck.Select(mod => mod.ModPage.Uid).Distinct().ToArray();
        var requirements = await _requirements.GetRequirements(modPages, cancellationToken);
        if (requirements.Count < modPages.Length) warnings.Add("The requirements of some mods couldn't be downloaded from Nexus Mods.");

        var modsByPage = mods.ToLookup(mod => mod.ModPage.Uid);
        return modsToCheck.SelectMany(mod => requirements.GetValueOrDefault(mod.ModPage.Uid, [])
            .SelectMany(requirement => modsByPage[requirement.ModPage])
            .Where(requiredMod => !requiredMod.ModPage.Uid.Equals(mod.ModPage.Uid))
            .Select(requiredMod => CreateRequirementRule(mod, requiredMod))
        );
    }

    private async ValueTask<IEnumerable<ModOrderRule>> GetFileRequirementRules(NexusMod[] mods, CancellationToken cancellationToken)
    {
        if (_fileRequirements is null) return [];

        var modsToCheck = mods.Where(mod => !mod.IsInReadOnlyCollection).ToArray();
        var requirements = await _fileRequirements.GetRequirements(modsToCheck.Select(mod => mod.File.Uid).Distinct().ToArray(), cancellationToken);

        var modsByFile = mods.ToLookup(mod => mod.File.Uid);
        var modsByPage = mods.ToLookup(mod => mod.ModPage.Uid);
        return modsToCheck.SelectMany(mod => requirements.GetValueOrDefault(mod.File.Uid, [])
            .SelectMany(requirement => requirement.AcceptedFiles)
            // Another version of a file from the same page is still what the mod requires
            .SelectMany(file => file.ModPage.Equals(mod.ModPage.Uid) ? modsByFile[file.File] : modsByPage[file.ModPage])
            .Where(requiredMod => requiredMod.Group.Id != mod.Group.Id)
            .Select(requiredMod => CreateRequirementRule(mod, requiredMod))
        );
    }

    private static ModOrderRule CreateRequirementRule(NexusMod mod, NexusMod requiredMod)
        => new(mod.Group.LoadoutItemGroupId, requiredMod.Group.LoadoutItemGroupId, ModOrderReason.Requirement, $"{GetName(mod)} requires {GetName(requiredMod)}.");

    private async ValueTask<IEnumerable<ModOrderRule>> GetOptionalFileRules(NexusMod[] mods, List<string> warnings, CancellationToken cancellationToken)
    {
        if (_categories is null) return [];

        var modsByPage = mods
            .GroupBy(mod => mod.ModPage.Uid)
            .Where(page => page.DistinctBy(mod => mod.File.Uid).Count() > 1)
            .ToArray();
        if (modsByPage.Length == 0) return [];

        var files = modsByPage.SelectMany(page => page).Select(mod => mod.File.Uid).Distinct().ToArray();
        var categories = await _categories.GetCategories(files, cancellationToken);
        if (categories.Count == 0) warnings.Add("The kinds of some files couldn't be downloaded from Nexus Mods.");

        return modsByPage.SelectMany(page => page
            .Where(mod => IsMain(mod.File.Uid))
            .SelectMany(main => page
                .Select(mod => (Mod: mod, Description: Describe(mod.File.Uid)))
                .Where(row => row.Description is not null)
                .Select(row => new ModOrderRule(
                    row.Mod.Group.LoadoutItemGroupId,
                    main.Group.LoadoutItemGroupId,
                    ModOrderReason.SameModPage,
                    $"{GetName(row.Mod)} is {row.Description} from the mod page of {GetName(main)}."
                ))
            )
        );

        bool IsMain(FileUid file) => categories.TryGetValue(file, out var category) && category == NexusFileCategory.Main;

        string? Describe(FileUid file) => categories.GetValueOrDefault(file) switch
        {
            NexusFileCategory.Update => "an update",
            NexusFileCategory.Optional => "an optional file",
            NexusFileCategory.Miscellaneous => "a miscellaneous file",
            _ => null,
        };
    }

    private static string GetName(NexusMod mod) => mod.Group.AsLoadoutItem().Name;
}
