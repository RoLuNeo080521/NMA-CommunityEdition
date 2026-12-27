using NexusMods.Paths;

namespace NexusMods.Sdk.FileStore;

/// <summary>
/// Thrown when the drive of the archive folder doesn't have room for the files to back up.
/// </summary>
public class NotEnoughDiskSpaceException(AbsolutePath location, Size required, Size available) : IOException(
    $"Not enough free space to back up {required} of files: {available} free on the drive of `{location}`. " +
    "Free up space, or move the storage location to another drive in the settings.")
{
    /// <summary>
    /// The archive folder the backup would have been written to.
    /// </summary>
    public AbsolutePath Location { get; } = location;

    /// <summary>
    /// The size of the files to back up.
    /// </summary>
    public Size Required { get; } = required;

    /// <summary>
    /// The free space on the drive of <see cref="Location"/>.
    /// </summary>
    public Size Available { get; } = available;
}
