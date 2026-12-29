using System.Buffers.Binary;
using NexusMods.Games.RedEngine.Archives;

namespace NexusMods.Games.RedEngine.Cyberpunk2077.Archives;

/// <summary>
/// Reads the list of the resources of an <c>.archive</c> file. The archive only knows its resources by the hash of their
/// path.
/// </summary>
/// <remarks>
/// The format comes from WolvenKit (GPL-3.0): WolvenKit.RED4/Archive/IO/ArchiveReader.cs in
/// https://github.com/WolvenKit/WolvenKit.
/// </remarks>
internal static class RedArchiveReader
{
    private const uint Magic = 0x52414452; // RDAR
    private const int HeaderSize = 40;
    private const int IndexHeaderSize = 28;
    private const int EntrySize = 56;
    private const int SegmentSize = 16;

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

        var segments = new ResourceArchive.Segment[numSegments];
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = index[(IndexHeaderSize + (int)numEntries * EntrySize + i * SegmentSize)..];
            segments[i] = new ResourceArchive.Segment(
                Offset: BinaryPrimitives.ReadUInt64LittleEndian(segment),
                CompressedSize: BinaryPrimitives.ReadUInt32LittleEndian(segment[8..]),
                Size: BinaryPrimitives.ReadUInt32LittleEndian(segment[12..])
            );
        }

        return new ResourceArchive(resources, segments);
    }
}
