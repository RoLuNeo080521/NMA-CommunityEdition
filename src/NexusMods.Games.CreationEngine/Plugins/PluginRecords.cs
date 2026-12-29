using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using Mutagen.Bethesda.Plugins;

namespace NexusMods.Games.CreationEngine.Plugins;

/// <summary>
/// The records of its masters that a plugin replaces, like the ones of the game.
/// </summary>
/// <remarks>
/// A plugin is a list of records, each in a group, and the first one is its header. Only the headers of the records are
/// read here: this is much faster than parsing the whole plugin, and it doesn't depend on the type of the records.
/// </remarks>
internal sealed class PluginRecords
{
    // Both groups and records start with their type and size, but the size of a group includes its header
    private const int HeaderSize = 24;
    private const int SubrecordHeaderSize = 6;
    private const int BufferSize = 64 * 1024;

    private const uint MasterFlag = 0x1;
    private const uint CompressedFlag = 0x40000;

    private static readonly Encoding FileNameEncoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static ReadOnlySpan<byte> PluginHeader => "TES4"u8;
    private static ReadOnlySpan<byte> Group => "GRUP"u8;

    /// <summary>
    /// The list of all the navigation meshes. The game merges the ones of all the plugins.
    /// </summary>
    private static ReadOnlySpan<byte> NavigationMeshList => "NAVI"u8;

    /// <summary>
    /// The position of each replaced record in the file.
    /// </summary>
    private readonly Dictionary<ulong, uint> _records;

    /// <summary>
    /// The IDs, without the index of the plugin, of the records that it adds. Sorted.
    /// </summary>
    private uint[] _ownRecords = [];

    /// <summary>
    /// For each master, what identifies its records in <see cref="_records"/>.
    /// </summary>
    private readonly ulong[] _masterIds;

    public ModKey[] Masters { get; }

    /// <summary>
    /// Whether the plugin has the flag of a master. The game loads it before the ones that don't, whatever its extension.
    /// </summary>
    public bool IsMaster { get; }

    private PluginRecords(ModKey[] masters, bool isMaster)
    {
        Masters = masters;
        IsMaster = isMaster;
        _masterIds = masters.Select(GetMasterId).ToArray();
        _records = [];
    }

    /// <summary>
    /// The records of the masters that this plugin replaces. The same record has the same ID in all the plugins.
    /// </summary>
    public IReadOnlyCollection<ulong> Records => _records.Keys;

    public bool HasRecord(ulong record) => _records.ContainsKey(record);

    /// <summary>
    /// Reads a plugin.
    /// </summary>
    /// <param name="onlyHeader">Whether to leave <see cref="Records"/> empty.</param>
    /// <exception cref="InvalidDataException">The file isn't a plugin, or it's damaged.</exception>
    public static PluginRecords Read(Stream stream, bool onlyHeader)
    {
        var reader = new BufferedStream(stream, BufferSize);
        var length = reader.Length;

        Span<byte> header = stackalloc byte[HeaderSize];
        if (length < HeaderSize) throw new InvalidDataException("The file is too small for a plugin");
        reader.ReadExactly(header);
        if (!header.StartsWith(PluginHeader)) throw new InvalidDataException("The file isn't a plugin");

        var masters = ReadMasters(ReadData(reader, header));
        var plugin = new PluginRecords(masters, isMaster: (GetFlags(header) & MasterFlag) != 0);
        if (onlyHeader) return plugin;

        // The positions in a plugin have 32 bits
        if (length > uint.MaxValue) throw new InvalidDataException("The file is too large for a plugin");

        // The records of a group come right after its header, so there is no need to know where the groups end
        var ownRecords = new List<uint>();
        var position = HeaderSize + (long)GetSize(header);
        while (position < length)
        {
            if (length - position < HeaderSize) throw new InvalidDataException("The plugin has no end");
            reader.Position = position;
            reader.ReadExactly(header);

            if (!header.StartsWith(Group))
            {
                // The first byte of an ID is the index of a master. The plugin itself comes after them.
                var id = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
                if (id >> 24 >= masters.Length) ownRecords.Add(id & 0xFFFFFF);
                else if (!header.StartsWith(NavigationMeshList)) plugin._records.TryAdd(plugin._masterIds[id >> 24] | (id & 0xFFFFFF), (uint)position);

                position += GetSize(header);
            }

            position += HeaderSize;
        }

        if (position != length) throw new InvalidDataException("The last record is outside of the plugin");

        ownRecords.Sort();
        plugin._ownRecords = ownRecords.ToArray();
        return plugin;
    }

