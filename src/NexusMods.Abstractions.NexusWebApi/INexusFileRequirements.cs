using NexusMods.Sdk.NexusModsApi;

namespace NexusMods.Abstractions.NexusWebApi;

/// <summary>
/// The files that files on Nexus Mods list as requirements. Unlike the requirements of a mod page, they tell which
/// versions are accepted.
/// </summary>
/// <remarks>
/// Only available while logged in: the results are empty otherwise. They are kept for a few hours, as they rarely
/// change. What couldn't be fetched, for instance without network access, is left out of the results.
/// </remarks>
public interface INexusFileRequirements
{
    /// <summary>
    /// Gets the requirements of the given files. A file without any has an empty array.
    /// </summary>
    ValueTask<IReadOnlyDictionary<FileUid, NexusFileRequirement[]>> GetRequirements(
        IReadOnlyCollection<FileUid> files,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the details of the given files. A file that isn't on Nexus Mods anymore is left out.
    /// </summary>
    ValueTask<IReadOnlyDictionary<FileUid, NexusFileDetails>> GetFileDetails(
        IReadOnlyCollection<FileUid> files,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the names of the given mod pages. A page that isn't on Nexus Mods anymore is left out.
    /// </summary>
    ValueTask<IReadOnlyDictionary<ModUid, string>> GetModNames(
        IReadOnlyCollection<ModUid> modPages,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A requirement of a file: any of the accepted files meets it.
/// </summary>
public record NexusFileRequirement(params NexusAcceptedFile[] AcceptedFiles);

/// <summary>
/// A file that meets a requirement.
/// </summary>
/// <param name="File">The file.</param>
/// <param name="ModPage">The mod page of the file.</param>
/// <param name="UpdateGroup">The files that are versions of each other have the same update group.</param>
/// <param name="Position">The position in the update group: the higher, the newer.</param>
/// <param name="Availability">Whether the file can still be downloaded.</param>
public record NexusAcceptedFile(FileUid File, ModUid ModPage, string UpdateGroup, decimal Position, NexusFileAvailability Availability);

/// <summary>
/// Whether a file on Nexus Mods can be downloaded.
/// </summary>
public enum NexusFileAvailability
{
    /// <summary>
    /// The file can't be downloaded anymore.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The file is an old version, or was archived.
    /// </summary>
    Old,

    /// <summary>
    /// The mod page offers the file.
    /// </summary>
    Current,
}

/// <summary>
/// The details of a file on Nexus Mods.
/// </summary>
/// <param name="Name">The name of the file.</param>
/// <param name="Version">The version of the file.</param>
/// <param name="UpdateGroup">The files that are versions of each other have the same update group.</param>
public record NexusFileDetails(string Name, string Version, string UpdateGroup);
