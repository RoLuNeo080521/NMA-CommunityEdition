using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.Emitters;
using NexusMods.Abstractions.Diagnostics.References;
using NexusMods.Abstractions.Diagnostics.Values;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Extensions;
using NexusMods.Abstractions.NexusModsLibrary;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Abstractions.Telemetry;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// Warns when a mod from Nexus Mods requires another mod that the loadout doesn't have, or has disabled. The
/// requirements are the ones the mod page and its files list on Nexus Mods. A requirement of a mod page that its author
/// describes as recommended or optional is only suggested. The files also tell which versions they accept.
/// </summary>
/// <remarks>
/// Adapted from the mod requirements check of Vortex
/// (Nexus-Mods/Vortex, src/renderer/src/extensions/health_check/checks/modRequirementsCheck.ts).
/// </remarks>
public class MissingNexusRequirementsEmitter : ILoadoutDiagnosticEmitter
{
    // Null where the Nexus Mods API isn't registered, as in the tests of other features
    private readonly INexusModRequirements? _requirements;
    private readonly INexusFileRequirements? _fileRequirements;
    private readonly HashSet<ModId> _requirementsCheckedElsewhere;

    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="requirementsCheckedElsewhere">
    /// Mod pages of the game whose absence another emitter of the game already reports: they aren't reported twice.
    /// </param>
    public MissingNexusRequirementsEmitter(IServiceProvider serviceProvider, IEnumerable<ModId>? requirementsCheckedElsewhere = null)
    {
        _requirements = serviceProvider.GetService<INexusModRequirements>();
        _fileRequirements = serviceProvider.GetService<INexusFileRequirements>();
        _requirementsCheckedElsewhere = requirementsCheckedElsewhere?.ToHashSet() ?? [];
    }

    public async IAsyncEnumerable<Diagnostic> Diagnose(Loadout.ReadOnly loadout, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var mods = GetNexusMods(loadout);
        if (mods.Length == 0) yield break;

        // A requirement is met by any enabled mod from the required page, including one from a collection
        var enabledModPages = mods
            .Where(mod => mod.IsEnabled)
            .Select(mod => mod.ModPage.Uid)
            .ToHashSet();

        // The mods of a collection aren't checked: its curator chose what it includes
        var modsToCheck = mods
            .Where(mod => mod.IsEnabled && !mod.IsInReadOnlyCollection)
            .ToArray();
        if (modsToCheck.Length == 0) yield break;

        var fileRequirements = await GetFileRequirements(modsToCheck, cancellationToken);
        if (_fileRequirements is not null)
        {
            var diagnostics = await NexusFileRequirementsCheck.Run(_fileRequirements, loadout, mods, fileRequirements, _requirementsCheckedElsewhere, cancellationToken);
            foreach (var diagnostic in diagnostics)
                yield return diagnostic;
        }

        if (_requirements is null) yield break;

        // A mod page can list the same mod as its files, which are more precise: it isn't reported twice
        var checkedByFile = fileRequirements
            .SelectMany(tuple => tuple.Requirements
                .SelectMany(requirement => requirement.AcceptedFiles)
                .Select(file => (ModPage: tuple.Mod.ModPage.Uid, RequiredModPage: file.ModPage)))
            .ToHashSet();

        var modPagesToCheck = modsToCheck.DistinctBy(mod => mod.ModPage.Uid).ToArray();
        var requirements = await _requirements.GetRequirements(modPagesToCheck.Select(mod => mod.ModPage.Uid).ToArray(), cancellationToken);

        foreach (var mod in modPagesToCheck)
        {
            var modPage = mod.ModPage.Uid;
            if (!requirements.TryGetValue(modPage, out var modRequirements)) continue;

            // A page can list the same mod several times, with different notes: the strictest one counts
            var requirementsByPage = modRequirements
                .Select(requirement => (Requirement: requirement, Importance: NexusRequirementNote.GetImportance(requirement.Note)))
                .OrderBy(tuple => tuple.Importance)
                .DistinctBy(tuple => tuple.Requirement.ModPage);

            foreach (var (requirement, importance) in requirementsByPage)
            {
                // A loadout only holds mods of its game: a requirement from another game, or a tool of the site,
                // can't be checked
                if (!requirement.ModPage.GameId.Equals(modPage.GameId)) continue;
                if (requirement.ModPage.Equals(modPage)) continue;
                if (_requirementsCheckedElsewhere.Contains(requirement.ModPage.ModId)) continue;
                if (enabledModPages.Contains(requirement.ModPage)) continue;
                if (checkedByFile.Contains((modPage, requirement.ModPage))) continue;

                var modReference = mod.Group.ToReference(loadout);
                var note = NexusRequirementNote.ToMarkdown(requirement.Note);

                var disabledRequirement = mods.FirstOrDefault(other => other.ModPage.Uid.Equals(requirement.ModPage));
                if (disabledRequirement is not null)
                {
                    var requiredMod = disabledRequirement.Group.ToReference(loadout);
                    yield return importance switch
                    {
                        NexusRequirementImportance.Recommended => Diagnostics.CreateDisabledRecommendedNexusRequirement(modReference, requiredMod, note),
                        NexusRequirementImportance.Optional => Diagnostics.CreateDisabledOptionalNexusRequirement(modReference, requiredMod, note),
                        _ => Diagnostics.CreateDisabledNexusRequirement(modReference, requiredMod, note),
                    };
                    continue;
                }

                var link = new NamedLink("Nexus Mods", NexusModsUrlBuilder.GetModUri(mod.ModPage.GameDomain, requirement.ModPage.ModId, campaign: NexusModsUrlBuilder.CampaignDiagnostics));
                yield return importance switch
                {
                    NexusRequirementImportance.Recommended => Diagnostics.CreateMissingRecommendedNexusRequirement(modReference, requirement.Name, note, link),
                    NexusRequirementImportance.Optional => Diagnostics.CreateMissingOptionalNexusRequirement(modReference, requirement.Name, note, link),
                    _ => Diagnostics.CreateMissingNexusRequirement(modReference, requirement.Name, note, link),
                };
            }
        }
    }

