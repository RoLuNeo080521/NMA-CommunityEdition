using System.Diagnostics.CodeAnalysis;
using NexusMods.Abstractions.Diagnostics;
using NexusMods.Abstractions.Diagnostics.References;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.NexusWebApi;
using NexusMods.Abstractions.Telemetry;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// Checks the requirements that the files of the mods list on Nexus Mods.
/// </summary>
/// <remarks>
/// <para>
/// Adapted from the file requirements check of Vortex
/// (Nexus-Mods/Vortex, packages/file-dependency-resolver/src/checkFileLevelRequirements.ts).
/// </para>
/// <para>
/// Unlike in Vortex, another file from the page of a required file meets the requirement. Authors often upload a new
/// version as a separate file, instead of a version of the old one: the requirements of other mods still name the old
/// file then, and the newest version would count as missing.
/// </para>
/// </remarks>
internal static class NexusFileRequirementsCheck
{
    /// <param name="service">Gives the names of the files and mods to report.</param>
    /// <param name="loadout">The loadout.</param>
    /// <param name="mods">All the mods of the loadout that come from Nexus Mods.</param>
    /// <param name="requirements">The requirements of the files to check.</param>
    /// <param name="requirementsCheckedElsewhere">Mod pages whose absence is already reported.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<IReadOnlyList<Diagnostic>> Run(
        INexusFileRequirements service,
        Loadout.ReadOnly loadout,
        IReadOnlyCollection<NexusMod> mods,
        IReadOnlyCollection<(NexusMod Mod, NexusFileRequirement[] Requirements)> requirements,
        IReadOnlySet<ModId> requirementsCheckedElsewhere,
        CancellationToken cancellationToken)
    {
        var toCheck = GetRequirementsToCheck(mods, requirements);
        if (toCheck.Count == 0) return [];

        var requiredPages = toCheck
            .SelectMany(tuple => tuple.Requirement.AcceptedFiles)
            .Select(file => file.ModPage)
            .ToHashSet();

        var filesToDescribe = mods
            .Where(mod => requiredPages.Contains(mod.ModPage.Uid))
            .Select(mod => mod.File.Uid)
            .Concat(toCheck.SelectMany(tuple => GetNewestFiles(tuple.Requirement.AcceptedFiles)).Select(file => file.File))
            .ToHashSet();

        var fileDetails = await service.GetFileDetails(filesToDescribe, cancellationToken);
        var modNames = await service.GetModNames(requiredPages, cancellationToken);

        return toCheck
            .Select(tuple => Check(tuple.Mod, tuple.Requirement))
            .OfType<Diagnostic>()
            .ToArray();

        Diagnostic? Check(NexusMod mod, NexusFileRequirement requirement)
        {
            var modReference = mod.Group.ToReference(loadout);
            var acceptedFiles = requirement.AcceptedFiles.Select(file => file.File).ToHashSet();
            var acceptedPages = requirement.AcceptedFiles.Select(file => file.ModPage).ToHashSet();
            var acceptedUpdateGroups = requirement.AcceptedFiles.Select(file => file.UpdateGroup).ToHashSet();

            var modsFromAcceptedPages = mods
                .Where(other => acceptedPages.Contains(other.ModPage.Uid) && !other.File.Uid.Equals(mod.File.Uid))
                .ToArray();

            if (modsFromAcceptedPages.Any(other => other.IsEnabled && !IsRefusedVersion(other))) return null;

            var isCheckedElsewhere = acceptedPages.Any(page => requirementsCheckedElsewhere.Contains(page.ModId));
            var enabledRefusedVersion = modsFromAcceptedPages.FirstOrDefault(other => other.IsEnabled);

            // Another file of the page only counts if the accepted ones were replaced: it may be a mere optional file
            var pagesWithCurrentFile = requirement.AcceptedFiles
                .Where(file => file.Availability is NexusFileAvailability.Current)
                .Select(file => file.ModPage)
                .ToHashSet();
            var disabledMods = modsFromAcceptedPages.Where(other => !other.IsEnabled).ToArray();
            var disabledMod = disabledMods.FirstOrDefault(other => acceptedFiles.Contains(other.File.Uid))
                ?? disabledMods.FirstOrDefault(other => !pagesWithCurrentFile.Contains(other.ModPage.Uid) && !IsRefusedVersion(other));

            if (disabledMod is not null)
            {
                if (isCheckedElsewhere && enabledRefusedVersion is null) return null;
                return Diagnostics.CreateDisabledRequiredFile(modReference, disabledMod.Group.ToReference(loadout));
            }

            if (enabledRefusedVersion is not null)
            {
                var updateGroup = fileDetails[enabledRefusedVersion.File.Uid].UpdateGroup;
                var newestAcceptedFile = GetNewestFiles(requirement.AcceptedFiles).FirstOrDefault(file => file.UpdateGroup == updateGroup);
                if (newestAcceptedFile is null || !TryGetFileLink(newestAcceptedFile, mod, out var link)) return null;

                return Diagnostics.CreateRefusedVersionOfRequiredFile(
                    modReference,
                    enabledRefusedVersion.Group.ToReference(loadout),
                    InstalledVersion: MarkdownText.Escape(enabledRefusedVersion.File.Version),
                    AcceptedFile: link
                );
            }

            if (isCheckedElsewhere) return null;

            var filesToSuggest = GetFilesToSuggest(requirement);
            var names = filesToSuggest
                .Select(file => modNames.GetValueOrDefault(file.ModPage))
                .OfType<string>()
                .Distinct()
                .Select(name => $"'{name}'")
                .ToArray();
            if (names.Length == 0) return null;

            return Diagnostics.CreateMissingRequiredFile(
                modReference,
                RequiredMods: string.Join(" or ", names),
                RequiredFiles: string.Join('\n', filesToSuggest.Select(file => ToListItem(file, mod)).OfType<string>().Distinct())
            );

            // Another version of an accepted file. Without the details of the file, for instance because it was removed
            // from Nexus Mods, nothing tells that it's refused.
            bool IsRefusedVersion(NexusMod other) =>
                !acceptedFiles.Contains(other.File.Uid) &&
                fileDetails.TryGetValue(other.File.Uid, out var details) &&
                acceptedUpdateGroups.Contains(details.UpdateGroup);
        }

        string? ToListItem(NexusAcceptedFile file, NexusMod mod)
        {
            if (!modNames.TryGetValue(file.ModPage, out var modName)) return null;
            var escapedModName = MarkdownText.Escape(modName);

            // The author of the required mod replaced this file: the page has a newer one
            if (file.Availability is not NexusFileAvailability.Current || !TryGetFileLink(file, mod, out var link))
            {
                var pageUri = NexusModsUrlBuilder.GetModUri(mod.ModPage.GameDomain, file.ModPage.ModId, campaign: NexusModsUrlBuilder.CampaignDiagnostics);
                return $"- **{escapedModName}**: a current file from [the mod page]({pageUri})";
            }

            return $"- **{escapedModName}**: {link}";
        }

        bool TryGetFileLink(NexusAcceptedFile file, NexusMod mod, [NotNullWhen(true)] out string? link)
        {
            link = null;
            if (!fileDetails.TryGetValue(file.File, out var details)) return false;

            var uri = NexusModsUrlBuilder.GetFileDownloadUri(mod.ModPage.GameDomain, file.ModPage.ModId, file.File.FileId, useNxmLink: true, campaign: NexusModsUrlBuilder.CampaignDiagnostics);
            link = $"[{MarkdownText.Escape(details.Name)}]({uri}), version {MarkdownText.Escape(details.Version)}";
            return true;
        }
    }

    /// <summary>
    /// The requirements that no enabled mod meets with one of the accepted files.
    /// </summary>
    private static List<(NexusMod Mod, NexusFileRequirement Requirement)> GetRequirementsToCheck(
        IReadOnlyCollection<NexusMod> mods,
        IReadOnlyCollection<(NexusMod Mod, NexusFileRequirement[] Requirements)> requirements)
    {
        var enabledFiles = mods.Where(mod => mod.IsEnabled).Select(mod => mod.File.Uid).ToHashSet();

        // The files of a mod page often have the same requirements: they're reported once
        var seen = new HashSet<(ModUid ModPage, string UpdateGroups)>();
        var result = new List<(NexusMod, NexusFileRequirement)>();

        foreach (var (mod, modRequirements) in requirements)
        {
            foreach (var requirement in modRequirements)
            {
                if (requirement.AcceptedFiles.Any(file => enabledFiles.Contains(file.File))) continue;

                // A loadout only holds mods of its game: a file from another game, or a tool of the site, can't be checked
                if (requirement.AcceptedFiles.Any(file => !file.ModPage.GameId.Equals(mod.ModPage.Uid.GameId))) continue;

                var updateGroups = string.Join(',', requirement.AcceptedFiles.Select(file => file.UpdateGroup).Distinct().Order(StringComparer.Ordinal));
                if (!seen.Add((mod.ModPage.Uid, updateGroups))) continue;

                result.Add((mod, requirement));
            }
        }

        return result;
    }

    /// <summary>
    /// The files to download to meet the requirement: the newest one of each update group, or a single one per mod page
    /// if the page only has old ones left.
    /// </summary>
    private static NexusAcceptedFile[] GetFilesToSuggest(NexusFileRequirement requirement)
    {
        return requirement.AcceptedFiles
            .GroupBy(file => file.ModPage)
            .SelectMany(pageFiles =>
            {
                var newestFiles = GetNewestFiles(pageFiles);
                var currentFiles = newestFiles.Where(file => file.Availability is NexusFileAvailability.Current).ToArray();
                return currentFiles.Length > 0 ? currentFiles : newestFiles.Take(1);
            })
            .ToArray();
    }

    /// <summary>
    /// The newest file of each update group, without the ones that can't be downloaded.
    /// </summary>
    private static NexusAcceptedFile[] GetNewestFiles(IEnumerable<NexusAcceptedFile> files)
    {
        return files
            .Where(file => file.Availability is not NexusFileAvailability.Unavailable)
            .GroupBy(file => file.UpdateGroup)
            .Select(group => group
                .OrderByDescending(file => file.Availability)
                .ThenByDescending(file => file.Position)
                .First()
            )
            .ToArray();
    }
}
