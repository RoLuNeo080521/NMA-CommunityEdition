using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Abstractions.NexusWebApi;

/// <summary>
/// The sections of the mod pages that files on Nexus Mods are in.
/// </summary>
public interface INexusFileCategories
{
    /// <summary>
    /// Gets the categories of the given files. The ones that couldn't be fetched, for instance without network access, are
    /// left out of the result.
    /// </summary>
    ValueTask<IReadOnlyDictionary<FileUid, NexusFileCategory>> GetCategories(
        IReadOnlyCollection<FileUid> files,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The section of a mod page that a file is in.
/// </summary>
public enum NexusFileCategory
{
    /// <summary>
    /// The file isn't offered anymore. Nexus Mods doesn't tell which section it was in.
    /// </summary>
    Old,

    /// <summary>
    /// A main file.
    /// </summary>
    Main,

    /// <summary>
    /// An update for a main file.
    /// </summary>
    Update,

    /// <summary>
    /// An optional file.
    /// </summary>
    Optional,

    /// <summary>
    /// A miscellaneous file.
    /// </summary>
    Miscellaneous,
}
