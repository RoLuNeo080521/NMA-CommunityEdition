using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Abstractions.NexusWebApi;

/// <summary>
/// The mods that mod pages on Nexus Mods list as requirements.
/// </summary>
public interface INexusModRequirements
{
    /// <summary>
    /// Gets the requirements the given mod pages show. Requirements outside Nexus Mods aren't included, nor are the
    /// file requirements: a mod page that only has those lists no requirements here.
    /// </summary>
    /// <remarks>
    /// The requirements are kept for a few hours, as they rarely change. A mod page whose requirements couldn't be
    /// fetched, for instance without network access, is left out of the result.
    /// </remarks>
    ValueTask<IReadOnlyDictionary<ModUid, NexusModRequirement[]>> GetRequirements(
        IReadOnlyCollection<ModUid> modPages,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A mod page on Nexus Mods that another mod page lists as a requirement.
/// </summary>
/// <param name="ModPage">The required mod page.</param>
/// <param name="Name">The name of the required mod.</param>
/// <param name="Note">
/// What the author of the mod wrote about the requirement, as free text, or an empty string. Nexus Mods has no other
/// information on whether a requirement is optional.
/// </param>
public record NexusModRequirement(ModUid ModPage, string Name, string Note = "");
