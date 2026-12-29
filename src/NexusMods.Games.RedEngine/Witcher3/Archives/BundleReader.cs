using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using NexusMods.Games.RedEngine.Archives;

namespace NexusMods.Games.RedEngine.Witcher3.Archives;

/// <summary>
/// Reads the list of the files of a <c>.bundle</c> file.
/// </summary>
/// <remarks>
/// The format comes from WolvenKit 7 (GPL-3.0), WolvenKit.Bundles/Bundle.cs in https://github.com/WolvenKit/WolvenKit-7,
/// and the one of the remastered game from WitcherScriptMerger/Tools/QuickBMS/witcher3.bms in
/// https://github.com/IDCs/WitcherScriptMerger.
/// </remarks>
internal static class BundleReader
{
    private const int HeaderSize = 32;
    private const int NameSize = 256;
    private const int EntrySize = 320;
    private const int RemasteredEntrySize = 304;

    /// <summary>
    /// Zero in the entries of the original game. Those of the remastered game have the offset of the file here.
    /// </summary>
    private const int ReservedOffset = NameSize + 16;

    private static ReadOnlySpan<byte> Magic => "POTATO70"u8;

    /// <exception cref="InvalidDataException">The file isn't a bundle, or it's damaged.</exception>
    public static async Task<ResourceArchive> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.Length < HeaderSize) throw new InvalidDataException("The file is too small for a bundle");

        var header = new byte[HeaderSize];
        stream.Position = 0;
        await stream.ReadExactlyAsync(header, cancellationToken);
        if (!header.AsSpan().StartsWith(Magic)) throw new InvalidDataException("The file isn't a bundle");

        var tableSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));
        if (tableSize > int.MaxValue || tableSize > stream.Length - HeaderSize) throw new InvalidDataException("The list of files is outside of the bundle");

        var table = new byte[tableSize];
        await stream.ReadExactlyAsync(table, cancellationToken);
        return ParseTable(table, (ulong)stream.Length);
    }

    private static ResourceArchive ParseTable(ReadOnlySpan<byte> table, ulong length)
    {
        var isRemastered = table.Length >= RemasteredEntrySize && BinaryPrimitives.ReadUInt32LittleEndian(table[ReservedOffset..]) != 0;
        var entrySize = isRemastered ? RemasteredEntrySize : EntrySize;

        var segments = new ResourceArchive.Segment[table.Length / entrySize];
        var resources = new Dictionary<ulong, Range>(segments.Length);
        for (var i = 0; i < segments.Length; i++)
        {
            var entry = table.Slice(i * entrySize, entrySize);
            var sizes = entry[(isRemastered ? ReservedOffset + 8 : ReservedOffset + 4)..];
            var segment = new ResourceArchive.Segment(
                Offset: isRemastered ? BinaryPrimitives.ReadUInt64LittleEndian(entry[ReservedOffset..]) : BinaryPrimitives.ReadUInt32LittleEndian(sizes[8..]),
                CompressedSize: BinaryPrimitives.ReadUInt32LittleEndian(sizes[4..]),
                Size: BinaryPrimitives.ReadUInt32LittleEndian(sizes)
            );
            if (segment.Offset > length || segment.CompressedSize > length - segment.Offset) throw new InvalidDataException("A file is outside of the bundle");

            segments[i] = segment;
            resources.TryAdd(HashName(entry[..NameSize]), new Range(i, i + 1));
        }

        return new ResourceArchive(resources, segments);
    }

    private static ulong HashName(ReadOnlySpan<byte> name)
    {
        var end = name.IndexOf((byte)0);
        if (end != -1) name = name[..end];
        if (name.IsEmpty) throw new InvalidDataException("A file of the bundle has no name");

        // The game doesn't care about the case
        Span<byte> lowerCase = stackalloc byte[name.Length];
        Ascii.ToLower(name, lowerCase, out _);
        return XxHash3.HashToUInt64(lowerCase);
    }
}
