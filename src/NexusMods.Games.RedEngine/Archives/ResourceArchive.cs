using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Hashing;

namespace NexusMods.Games.RedEngine.Archives;

/// <summary>
/// The list of the resources in an archive of the game, like meshes and textures. A resource is known by the hash of its
/// path.
/// </summary>
internal sealed class ResourceArchive
{
    /// <summary>
    /// How much of each segment <see cref="ReadFingerprints"/> reads. Only resources with segments of the same sizes are
    /// compared, compressed sizes included, so different contents almost always differ from the start.
    /// </summary>
    private const int FingerprintSampleSize = 64 * 1024;

    /// <summary>
    /// A part of a resource, usually compressed.
    /// </summary>
    public readonly record struct Segment(ulong Offset, uint CompressedSize, uint Size);

    private readonly IReadOnlyDictionary<ulong, Range> _resources;
    private readonly Segment[] _segments;
    private readonly ConcurrentDictionary<ulong, ulong> _fingerprints = new();

    /// <param name="resources">The segments of each resource, as a range of <paramref name="segments"/>.</param>
    /// <param name="segments">All the segments of the archive.</param>
    public ResourceArchive(IReadOnlyDictionary<ulong, Range> resources, Segment[] segments)
    {
        _resources = resources;
        _segments = segments;
    }

    /// <summary>
    /// The hashes of the paths of the resources.
    /// </summary>
    public IEnumerable<ulong> Resources => _resources.Keys;

    /// <summary>
    /// Whether a resource has the same sizes in both archives. If not, its contents are different.
    /// </summary>
    public bool HasSameSizes(ResourceArchive other, ulong resource)
    {
        return GetSizes(this).SequenceEqual(GetSizes(other));

        IEnumerable<(uint, uint)> GetSizes(ResourceArchive archive)
            => archive._segments[archive._resources[resource]].Select(segment => (segment.CompressedSize, segment.Size));
    }

    /// <summary>
    /// Reads the fingerprints of resources, for <see cref="HasSameFingerprint"/>. They are kept: nothing is read again
    /// for a resource that has one.
    /// </summary>
    /// <param name="openStream">Opens the archive. Only called when there is something to read.</param>
    /// <exception cref="InvalidDataException">The archive is damaged.</exception>
    public async Task ReadFingerprints(IEnumerable<ulong> resources, Func<Task<Stream>> openStream, CancellationToken cancellationToken)
    {
        var missing = resources
            .Where(resource => !_fingerprints.ContainsKey(resource))
            .OrderBy(resource => _resources[resource].Start.Value)
            .ToArray();
        if (missing.Length == 0) return;

        await using var stream = await openStream();
        var buffer = ArrayPool<byte>.Shared.Rent(FingerprintSampleSize);
        try
        {
            foreach (var resource in missing)
            {
                var hash = new XxHash3();
                foreach (var segment in _segments[_resources[resource]])
                {
                    var sample = buffer.AsMemory(0, (int)Math.Min(segment.CompressedSize, FingerprintSampleSize));
                    var length = (ulong)stream.Length;
                    if (segment.Offset > length || (ulong)sample.Length > length - segment.Offset)
                        throw new InvalidDataException("A resource is outside of the archive");

                    stream.Position = (long)segment.Offset;
                    await stream.ReadExactlyAsync(sample, cancellationToken);
                    hash.Append(sample.Span);
                }

                _fingerprints[resource] = hash.GetCurrentHashAsUInt64();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Whether a resource has the same content in both archives, once <see cref="ReadFingerprints"/> read it in both.
    /// </summary>
    public bool HasSameFingerprint(ResourceArchive other, ulong resource) => _fingerprints[resource] == other._fingerprints[resource];
}
