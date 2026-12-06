using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.GameData;

/// <summary>A plugin's TES4 header: its flags and the masters its form IDs refer to.</summary>
public sealed record PluginHeader(uint Flags, IReadOnlyList<string> Masters)
{
    public const uint MasterFlag = 0x1;
    public const uint LocalizedFlag = 0x80;
    public const uint LightFlag = 0x200;

    /// <summary>Text fields hold string IDs into the plugin's STRINGS files.</summary>
    public bool IsLocalized => (Flags & LocalizedFlag) != 0;

    /// <summary>An ESL-flagged plugin, loaded in the FE slot.</summary>
    public bool IsLight => (Flags & LightFlag) != 0;
}

/// <summary>
/// A record's display name. <see cref="FormId"/> is as written in the plugin: the top byte indexes
/// the header's masters, and a value equal to the master count means the plugin itself.
/// <see cref="StringId"/> is set instead of <see cref="Name"/> in a localised plugin.
/// </summary>
public readonly record struct NamedRecord(string Type, uint FormId, string? EditorId, string? Name, uint StringId)
{
    /// <summary>A quest's objectives (QUST records only), in record order.</summary>
    public IReadOnlyList<QuestObjective> Objectives { get; init; } = [];

    /// <summary>Where a map marker reference is placed (REFR records with map marker data only).</summary>
    public PlacedMarker? Marker { get; init; }

    /// <summary>The inventory group, base value and weight of an item record (see <see cref="PluginFile.ItemData"/>).</summary>
    public ItemInfo? Item { get; init; }

    /// <summary>
    /// An ingredient's effects (INGR records only): the MGEF form IDs of its EFID fields, as written in the plugin, in
    /// record order (see <see cref="PluginFile.ReadNames"/>).
    /// </summary>
    public IReadOnlyList<uint> Effects { get; init; } = [];

    /// <summary>
    /// A location's world location marker (LCTN records only): the MNAM field, a REFR form ID as written in the
    /// plugin (UESP, LCTN: "World Location Marker Ref"). UESP does not say it is the location's map marker.
    /// </summary>
    public uint? LocationMarker { get; init; }
}

/// <summary>A map marker's position in a world. <see cref="World"/> is the WRLD form ID as written in the plugin.</summary>
public readonly record struct PlacedMarker(uint World, float X, float Y, float Z);

/// <summary>
/// One quest objective from a QUST record: a QOBJ field (int16 index) and the NNAM text after it.
/// <see cref="StringId"/> is set instead of <see cref="Text"/> in a localised plugin.
/// </summary>
public readonly record struct QuestObjective(int Index, string? Text, uint StringId);

/// <summary>
/// Reads Skyrim plugins (.esm/.esp/.esl) from a stream, front to back. Layout:
/// <list type="bullet">
/// <item>Record: type (4 chars), uint32 data size, uint32 flags, uint32 form ID, uint16 timestamp,
/// uint16 version control, uint16 internal version, uint16 unknown, then the data. With flag
/// 0x00040000 the data is a uint32 uncompressed size followed by a zlib stream.</item>
/// <item>Group: "GRUP", uint32 size including this 24-byte header, 4-byte label, int32 group type,
/// then 8 bytes of stamps and versions. A top-level group (type 0) holds one record type, named by
/// its label.</item>
/// <item>Subrecord (field): type (4 chars), uint16 size, data. An "XXXX" field holds a uint32 that
/// is the size of the next field, whose own size is then 0.</item>
/// </list>
/// Plugins are untrusted input: any malformed structure is a <see cref="DecodeException"/>.
/// </summary>
public static class PluginFile
{
    public const uint CompressedFlag = 0x00040000;
    private const int HeaderSize = 24;
    private const int MaxRecordSize = 64 << 20;

    /// <summary>
    /// Top-level groups that hold no named records worth reading for names, and make up much of
    /// Skyrim.esm: interior cells (placed references, navmesh) and dialogue. Worlds are read only
    /// for their map markers (see <see cref="ReadNames"/>).
    /// </summary>
    public static IReadOnlySet<string> SkippedForNames { get; } =
        new HashSet<string>(["CELL", "DIAL", "NAVI", "LAND"], StringComparer.Ordinal);