    private static ulong GetMasterId(ModKey master)
        => XxHash3.HashToUInt64(Encoding.UTF8.GetBytes(master.FileName.String.ToLowerInvariant())) << 24;

    /// <param name="Flags">The flags of the record, like the one of a deleted record.</param>
    public readonly record struct RecordContent(uint Type, uint Flags, byte[] Data);

    /// <summary>
    /// Reads the contents of records.
    /// </summary>
    /// <exception cref="InvalidDataException">The plugin is damaged.</exception>
    public Dictionary<ulong, RecordContent> ReadContents(Stream stream, IEnumerable<ulong> records)
    {
        var contents = new Dictionary<ulong, RecordContent>();
        var reader = new BufferedStream(stream, BufferSize);
        Span<byte> header = stackalloc byte[HeaderSize];
        foreach (var record in records.OrderBy(record => _records[record]))
        {
            reader.Position = _records[record];
            reader.ReadExactly(header);

            var data = ReadData(reader, header);
            var flags = GetFlags(header);
            if ((flags & CompressedFlag) != 0) data = Decompress(data);

            var type = BinaryPrimitives.ReadUInt32LittleEndian(header);
            contents[record] = new RecordContent(type, flags & ~CompressedFlag, RemoveGeneratedData(header[..4], data));
        }

        return contents;
    }

    /// <summary>
    /// Whether two plugins have the same version of a record.
    /// </summary>
    public static bool IsSame(PluginRecords first, RecordContent firstContent, PluginRecords second, RecordContent secondContent)
    {
        if (firstContent.Type != secondContent.Type || firstContent.Flags != secondContent.Flags) return false;

        var firstData = firstContent.Data.AsSpan();
        var secondData = secondContent.Data.AsSpan();
        if (firstData.Length != secondData.Length) return false;

        for (var i = 0; i < firstData.Length; i++)
        {
            i += firstData[i..].CommonPrefixLength(secondData[i..]);
            if (i == firstData.Length) break;

            // The same record can have another index in a plugin with other masters: the last byte of its ID, in little
            // endian, is then the only one that differs
            var isSameReference = i >= 3
                                  && firstData[(i - 3)..i].ContainsAnyExcept((byte)0)
                                  && first.GetMaster(firstData[i]) is { } master
                                  && master == second.GetMaster(secondData[i]);
            if (!isSameReference) return false;
        }

        // The records that two plugins add often have the same IDs, although they have nothing in common
        return !first.HasOwnReference(firstData) && !second.HasOwnReference(secondData);
    }

    /// <summary>
    /// Whether the content of a record has the ID of a record that this plugin adds.
    /// </summary>
    private bool HasOwnReference(ReadOnlySpan<byte> data)
    {
        if (_ownRecords.Length == 0) return false;

        for (var i = 0; i + sizeof(uint) <= data.Length; i++)
        {
            if (data[i + 3] != Masters.Length) continue;
            if (_ownRecords.AsSpan().BinarySearch(BinaryPrimitives.ReadUInt32LittleEndian(data[i..]) & 0xFFFFFF) >= 0) return true;
        }

        return false;
    }

    private ulong? GetMaster(byte index) => index < _masterIds.Length ? _masterIds[index] : null;

