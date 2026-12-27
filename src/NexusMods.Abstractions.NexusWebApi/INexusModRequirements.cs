using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Abstractions.NexusWebApi;

/// <summary>
/// The mods that mod pages on Nexus Mods list as requirements.
/// </summary>
public interface INexusModRequirements
{
    /// <summary>
    /// Gets the requirements of the given mod pages. Requirements outside Nexus Mods aren't included.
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
public record NexusModRequirement(ModUid ModPage, string Name);