    /// <summary>
    /// The requirements of the files of the mods, one mod per file. The files without any are left out.
    /// </summary>
    private async ValueTask<(NexusMod Mod, NexusFileRequirement[] Requirements)[]> GetFileRequirements(NexusMod[] modsToCheck, CancellationToken cancellationToken)
    {
        if (_fileRequirements is null) return [];

        var mods = modsToCheck.DistinctBy(mod => mod.File.Uid).ToArray();
        var requirements = await _fileRequirements.GetRequirements(mods.Select(mod => mod.File.Uid).ToArray(), cancellationToken);

        return mods
            .Select(mod => (Mod: mod, Requirements: requirements.GetValueOrDefault(mod.File.Uid, [])))
            .Where(tuple => tuple.Requirements.Length > 0)
            .ToArray();
    }

    /// <summary>
    /// The mods of the loadout that come from Nexus Mods, enabled or not, in the order they were added.
    /// </summary>
    private static NexusMod[] GetNexusMods(Loadout.ReadOnly loadout)
    {
        return LoadoutItem.FindByLoadout(loadout.Db, loadout)
            .OfTypeLoadoutItemGroup()
            .OfTypeLibraryLinkedLoadoutItem()
            .Select(linkedItem => linkedItem.LibraryItem.TryGetAsNexusModsLibraryItem(out var nexusModsLibraryItem)
                ? new NexusMod(
                    linkedItem.AsLoadoutItemGroup(),
                    nexusModsLibraryItem.ModPageMetadata,
                    nexusModsLibraryItem.FileMetadata,
                    IsEnabled: linkedItem.AsLoadoutItemGroup().AsLoadoutItem().IsEnabled(),
                    IsInReadOnlyCollection: IsInReadOnlyCollection(linkedItem.AsLoadoutItemGroup().AsLoadoutItem()))
                : null)
            .OfType<NexusMod>()
            .OrderBy(mod => mod.Group.Id)
            .ToArray();
    }

    /// <summary>
    /// Whether the nearest collection of the item is read-only, like a collection installed from Nexus Mods.
    /// </summary>
    private static bool IsInReadOnlyCollection(LoadoutItem.ReadOnly item)
    {
        foreach (var parent in item.GetThisAndParents())
        {
            if (parent.TryGetAsLoadoutItemGroup(out var group) && group.TryGetAsCollectionGroup(out var collectionGroup))
                return collectionGroup.IsReadOnly;
        }

        return false;
    }
}