    private static uint GetSize(ReadOnlySpan<byte> header) => BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);

    private static uint GetFlags(ReadOnlySpan<byte> header) => BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);

    private static byte[] ReadData(Stream reader, ReadOnlySpan<byte> header)
    {
        var size = GetSize(header);
        if (size > reader.Length - reader.Position) throw new InvalidDataException("A record is outside of the plugin");

        var data = new byte[size];
        reader.ReadExactly(data);
        return data;
    }

    private static byte[] Decompress(byte[] data)
    {
        // The uncompressed size, then the compressed data
        if (data.Length < sizeof(uint)) throw new InvalidDataException("A compressed record has no size");

        using var stream = new ZLibStream(new MemoryStream(data, sizeof(uint), data.Length - sizeof(uint)), CompressionMode.Decompress);
        var result = new MemoryStream();
        stream.CopyTo(result);
        if (result.Length != BinaryPrimitives.ReadUInt32LittleEndian(data)) throw new InvalidDataException("A compressed record is damaged");
        return result.ToArray();
    }

    private static ModKey[] ReadMasters(byte[] data)
    {
        var masters = new List<ModKey>();
        foreach (var (type, content) in GetSubrecords(data))
        {
            if (!data.AsSpan(type).SequenceEqual("MAST"u8)) continue;

            var name = FileNameEncoding.GetString(data.AsSpan(content)).TrimEnd('\0');
            if (!ModKey.TryFromFileName(name, out var master)) throw new InvalidDataException($"The plugin has a master with an invalid name: `{name}`");
            masters.Add(master);
        }

        return masters.ToArray();
    }

    /// <summary>
    /// Removes what the Creation Kit computes from the other records: it's different in each plugin, and the changes of
    /// the author aren't in there.
    /// </summary>
    /// <remarks>
    /// These are fields of worlds and dialog topics that xEdit doesn't count as conflicts either, see cpIgnore in
    /// Core/wbDefinitionsCommon.pas and Core/wbDefinitionsTES5.pas in https://github.com/TES5Edit/TES5Edit.
    /// </remarks>
    private static byte[] RemoveGeneratedData(ReadOnlySpan<byte> recordType, byte[] data)
    {
        var isWorld = recordType.SequenceEqual("WRLD"u8);
        if (!isWorld && !recordType.SequenceEqual("DIAL"u8)) return data;

        var result = new MemoryStream(data.Length);
        foreach (var (type, content) in GetSubrecords(data))
        {
            var name = data.AsSpan(type);
            var isGenerated = isWorld
                ? name.SequenceEqual("OFST"u8) || name.SequenceEqual("CLSZ"u8) || name.SequenceEqual("VISI"u8) || name.SequenceEqual("RNAM"u8)
                : name.SequenceEqual("TIFC"u8);
            if (isGenerated) continue;

            result.Write(name);
            result.Write(data.AsSpan(content));
        }

        return result.ToArray();
    }

    /// <summary>
    /// The fields of a record, each with its type and its content.
    /// </summary>
    private static List<(Range Type, Range Content)> GetSubrecords(ReadOnlySpan<byte> data)
    {
        var result = new List<(Range, Range)>();
        var largeSize = 0u;
        for (var position = 0; position < data.Length;)
        {
            if (data.Length - position < SubrecordHeaderSize) throw new InvalidDataException("A record has no end");

            var type = new Range(position, position + 4);
            var size = largeSize > 0 ? largeSize : BinaryPrimitives.ReadUInt16LittleEndian(data[(position + 4)..]);
            position += SubrecordHeaderSize;
            if (size > data.Length - position) throw new InvalidDataException("A field is outside of its record");

            // The size of a field above 64 KB is in another one, just before it
            if (data[type].SequenceEqual("XXXX"u8) && size == sizeof(uint))
            {
                largeSize = BinaryPrimitives.ReadUInt32LittleEndian(data[position..]);
            }
            else
            {
                largeSize = 0;
                result.Add((type, new Range(position, position + (int)size)));
            }

            position += (int)size;
        }

        return result;
    }
}
