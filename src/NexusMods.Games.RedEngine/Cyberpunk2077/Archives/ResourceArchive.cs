using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Hashing;

namespace NexusMods.Games.RedEngine.Cyberpunk2077.Archives;

/// <summary>
/// The list of the resources in an <c>.archive</c> file, the container of the meshes, textures and other resources of
/// the game. An archive only knows its resources by the hash of their path.
/// </summary>
/// <remarks>
/// The format comes from WolvenKit (GPL-3.0): WolvenKit.RED4/Archive/IO/ArchiveReader.cs in
/// https://github.com/WolvenKit/WolvenKit.
/// </remarks>
internal sealed class ResourceArchive
{
    private const uint Magic = 0x52414452; // RDAR
    private const int HeaderSize = 40;
    private const int IndexHeaderSize = 28;
    private const int EntrySize = 56;
    private const int SegmentSize = 16;

    /// <summary>
    /// How much of each segment <see cref="ReadFingerprints"/> reads. Only resources with segments of the same sizes are
    /// compared, compressed sizes included, so different contents almost always differ from the start.
    /// </summary>
    private const int FingerprintSampleSize = 64 * 1024;

    /// <summary>
    /// A part of a resource, usually compressed.
    /// </summary>
    private readonly record struct Segment(ulong Offset, uint CompressedSize, uint Size);

    private readonly Dictionary<ulong, Range> _resources;
    private readonly Segment[] _segments;
    private readonly ConcurrentDictionary<ulong, ulong> _fingerprints = new();

    private ResourceArchive(Dictionary<ulong, Range> resources, Segment[] segments)
    {
        _resources = resources;
        _segments = segments;
    }

    /// <summary>
    /// The hashes of the paths of the resources.
    /// </summary>
    public IReadOnlyCollection<ulong> Resources => _resources.Keys;

    /// <summary>
    /// Reads the list of the resources of an archive.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't an archive, or it's damaged.</exception>
    public static async Task<ResourceArchive> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.Length < HeaderSize) throw new InvalidDataException("The file is too small for an archive");

        var header = new byte[HeaderSize];
        stream.Position = 0;
        await stream.ReadExactlyAsync(header, cancellationToken);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic) throw new InvalidDataException("The file isn't an archive");

        var indexPosition = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(8));
        var indexSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));
        var length = (ulong)stream.Length;
        if (indexSize is < IndexHeaderSize or > int.MaxValue || indexPosition > length || indexSize > length - indexPosition)
            throw new InvalidDataException("The index is outside of the archive");

        var index = new byte[indexSize];
        stream.Position = (long)indexPosition;
        await stream.ReadExactlyAsync(index, cancellationToken);
        return ParseIndex(index);
    }

    private static ResourceArchive ParseIndex(ReadOnlySpan<byte> index)
    {
        // After the offset, the size and the CRC of the table
        var numEntries = BinaryPrimitives.ReadUInt32LittleEndian(index[16..]);
        var numSegments = BinaryPrimitives.ReadUInt32LittleEndian(index[20..]);
        if ((ulong)numEntries * EntrySize + (ulong)numSegments * SegmentSize > (ulong)(index.Length - IndexHeaderSize))
            throw new InvalidDataException("The index is too small for its entries");

        var entries = index.Slice(IndexHeaderSize, (int)numEntries * EntrySize);
        var resources = new Dictionary<ulong, Range>((int)numEntries);
        for (; entries.Length > 0; entries = entries[EntrySize..])
        {
            // The SHA-1 at the end of the entry can't tell whether two resources are the same: WolvenKit, which most
            // mods are made with, writes the one of an empty file for all of them
            var start = BinaryPrimitives.ReadUInt32LittleEndian(entries[20..]);
            var end = BinaryPrimitives.ReadUInt32LittleEndian(entries[24..]);
            if (start > end || end > numSegments) throw new InvalidDataException("A resource is outside of the archive");

            resources.TryAdd(BinaryPrimitives.ReadUInt64LittleEndian(entries), new Range((int)start, (int)end));
        }

        var segments = new Segment[numSegments];
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = index[(IndexHeaderSize + (int)numEntries * EntrySize + i * SegmentSize)..];
            segments[i] = new Segment(
                Offset: BinaryPrimitives.ReadUInt64LittleEndian(segment),
                CompressedSize: BinaryPrimitives.ReadUInt32LittleEndian(segment[8..]),
                Size: BinaryPrimitives.ReadUInt32LittleEndian(segment[12..])
            );
        }

        return new ResourceArchive(resources, segments);
    }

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