    /// <summary>Read just the TES4 header record.</summary>
    public static PluginHeader ReadHeader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ReadHeaderCore(stream, new byte[HeaderSize]);
    }

    /// <summary>
    /// Every record with an editor ID or a name, outside the groups in <paramref name="skip"/>, and
    /// the map markers placed in world spaces. In a WRLD group only the worlds' persistent references
    /// are read (UESP group types 1 world children, 6 cell children, 8 persistent children); exterior
    /// cell blocks and temporary children, most of the file, are skipped. Map markers are persistent
    /// references, so none are missed (an assumption: the game needs them loaded to show them).
    /// An INGR record's effects are its EFID fields (formid of an MGEF, each followed by an EFIT), in
    /// order (UESP Mod File Format/INGR). Inferred: that order is the order of the bits in a save's
    /// known-effects mask (bit 0 = first EFID), as UESP's ingredient tables list effects in record order.
    /// </summary>
    public static (PluginHeader Header, List<NamedRecord> Records) ReadNames(Stream stream, IReadOnlySet<string>? skip = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        skip ??= SkippedForNames;
        var head = new byte[HeaderSize];
        var header = ReadHeaderCore(stream, head);
        var records = new List<NamedRecord>();
        long offset = HeaderSize + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)); // past TES4
        var groups = new List<(long End, int Type, uint Label, bool InWorld)>();
        while (true)
        {
            while (groups.Count > 0 && offset >= groups[^1].End)
            {
                groups.RemoveAt(groups.Count - 1);
            }

            if (!ReadExactly(stream, head, allowEnd: groups.Count == 0))
            {
                break;
            }

            var start = offset;
            offset += HeaderSize;
            var type = Type(head);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            var inWorld = groups.Count > 0 && groups[^1].InWorld;
            if (type == "GRUP")
            {
                if (size < HeaderSize)
                {
                    throw Fail(stream, $"group of {size} bytes is smaller than its header");
                }

                var end = start + size;
                if (groups.Count > 0 && end > groups[^1].End)
                {
                    throw Fail(stream, "group runs past the end of the group that holds it");
                }

                var groupType = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(12));
                var label = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
                var world = groupType == 0 && Type(head.AsSpan(8)) == "WRLD";
                if ((groupType == 0 && skip.Contains(Type(head.AsSpan(8)))) || (inWorld && groupType is not (1 or 6 or 8)))
                {
                    Skip(stream, size - HeaderSize);
                    offset = end;
                }
                else
                {
                    groups.Add((end, groupType, label, inWorld || world));
                }

                continue; // otherwise read the records inside, in order
            }

            offset += size;
            if (groups.Count > 0 && offset > groups[^1].End)
            {
                throw Fail(stream, $"{type} record runs past the end of its group");
            }

            if (inWorld && type != "WRLD" && type != "REFR")
            {
                Skip(stream, size);
                continue;
            }

            var flags = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
            var formId = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(12));
            var data = RecordData(stream, type, size, flags);
            if (type == "REFR" && inWorld)
            {
                if (MapMarkerRecord(data, formId, header.IsLocalized, WorldOf(groups)) is { } marker)
                {
                    records.Add(marker);
                }

                continue;
            }

            string? editorId = null, name = null;
            uint stringId = 0;
            List<QuestObjective>? objectives = null;
            byte[]? itemData = null, enit = null;
            List<uint>? effects = null;
            uint? locationMarker = null;
            foreach (var (field, value) in Fields(data, type))
            {
                if (type == "LCTN" && field == "MNAM" && value.Length >= 4)
                {
                    locationMarker = BinaryPrimitives.ReadUInt32LittleEndian(value);
                }

                if (field == "DATA")
                {
                    itemData = value;
                }
                else if (field == "ENIT")
                {
                    enit = value;
                }
                else if (field == "EFID" && type == "INGR")
                {
                    (effects ??= []).Add(value.Length == 4
                        ? BinaryPrimitives.ReadUInt32LittleEndian(value)
                        : throw new DecodeException(string.Create(CultureInfo.InvariantCulture, $"INGR record: EFID field is {value.Length} bytes, not 4")));
                }

                if (type == "QUST" && (field == "QOBJ" || field == "NNAM"))
                {
                    ReadObjectiveField(field, value, header.IsLocalized, ref objectives);
                }
                else if (field == "EDID")
                {
                    editorId = ZString(value);
                }
                else if (field == "FULL")
                {
                    (name, stringId) = LString(value, header.IsLocalized);
                }
            }

            if (editorId is not null || name is not null || stringId != 0 || objectives is not null)
            {
                records.Add(new NamedRecord(type, formId, editorId, name, stringId)
                {
                    Objectives = objectives ?? [],
                    Item = itemData is null ? null : ItemData(type, itemData, enit),
                    Effects = effects ?? [],
                    LocationMarker = locationMarker,
                });
            }
        }

        return (header, records);
    }

    /// <summary>
    /// An item record's inventory group, base value and weight, from its DATA field (and ENIT for potions and food).
    /// Layouts from UESP's Skyrim mod file format pages (checked 5 Dec 2026):
    /// <list type="bullet">
    /// <item>WEAP: int32 value, float weight, int16 damage. ARMO, MISC, KEYM, INGR, SCRL, SLGM: uint32 value, float weight.</item>
    /// <item>AMMO (SSE, 20 bytes): formID projectile, uint32 flags, float damage, uint32 value, float weight. The
    /// 16-byte Oldrim layout has no weight.</item>
    /// <item>BOOK (16 bytes): uint8 flags, uint8 type, 2 bytes, uint32 teaches, uint32 value, float weight.</item>
    /// <item>ALCH: DATA is the float weight; ENIT starts uint32 value, uint32 flags (0x1 manual value, 0x2 food). Without
    /// the manual flag the game works the value out from the effects, so it is left unknown.</item>
    /// <item>LIGH (48 bytes): flags at 12 (0x2 can be carried), uint32 value at 40, float weight at 44. Only lights that
    /// can be carried, such as torches, are items.</item>
    /// </list>
    /// A DATA field too short for its layout gives no item: a plugin's odd record does not stop its names being read.
    /// </summary>
    public static ItemInfo? ItemData(string type, ReadOnlySpan<byte> data, ReadOnlySpan<byte> enit)
    {
        switch (type)
        {
            case "WEAP":
                return data.Length >= 8
                    ? new ItemInfo(ItemGroup.Weapons, (uint)Math.Max(0, BinaryPrimitives.ReadInt32LittleEndian(data)), BinaryPrimitives.ReadSingleLittleEndian(data[4..]))
                    : null;
            case "AMMO":
                return data.Length >= 20 ? ValueWeight(data, ItemGroup.Weapons, 12, 20)
                    : data.Length >= 16 ? new ItemInfo(ItemGroup.Weapons, BinaryPrimitives.ReadUInt32LittleEndian(data[12..]), null)
                    : null;
            case "ARMO":
                return ValueWeight(data, ItemGroup.Apparel, 0, 8);
            case "SCRL":
                return ValueWeight(data, ItemGroup.Scrolls, 0, 8);
            case "INGR":
                return ValueWeight(data, ItemGroup.Ingredients, 0, 8);
            case "KEYM":
                return ValueWeight(data, ItemGroup.Keys, 0, 8);
            case "MISC" or "SLGM":
                return ValueWeight(data, ItemGroup.Misc, 0, 8);
            case "BOOK":
                return ValueWeight(data, ItemGroup.Books, 8, 16);
            case "LIGH":
                return data.Length >= 48 && (BinaryPrimitives.ReadUInt32LittleEndian(data[12..]) & 0x2) != 0
                    ? ValueWeight(data, ItemGroup.Misc, 40, 48)
                    : null;
            case "ALCH":
                if (data.Length < 4)
                {
                    return null;
                }

                var flags = enit.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(enit[4..]) : 0;
                return new ItemInfo(
                    (flags & 0x2) != 0 ? ItemGroup.Food : ItemGroup.Potions,
                    (flags & 0x1) != 0 ? BinaryPrimitives.ReadUInt32LittleEndian(enit) : null,
                    BinaryPrimitives.ReadSingleLittleEndian(data));
            default:
                return null;
        }
    }

    /// <summary>A uint32 value then a float weight at <paramref name="at"/>, if the field holds <paramref name="length"/> bytes.</summary>
    private static ItemInfo? ValueWeight(ReadOnlySpan<byte> data, ItemGroup group, int at, int length) => data.Length >= length
        ? new ItemInfo(group, BinaryPrimitives.ReadUInt32LittleEndian(data[at..]), BinaryPrimitives.ReadSingleLittleEndian(data[(at + 4)..]))
        : null;

    /// <summary>The world (WRLD form ID, as written in the plugin) whose children hold the current group.</summary>
    private static uint WorldOf(List<(long End, int Type, uint Label, bool InWorld)> groups)
    {
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (groups[i].Type == 1)
            {
                return groups[i].Label;
            }
        }

        throw new DecodeException("a placed reference in a WRLD group is outside any world's children");
    }

    /// <summary>
    /// A placed reference that is a map marker: it has an XMRK field, followed by FNAM flags, FULL
    /// name and TNAM type, and its DATA field is the position (3 floats) then the rotation. Layout from
    /// xEdit's Skyrim definitions (REFR, "Map Marker"); UESP's REFR page was not available to check.
    /// </summary>
    private static NamedRecord? MapMarkerRecord(byte[] data, uint formId, bool localized, uint world)
    {
        var isMarker = false;
        string? name = null;
        uint stringId = 0;
        (float X, float Y, float Z)? position = null;
        foreach (var (field, value) in Fields(data, "REFR"))
        {
            switch (field)
            {
                case "XMRK":
                    isMarker = true;
                    break;
                case "FULL" when isMarker:
                    (name, stringId) = LString(value, localized);
                    break;
                case "DATA":
                    position = value.Length >= 12
                        ? (BinaryPrimitives.ReadSingleLittleEndian(value), BinaryPrimitives.ReadSingleLittleEndian(value.AsSpan(4)), BinaryPrimitives.ReadSingleLittleEndian(value.AsSpan(8)))
                        : throw new DecodeException(string.Create(CultureInfo.InvariantCulture, $"REFR record: DATA field is {value.Length} bytes, too short for a position"));
                    break;
            }
        }

        return isMarker && position is { } p
            ? new NamedRecord("REFR", formId, null, name, stringId) { Marker = new PlacedMarker(world, p.X, p.Y, p.Z) }
            : null;
    }

    /// <summary>An lstring field: a string ID in a localised plugin, otherwise zero-terminated text.</summary>
    private static (string? Text, uint StringId) LString(byte[] value, bool localized) =>
        localized && value.Length == 4 ? (null, BinaryPrimitives.ReadUInt32LittleEndian(value)) : (ZString(value), 0);

    /// <summary>
    /// QOBJ starts an objective (UESP: int16 index); NNAM is its text (an lstring). An NNAM before
    /// any QOBJ belongs to no objective and is ignored.
    /// </summary>
    private static void ReadObjectiveField(string field, byte[] value, bool localized, ref List<QuestObjective>? objectives)
    {
        if (field == "QOBJ")
        {
            if (value.Length != 2)
            {
                throw new DecodeException(string.Create(CultureInfo.InvariantCulture, $"QUST record: QOBJ field is {value.Length} bytes, not 2"));
            }

            (objectives ??= []).Add(new QuestObjective(BinaryPrimitives.ReadInt16LittleEndian(value), null, 0));
        }
        else if (objectives is { Count: > 0 })
        {
            var last = objectives[^1];
            objectives[^1] = localized && value.Length == 4
                ? last with { StringId = BinaryPrimitives.ReadUInt32LittleEndian(value) }
                : last with { Text = ZString(value) };
        }
    }

    private static PluginHeader ReadHeaderCore(Stream stream, byte[] head)
    {
        ReadExactly(stream, head, allowEnd: false);
        if (Type(head) != "TES4")
        {
            throw new DecodeException("not a Skyrim plugin: the file does not start with a TES4 record");
        }

        var size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
        var data = RecordData(stream, "TES4", size, flags);
        var masters = Fields(data, "TES4").Where(f => f.Type == "MAST").Select(f => ZString(f.Value)).ToList();
        return new PluginHeader(flags, masters);
    }

    private static byte[] RecordData(Stream stream, string type, uint size, uint flags)
    {
        if (size > MaxRecordSize)
        {
            throw Fail(stream, $"{type} record of {size} bytes is larger than any real record");
        }

        var data = new byte[size];
        ReadExactly(stream, data, allowEnd: false);
        if ((flags & CompressedFlag) == 0)
        {
            return data;
        }

        if (size < 4)
        {
            throw Fail(stream, $"compressed {type} record has no size");
        }

        var expected = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (expected > MaxRecordSize)
        {
            throw Fail(stream, $"compressed {type} record claims {expected} bytes");
        }

        var output = new byte[expected];
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress);
            zlib.ReadExactly(output);
            if (zlib.ReadByte() != -1)
            {
                throw Fail(stream, $"compressed {type} record is longer than its stated {expected} bytes");
            }
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            throw new DecodeException($"compressed {type} record could not be decompressed: {e.Message}", e);
        }

        return output;
    }

    /// <summary>The fields of one record's data.</summary>
    public static List<(string Type, byte[] Value)> Fields(byte[] data, string recordType)
    {
        ArgumentNullException.ThrowIfNull(data);
        var r = new Reader(data, context: $"{recordType} record");
        var fields = new List<(string, byte[])>();
        long? nextSize = null;
        while (!r.AtEnd)
        {
            var type = Encoding.ASCII.GetString(r.Bytes(4));
            long size = r.UInt16();
            if (nextSize is { } big)
            {
                size = big;
                nextSize = null;
            }

            var value = r.Bytes(size);
            if (type == "XXXX")
            {
                nextSize = value.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(value) : throw r.Fail("XXXX field is not 4 bytes");
                continue;
            }

            fields.Add((type, value));
        }

        return fields;
    }

    /// <summary>A zero-terminated string field.</summary>
    public static string ZString(ReadOnlySpan<byte> value)
    {
        var end = value.IndexOf((byte)0);
        return StringTable.Text(end < 0 ? value : value[..end]);
    }

    private static string Type(ReadOnlySpan<byte> bytes) => Encoding.ASCII.GetString(bytes[..4]);

    private static bool ReadExactly(Stream stream, byte[] buffer, bool allowEnd)
    {
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (read == buffer.Length)
        {
            return true;
        }

        if (read == 0 && allowEnd)
        {
            return false;
        }

        throw new DecodeException(string.Create(CultureInfo.InvariantCulture, $"plugin ends inside a record: {read} of {buffer.Length} bytes"));
    }

    private static void Skip(Stream stream, long count)
    {
        if (stream.CanSeek)
        {
            if (stream.Position + count > stream.Length)
            {
                throw Fail(stream, "group runs past the end of the plugin");
            }

            stream.Seek(count, SeekOrigin.Current);
            return;
        }

        var buffer = new byte[Math.Min(count, 1 << 16)];
        while (count > 0)
        {
            var n = stream.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
            if (n == 0)
            {
                throw new DecodeException("group runs past the end of the plugin");
            }

            count -= n;
        }
    }

    private static DecodeException Fail(Stream stream, string message) =>
        new(stream.CanSeek ? string.Create(CultureInfo.InvariantCulture, $"{message} (at offset 0x{stream.Position:X})") : message);
}
