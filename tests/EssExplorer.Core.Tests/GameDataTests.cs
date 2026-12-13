using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Plugins and string tables built byte by byte from the UESP layouts (Skyrim Mod: Mod File Format,
/// String Table File Format, File Format Conventions), then read back.
/// </summary>
public class GameDataTests
{
    /// <summary>Writes plugins as UESP lays them out.</summary>
    private sealed class Plugin
    {
        private readonly List<byte> output = [];

        // Record: char[4] type, uint32 data size, uint32 flags, uint32 form ID, uint16 timestamp,
        // uint16 version control, uint16 internal version (SE = 44), uint16 unknown, data.
        public Plugin Record(string type, uint formId, byte[] data, uint flags = 0)
        {
            if ((flags & 0x00040000) != 0)
            {
                // Compressed: uint32 size of decompressed data, then the fields compressed with zlib.
                using var packed = new MemoryStream();
                using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                {
                    z.Write(data);
                }

                data = [.. U32((uint)data.Length), .. packed.ToArray()];
            }

            Write(Encoding.ASCII.GetBytes(type), U32((uint)data.Length), U32(flags), U32(formId), U16(0), U16(0), U16(44), U16(0), data);
            return this;
        }

        // Group: "GRUP", uint32 size including the 24-byte header, label, int32 group type,
        // uint16 timestamp, uint16 version control, uint32 unknown.
        public Plugin Group(string label, Action<Plugin> contents, int groupType = 0) =>
            Group(Encoding.ASCII.GetBytes(label), contents, groupType);

        // Groups below the top level are labelled with a form ID (types 1, 6, 8, 9) or grid numbers.
        public Plugin Group(uint label, Action<Plugin> contents, int groupType) => Group(U32(label), contents, groupType);

        private Plugin Group(byte[] label, Action<Plugin> contents, int groupType)
        {
            var inner = new Plugin();
            contents(inner);
            var body = inner.Bytes();
            Write(Encoding.ASCII.GetBytes("GRUP"), U32((uint)(24 + body.Length)), label, U32((uint)groupType), U16(0), U16(0), U32(0), body);
            return this;
        }

        public byte[] Bytes() => [.. output];

        private void Write(params byte[][] parts)
        {
            foreach (var p in parts)
            {
                output.AddRange(p);
            }
        }
    }

    // Field: char[4] type, uint16 size, data.
    private static byte[] Field(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. U16((ushort)data.Length), .. data];

    private static byte[] Z(string s) => [.. Encoding.UTF8.GetBytes(s), 0];

    private static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }

    private static byte[] U16(ushort v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, v);
        return b;
    }

    private static byte[] Header(params string[] masters) =>
        [.. Field("HEDR", new byte[12]), .. masters.SelectMany(m => Field("MAST", Z(m)).Concat(Field("DATA", new byte[8])))];

    private static byte[] Named(string editorId, byte[]? full = null) =>
        [.. Field("EDID", Z(editorId)), .. full is null ? [] : Field("FULL", full)];

    private static (PluginHeader Header, List<NamedRecord> Records) Read(byte[] plugin) =>
        PluginFile.ReadNames(new MemoryStream(plugin));

    [Fact]
    public void The_header_gives_the_masters_and_flags()
    {
        // TES4 flags: 0x1 master, 0x80 localized, 0x200 light (ESL).
        var bytes = new Plugin().Record("TES4", 0, Header("Skyrim.esm", "Update.esm"), flags: 0x1 | 0x80 | 0x200).Bytes();

        var header = PluginFile.ReadHeader(new MemoryStream(bytes));

        Assert.Equal(["Skyrim.esm", "Update.esm"], header.Masters);
        Assert.True(header.IsLocalized);
        Assert.True(header.IsLight);
    }

    [Fact]
    public void Names_are_read_from_plain_compressed_and_large_fields()
    {
        var longName = new string('x', 70000); // over 65535 bytes: needs an XXXX field first
        var bytes = new Plugin()
            .Record("TES4", 0, Header())
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", Z("Iron Sword"))))
            .Group("BOOK", g => g.Record("BOOK", 0x0001AFE4, Named("Book1", Z("The Book")), flags: 0x00040000))
            .Group("MISC", g => g.Record("MISC", 0x0000000F, [.. Field("XXXX", U32((uint)Z(longName).Length)), .. Encoding.ASCII.GetBytes("FULL"), .. U16(0), .. Z(longName)]))
            .Bytes();

        var records = Read(bytes).Records;

        Assert.Equal("Iron Sword", records.Single(r => r.FormId == 0x00012EB7).Name);
        Assert.Equal("IronSword", records.Single(r => r.FormId == 0x00012EB7).EditorId);
        Assert.Equal("The Book", records.Single(r => r.FormId == 0x0001AFE4).Name);
        Assert.Equal(longName, records.Single(r => r.FormId == 0x0000000F).Name);
    }

    [Fact]
    public void Cell_world_and_dialogue_groups_are_skipped()
    {
        var bytes = new Plugin()
            .Record("TES4", 0, Header())
            .Group("CELL", g => g.Record("CELL", 0x0000003C, Named("Cell", Z("A Cell"))).Group("\0\0\0\0", c => c.Record("REFR", 0x100, Named("Ref")), groupType: 6))
            .Group("QUST", g => g.Record("QUST", 0x0003372B, Named("MQ101", Z("Unbound"))))
            .Bytes();

        Assert.Equal(["QUST"], Read(bytes).Records.Select(r => r.Type));
    }

    [Fact]
    public void A_localised_name_is_a_string_id()
    {
        var bytes = new Plugin()
            .Record("TES4", 0, Header(), flags: 0x80)
            .Group("QUST", g => g.Record("QUST", 0x0003372B, Named("MQ101", U32(0x1234))))
            .Bytes();

        var record = Assert.Single(Read(bytes).Records);

        Assert.Null(record.Name);
        Assert.Equal(0x1234u, record.StringId);
    }

    // Quest objective (UESP Mod File Format/QUST): QOBJ int16 index, FNAM int32 flags, NNAM lstring text.
    private static byte[] Objective(short index, byte[] text) =>
        [.. Field("QOBJ", U16((ushort)index)), .. Field("FNAM", U32(0)), .. Field("NNAM", text)];

    [Fact]
    public void Quest_objectives_are_read_with_their_text()
    {
        var bytes = new Plugin()
            .Record("TES4", 0, Header())
            .Group("QUST", g => g.Record("QUST", 0x0003372B, [.. Named("MQ101", Z("Unbound")), .. Objective(10, Z("Follow Hadvar")), .. Objective(-1, Z("Escape"))]))
            .Bytes();

        var record = Assert.Single(Read(bytes).Records);

        Assert.Equal([new QuestObjective(10, "Follow Hadvar", 0), new QuestObjective(-1, "Escape", 0)], record.Objectives);
    }

    [Fact]
    public void Quest_objectives_are_looked_up_and_a_later_quest_record_replaces_them()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("QUST", g => g
                .Record("QUST", 0x0003372B, [.. Named("MQ101", U32(1)), .. Objective(10, U32(2)), .. Objective(20, U32(3))])
                .Record("QUST", 0x00000100, [.. Named("Other", U32(1)), .. Objective(5, U32(2))]))
            .Bytes();
        var update = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x1)
            .Group("QUST", g => g.Record("QUST", 0x00000100, [.. Named("Other"), .. Objective(7, Z("Replaced"))])).Bytes();
        var files = new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            ["Update.esm"] = update,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (1, "Unbound"u8.ToArray()), (2, "Follow Hadvar"u8.ToArray())),
            [@"Strings\Skyrim_English.DLSTRINGS"] = Table(true, (3, "Escape"u8.ToArray())),
        });

        var names = PluginFormNames.Load(["Skyrim.esm", "Update.esm"], [], files);

        Assert.Equal("Follow Hadvar", names.Objective(0x0003372B, 10));
        Assert.Equal("Escape", names.Objective(0x0003372B, 20));
        Assert.Null(names.Objective(0x00000100, 5));
        Assert.Equal("Replaced", names.Objective(0x00000100, 7));
        Assert.Equal(3, names.ObjectiveCount);
    }

    [Fact]
    public void A_DLSTRINGS_file_that_cannot_be_read_leaves_the_plugin_read_with_a_note()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("QUST", g => g.Record("QUST", 0x0003372B, [.. Named("MQ101", U32(1)), .. Objective(10, U32(2)), .. Objective(20, U32(3))]))
            .Bytes();
        var files = new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (1, "Unbound"u8.ToArray()), (2, "Follow Hadvar"u8.ToArray())),
            [@"Strings\Skyrim_English.DLSTRINGS"] = Table(true, (3, "Escape"u8.ToArray()))[..^1], // cut short
        });

        var names = PluginFormNames.Load(["Skyrim.esm"], [], files);

        Assert.Equal(PluginReadResult.Read, Assert.Single(names.Plugins).Result);
        Assert.Equal("Unbound", names.Name(0x0003372B));
        Assert.Equal("Follow Hadvar", names.Objective(0x0003372B, 10));
        Assert.Null(names.Objective(0x0003372B, 20));
        Assert.Contains(names.Problems, p => p.StartsWith(@"Skyrim.esm: Strings\Skyrim_English.DLSTRINGS could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public void A_DLSTRINGS_file_that_cannot_be_read_is_read_and_noted_once()
    {
        var plugin = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("QUST", g => g.Record("QUST", 0x00000100, [.. Named("QuestA", U32(1)), .. Objective(10, U32(2)), .. Objective(20, U32(3))]))
            .Bytes();
        var reads = 0;
        var files = new Counting(new()
        {
            ["Test.esm"] = plugin,
            [@"Strings\Test_English.STRINGS"] = Table(false, (1, "Quest A"u8.ToArray())),
            [@"Strings\Test_English.DLSTRINGS"] = Table(true, (2, "Step A"u8.ToArray()))[..^1], // cut short
        }, name => reads += name.EndsWith(".DLSTRINGS", StringComparison.Ordinal) ? 1 : 0);

        var names = PluginFormNames.Load(["Test.esm"], [], files);

        Assert.Null(names.Objective(0x00000100, 10));
        Assert.Null(names.Objective(0x00000100, 20));
        Assert.Single(names.Problems, p => p.Contains("DLSTRINGS", StringComparison.Ordinal));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void A_name_missing_from_a_strings_file_that_was_read_says_which_string()
    {
        var plugin = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("MISC", g => g.Record("MISC", 0x00000200, Named("ItemA", U32(9)))).Bytes();
        var files = new Files(new() { ["Test.esm"] = plugin, [@"Strings\Test_English.STRINGS"] = Table(false, (1, "Other"u8.ToArray())) });

        var names = PluginFormNames.Load(["Test.esm"], [], files);

        Assert.Equal(PluginReadResult.Read, Assert.Single(names.Plugins).Result);
        Assert.Equal("name string 00000009 is not in its strings file", names.Unnamed(0x00000200)?.Reason);
    }

    private sealed class Counting(Dictionary<string, byte[]> files, Action<string> opened) : IDataFiles
    {
        private readonly Files inner = new(files);

        public Stream? Open(string relativePath)
        {
            opened(relativePath);
            return inner.Open(relativePath);
        }
    }

    [Fact]
    public void A_STRINGS_file_that_cannot_be_read_leaves_the_plugin_read_without_names()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("QUST", g => g.Record("QUST", 0x0003372B, [.. Named("MQ101", U32(1))]))
            .Bytes();
        var files = new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (1, "Unbound"u8.ToArray()))[..^1], // cut short
        });

        var names = PluginFormNames.Load(["Skyrim.esm"], [], files);

        Assert.Equal(PluginReadResult.NoStrings, Assert.Single(names.Plugins).Result);
        Assert.Null(names.Name(0x0003372B));
        Assert.Equal("MQ101 (editor ID)", names.EditorIds.Name(0x0003372B));
        Assert.Contains(names.Problems, p => p.StartsWith(@"Skyrim.esm: Strings\Skyrim_English.STRINGS could not be read", StringComparison.Ordinal));
    }

    // A map marker reference (layout from xEdit's REFR "Map Marker"): NAME base, XMRK (empty), FNAM
    // flags (uint8), FULL name, TNAM type (uint8, unused byte), DATA position and rotation (6 floats).
    private static byte[] Marker(byte[] full, float x, float y, float z = 0) =>
        [.. Field("NAME", U32(0x10)), .. Field("XMRK", []), .. Field("FNAM", [1]), .. Field("FULL", full), .. Field("TNAM", [2, 0]), .. Field("DATA", Floats(x, y, z, 0, 0, 0))];

    private static byte[] Floats(params float[] values) =>
        [.. values.SelectMany(v => { var b = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(b, v); return b; })];

    // WRLD top group → WRLD record, then its world children (type 1, labelled with the world): the
    // persistent cell, its cell children (6) holding persistent (8) and temporary (9) children, then
    // exterior cell blocks (4). Group types from UESP.
    private static Plugin World(Plugin p, uint world, Action<Plugin> persistent, Action<Plugin>? temporary = null, Action<Plugin>? block = null) =>
        p.Group("WRLD", w => w
            .Record("WRLD", world, Named("Tamriel", Z("Skyrim")))
            .Group(world, c => c
                .Record("CELL", 0x00000D74, [])
                .Group(0x00000D74, cc => cc
                    .Group(0x00000D74, persistent, groupType: 8)
                    .Group(0x00000D74, temporary ?? (_ => { }), groupType: 9), groupType: 6)
                .Group(0x00000000, block ?? (_ => { }), groupType: 4), groupType: 1));

    [Fact]
    public void Map_markers_are_read_from_a_worlds_persistent_references_only()
    {
        var bytes = World(new Plugin().Record("TES4", 0, Header()), 0x0000003C,
            persistent: g => g
                .Record("REFR", 0x0001620C, Marker(Z("Whiterun"), 20000.5f, -10000f))
                .Record("REFR", 0x00000999, [.. Named("NotAMarker"), .. Field("DATA", Floats(1, 2, 3, 0, 0, 0))])
                .Record("ACHR", 0x00000998, Named("SomeActor")),
            temporary: g => g.Record("REFR", 0x00000777, Marker(Z("Temporary"), 1, 1)),
            block: g => g.Record("REFR", 0x00000778, Marker(Z("In a block"), 1, 1)))
            .Group("QUST", g => g.Record("QUST", 0x0003372B, Named("MQ101", Z("Unbound"))))
            .Bytes();

        var records = Read(bytes).Records;

        Assert.Equal(["WRLD", "REFR", "QUST"], records.Select(r => r.Type));
        var marker = records.Single(r => r.Type == "REFR");
        Assert.Equal(("Whiterun", 0x0001620Cu), (marker.Name, marker.FormId));
        Assert.Equal(new PlacedMarker(0x3C, 20000.5f, -10000f, 0), marker.Marker);
    }

    [Fact]
    public void A_locations_marker_reference_is_read_renumbered_and_replaced_by_a_later_plugin()
    {
        // UESP, LCTN: MNAM is the "World Location Marker Ref", a REFR form ID.
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1)
            .Group("LCTN", g => g
                .Record("LCTN", 0x00018A5D, [.. Named("BleakFallsBarrowLocation", Z("Bleak Falls Barrow")), .. Field("MNAM", U32(0x0001620C))])
                .Record("LCTN", 0x00018A5E, [.. Named("Embershard", Z("Embershard")), .. Field("MNAM", U32(0x0001620F))])
                .Record("LCTN", 0x00018A5F, [.. Named("Short", Z("Short")), .. Field("MNAM", [1, 2])])) // too short: no marker
            .Bytes();
        var update = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x1)
            .Group("LCTN", g => g
                .Record("LCTN", 0x00018A5E, Named("Embershard", Z("Embershard"))) // the override has no marker
                .Record("LCTN", 0x01000200, [.. Named("NewPlace", Z("New Place")), .. Field("MNAM", U32(0x01000123))]))
            .Bytes();
        var names = PluginFormNames.Load(["Skyrim.esm", "Update.esm"], [], new Files(new() { ["Skyrim.esm"] = skyrim, ["Update.esm"] = update }));

        Assert.Equal(0x0001620Cu, names.LocationMarker(0x00018A5D));
        Assert.Null(names.LocationMarker(0x00018A5E));
        Assert.Null(names.LocationMarker(0x00018A5F));
        Assert.Equal(0x01000123u, names.LocationMarker(0x01000200));
    }

    [Fact]
    public void Map_markers_are_renumbered_and_a_later_plugin_moves_them()
    {
        var skyrim = World(new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80), 0x0000003C,
            g => g.Record("REFR", 0x0001620C, Marker(U32(5), 100, 200)).Record("REFR", 0x0001620F, Marker(U32(6), 300, 400))).Bytes();
        var update = World(new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x1), 0x0000003C,
            g => g.Record("REFR", 0x0001620F, Marker(Z("Moved"), 350, 450)).Record("REFR", 0x01000123, Marker(Z("New"), 1, 2))).Bytes();
        var files = new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            ["Update.esm"] = update,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (5, "Whiterun"u8.ToArray()), (6, "Riverwood"u8.ToArray())),
        });

        var names = PluginFormNames.Load(["Skyrim.esm", "Update.esm"], [], files);

        Assert.Equal((0x3Cu, 100d, 200d), names.MarkerPosition(0x0001620C));
        Assert.Equal((0x3Cu, 350d, 450d), names.MarkerPosition(0x0001620F));
        Assert.Equal((0x3Cu, 1d, 2d), names.MarkerPosition(0x01000123));
        Assert.Equal("Whiterun", names.Name(0x0001620C));
        Assert.Equal("Moved", names.Name(0x0001620F));
        Assert.Equal(3, names.MarkerCount);
    }

    // String table: uint32 count, uint32 data size, count × (uint32 ID, uint32 offset from the start
    // of the string data), then the data.
    private static byte[] Table(bool lengthPrefixed, params (uint Id, byte[] Text)[] strings)
    {
        var data = new MemoryStream();
        var directory = new List<byte>();
        foreach (var (id, text) in strings)
        {
            directory.AddRange(U32(id));
            directory.AddRange(U32((uint)data.Length));
            if (lengthPrefixed)
            {
                data.Write(U32((uint)text.Length + 1)); // the length counts the terminating zero
            }

            data.Write([.. text, 0]);
        }

        return [.. U32((uint)strings.Length), .. U32((uint)data.Length), .. directory, .. data.ToArray()];
    }

    [Fact]
    public void String_tables_are_read_in_both_layouts()
    {
        var plain = StringTable.Read(Table(false, (7, "Iron Sword"u8.ToArray()), (9, "Unbound"u8.ToArray())), lengthPrefixed: false);
        var prefixed = StringTable.Read(Table(true, (3, "A long journal entry."u8.ToArray())), lengthPrefixed: true);

        Assert.Equal("Iron Sword", plain[7]);
        Assert.Equal("Unbound", plain[9]);
        Assert.Equal("A long journal entry.", prefixed[3]);
        Assert.Equal(@"Strings\Skyrim_English.STRINGS", StringTable.FileName("Skyrim.esm", "English"));
    }

    [Fact]
    public void Text_is_UTF8_unless_that_fails_then_Windows_1252()
    {
        Assert.Equal("Dúnmeth", StringTable.Text("Dúnmeth"u8)); // valid UTF-8
        Assert.Equal("Ysgramor’s Tomb", StringTable.Text([.. "Ysgramor"u8, 0x92, .. "s Tomb"u8])); // 0x92 is ’ in Windows-1252
    }

    private sealed class Files(Dictionary<string, byte[]> files) : IDataFiles
    {
        public Stream? Open(string relativePath) =>
            files.FirstOrDefault(f => string.Equals(f.Key, relativePath, StringComparison.OrdinalIgnoreCase)).Value is { } b ? new MemoryStream(b) : null;
    }

    // Item records' DATA layouts, from UESP's Skyrim mod file format pages (WEAP, ARMO, AMMO, BOOK, ALCH, LIGH, MISC).
    [Fact]
    public void Item_records_give_their_inventory_group_value_and_weight()
    {
        byte[] ValueWeight(uint value, float weight) => [.. U32(value), .. Floats(weight)];
        byte[] Light(uint flags) => [.. new byte[12], .. U32(flags), .. new byte[24], .. ValueWeight(2, 1)];
        var bytes = new Plugin()
            .Record("TES4", 0, Header())
            .Group("WEAP", g => g.Record("WEAP", 0x12EB7, [.. Named("IronSword", Z("Iron Sword")), .. Field("DATA", [.. ValueWeight(25, 9), .. U16(7)])]))
            .Group("ARMO", g => g.Record("ARMO", 0x12E4D, [.. Named("ArmorIronCuirass", Z("Iron Armor")), .. Field("DATA", ValueWeight(125, 30))]))
            .Group("AMMO", g => g
                .Record("AMMO", 0x1397D, [.. Named("IronArrow", Z("Iron Arrow")), .. Field("DATA", [.. U32(0x3BE11), .. U32(0), .. Floats(8), .. ValueWeight(1, 0.1f)])])
                .Record("AMMO", 0x1397E, [.. Named("OldArrow", Z("Old Arrow")), .. Field("DATA", [.. U32(0x3BE11), .. U32(0), .. Floats(8), .. U32(1)])]))
            .Group("BOOK", g => g.Record("BOOK", 0x1AFE4, [.. Named("Book1", Z("The Book")), .. Field("DATA", [1, 0, 0, 0, .. U32(14), .. ValueWeight(50, 1)])]))
            .Group("ALCH", g => g
                .Record("ALCH", 0x3EADE, [.. Named("Potion", Z("Potion of Healing")), .. Field("DATA", Floats(0.5f)), .. Field("ENIT", [.. U32(0), .. U32(0), .. new byte[12]])])
                .Record("ALCH", 0x64B3F, [.. Named("Cabbage", Z("Cabbage")), .. Field("DATA", Floats(0.25f)), .. Field("ENIT", [.. U32(2), .. U32(0x1 | 0x2), .. new byte[12]])]))
            .Group("LIGH", g => g
                .Record("LIGH", 0x1D4EC, [.. Named("Torch01", Z("Torch")), .. Field("DATA", Light(0x2))])
                .Record("LIGH", 0x1D4ED, [.. Named("Candle", Z("Candle")), .. Field("DATA", Light(0))]))
            .Group("MISC", g => g.Record("MISC", 0xF, [.. Named("Gold001", Z("Gold")), .. Field("DATA", [1, 2, 3])])) // too short: no item
            .Bytes();

        var items = Read(bytes).Records.ToDictionary(r => r.FormId, r => r.Item);

        Assert.Equal(new ItemInfo(ItemGroup.Weapons, 25, 9), items[0x12EB7]);
        Assert.Equal(new ItemInfo(ItemGroup.Apparel, 125, 30), items[0x12E4D]);
        Assert.Equal(new ItemInfo(ItemGroup.Weapons, 1, 0.1f), items[0x1397D]); // SSE: 20 bytes
        Assert.Equal(new ItemInfo(ItemGroup.Weapons, 1, null), items[0x1397E]); // Oldrim: 16 bytes, no weight
        Assert.Equal(new ItemInfo(ItemGroup.Books, 50, 1), items[0x1AFE4]);
        Assert.Equal(new ItemInfo(ItemGroup.Potions, null, 0.5f), items[0x3EADE]); // value worked out by the game
        Assert.Equal(new ItemInfo(ItemGroup.Food, 2, 0.25f), items[0x64B3F]); // food flag, manual value
        Assert.Equal(new ItemInfo(ItemGroup.Misc, 2, 1), items[0x1D4EC]); // a torch can be carried
        Assert.Null(items[0x1D4ED]);
        Assert.Null(items[0xF]);
    }

    [Fact]
    public void Ingredient_effects_come_from_the_EFID_fields_in_order_named_by_their_MGEF_records()
    {
        // Each effect is an EFID (MGEF form ID) then an EFIT (float magnitude, uint32 area, uint32 duration).
        byte[] Effect(uint mgef) => [.. Field("EFID", U32(mgef)), .. Field("EFIT", [.. Floats(1), .. U32(0), .. U32(0)])];
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1)
            .Group("MGEF", g => g
                .Record("MGEF", 0x0003EB15, Named("EffectA", Z("Effect A")))
                .Record("MGEF", 0x0003EAF3, Named("EffectB", Z("Effect B")))
                .Record("MGEF", 0x00073F2B, Named("EffectC", Z("Effect C"))))
            .Group("INGR", g => g.Record("INGR", 0x0004B0BA, [
                .. Named("Ingredient", Z("Ingredient")), .. Effect(0x0003EB15), .. Effect(0x0003EAF3), .. Effect(0x00073F2B), .. Effect(0x00099999)]))
            .Bytes();
        // A later plugin's override replaces the whole list (master index 0 = Skyrim.esm).
        var patch = new Plugin().Record("TES4", 0, Header("Skyrim.esm"))
            .Group("INGR", g => g.Record("INGR", 0x0004B0BA, [.. Named("Ingredient", Z("Ingredient")), .. Effect(0x0003EAF3)]))
            .Bytes();

        var records = Read(skyrim).Records.ToDictionary(r => r.FormId);
        Assert.Equal([0x0003EB15u, 0x0003EAF3, 0x00073F2B, 0x00099999], records[0x0004B0BA].Effects);
        Assert.Empty(records[0x0003EB15].Effects); // only INGR records list effects

        var files = new Files(new() { ["Skyrim.esm"] = skyrim, ["Patch.esp"] = patch });
        var names = PluginFormNames.Load(["Skyrim.esm"], [], files);
        Assert.Equal(["Effect A", "Effect B", "Effect C", "00099999"], names.Effects(0x0004B0BA)!); // no MGEF: hex
        Assert.Null(names.Effects(0x0003EB15));
        Assert.Equal(1, names.IngredientCount);
        Assert.Equal(["Effect B"], PluginFormNames.Load(["Skyrim.esm", "Patch.esp"], [], files).Effects(0x0004B0BA)!);
    }

    [Fact]
    public void An_EFID_field_that_is_not_four_bytes_is_a_decode_error()
    {
        var bytes = new Plugin().Record("TES4", 0, Header())
            .Group("INGR", g => g.Record("INGR", 1, [.. Named("Bad", Z("Bad")), .. Field("EFID", [1, 2])])).Bytes();

        Assert.Throws<DecodeException>(() => Read(bytes));
    }

    [Fact]
    public void Form_IDs_are_renumbered_for_the_saves_load_order()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", U32(1)))).Bytes();
        // Update.esm overrides a Skyrim.esm record (master index 0) and adds its own (index 1 = itself).
        var update = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x1)
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", Z("Iron Sword (Update)"))).Record("WEAP", 0x01000ABC, Named("New", Z("New Sword")))).Bytes();
        // A light plugin's own records keep their low 12 bits under FE + its light index.
        var light = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x200)
            .Group("ARMO", g => g.Record("ARMO", 0x01000801, Named("CC", Z("Light Armour")))).Bytes();
        var files = new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            ["Update.esm"] = update,
            ["ccLight.esl"] = light,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (1, "Iron Sword"u8.ToArray())),
        });

        var names = PluginFormNames.Load(["Skyrim.esm", "Update.esm", "Missing.esp"], ["ccOther.esl", "ccLight.esl"], files);

        Assert.Equal("Iron Sword (Update)", names.Name(0x00012EB7)); // the later plugin wins
        Assert.Equal("New Sword", names.Name(0x01000ABC));
        Assert.Equal("Light Armour", names.Name(0xFE001801));
        Assert.Null(names.Name(0xFE000801));
        Assert.Contains(names.Problems, p => p.StartsWith("Missing.esp", StringComparison.Ordinal));
        Assert.Contains(names.Problems, p => p.StartsWith("ccOther.esl", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plugin_cache_reads_each_plugin_once_and_renumbers_it_for_each_load_order()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1 | 0x80)
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", U32(1)))).Bytes();
        var light = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x200)
            .Group("ARMO", g => g.Record("ARMO", 0x01000801, Named("CC", Z("Light Armour")))).Bytes();
        var files = new CountingFiles(new Files(new()
        {
            ["Skyrim.esm"] = skyrim,
            ["ccLight.esl"] = light,
            [@"Strings\Skyrim_English.STRINGS"] = Table(false, (1, "Iron Sword"u8.ToArray())),
        }));
        var cache = new PluginCache();

        // As in two saves of one character: a light plugin added later moves ccLight.esl from FE000 to FE001.
        var before = PluginFormNames.Load(["Skyrim.esm"], ["ccLight.esl"], files, cache: cache);
        var after = PluginFormNames.Load(["Skyrim.esm"], ["ccNew.esl", "ccLight.esl"], files, cache: cache);

        Assert.Equal("Light Armour", before.Name(0xFE000801));
        Assert.Equal("Light Armour", after.Name(0xFE001801));
        Assert.Null(after.Name(0xFE000801));
        Assert.Equal("Iron Sword", after.Name(0x00012EB7)); // the strings were looked up when Skyrim.esm was read
        Assert.Equal(1, files.Opened("Skyrim.esm"));
        Assert.Equal(1, files.Opened(@"Strings\Skyrim_English.STRINGS"));
        Assert.Equal(1, files.Opened("ccLight.esl"));
        Assert.Equal(1, after.Plugins.Single(p => p.Name == "ccLight.esl").Index);
        Assert.Contains(after.Problems, p => p.StartsWith("ccNew.esl: not in the Data folder", StringComparison.Ordinal));
        Assert.Equal(before.Problems.Count + 1, after.Problems.Count);
    }

    [Fact]
    public void A_plugin_that_failed_to_read_is_not_kept()
    {
        var files = new CountingFiles(new Files(new() { ["Bad.esp"] = "GRUP"u8.ToArray().Concat(new byte[40]).ToArray() }));
        var cache = new PluginCache();

        Assert.Equal(PluginReadResult.Failed, PluginFormNames.Load(["Bad.esp"], [], files, cache: cache).Plugins[0].Result);
        Assert.Equal(PluginReadResult.Failed, PluginFormNames.Load(["Bad.esp"], [], files, cache: cache).Plugins[0].Result);

        Assert.Equal(2, files.Opened("Bad.esp")); // tried again: the failure may have been passing (a locked file)
        Assert.Equal(0, cache.Count);
    }

    private sealed class CountingFiles(IDataFiles inner) : IDataFiles
    {
        private readonly Dictionary<string, int> opened = new(StringComparer.OrdinalIgnoreCase);

        public int Opened(string relativePath) => opened.GetValueOrDefault(relativePath);

        public Stream? Open(string relativePath)
        {
            opened[relativePath] = Opened(relativePath) + 1;
            return inner.Open(relativePath);
        }
    }

    [Fact]
    public void A_localised_plugin_without_its_strings_is_reported()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x81)
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", U32(1)))).Bytes();

        var names = PluginFormNames.Load(["Skyrim.esm"], [], new Files(new() { ["Skyrim.esm"] = skyrim }));

        Assert.Null(names.Name(0x00012EB7));
        Assert.Contains("Skyrim_English.STRINGS", Assert.Single(names.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_plugin_reports_what_was_read_and_records_without_a_name_are_kept_for_diagnostics()
    {
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1)
            .Group("WEAP", g => g.Record("WEAP", 0x00012EB7, Named("IronSword", Z("Iron Sword"))).Record("WEAP", 0x00012EB8, Named("NoName"))).Bytes();
        var localised = new Plugin().Record("TES4", 0, Header("Skyrim.esm"), flags: 0x81)
            .Group("MISC", g => g.Record("MISC", 0x01000801, Named("Loc", U32(7)))).Bytes();
        var files = new Files(new() { ["Skyrim.esm"] = skyrim, ["Loc.esm"] = localised, ["Bad.esp"] = "GRUP"u8.ToArray().Concat(new byte[40]).ToArray() });

        var names = PluginFormNames.Load(["Skyrim.esm", "Loc.esm", "Missing.esp", "Bad.esp"], [], files);

        Assert.Equal(
            [("Skyrim.esm", PluginReadResult.Read, 2, 1), ("Loc.esm", PluginReadResult.NoStrings, 1, 0), ("Missing.esp", PluginReadResult.Missing, 0, 0), ("Bad.esp", PluginReadResult.Failed, 0, 0)],
            names.Plugins.Select(p => (p.Name, p.Result, p.Records, p.Named)));
        Assert.Equal([0, 1, 2, 3], names.Plugins.Select(p => p.Index));
        Assert.Equal([false, true, false, false], names.Plugins.Select(p => p.Localized));
        Assert.Equal(new UnnamedRecord("WEAP", "NoName", "Skyrim.esm", "the record has no name (FULL) field"), names.Unnamed(0x00012EB8));
        Assert.Equal("its strings file is missing or unreadable", names.Unnamed(0x01000801)?.Reason);
        Assert.Null(names.Unnamed(0x00012EB7)); // named
        Assert.Null(names.Unnamed(0x00099999)); // not read at all

        // The last resort shows the editor ID, marked; named and unknown forms get nothing from it.
        Assert.Equal("NoName (editor ID)", names.EditorIds.Name(0x00012EB8));
        Assert.Equal("Loc (editor ID)", names.EditorIds.Name(0x01000801));
        Assert.Null(names.EditorIds.Name(0x00012EB7));
        Assert.Null(names.EditorIds.Name(0x00099999));
    }

    public static TheoryData<string, byte[]> Malformed()
    {
        var good = new Plugin().Record("TES4", 0, Header()).Group("WEAP", g => g.Record("WEAP", 1, Named("A", Z("B")))).Bytes();
        var compressed = new Plugin().Record("TES4", 0, Header()).Group("WEAP", g => g.Record("WEAP", 1, Named("A", Z("B")), flags: 0x00040000)).Bytes();
        compressed[^3] ^= 0xFF; // corrupt the zlib stream
        var smallGroup = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(smallGroup.AsSpan(good.Length - 24 - Named("A", Z("B")).Length - 24 + 4), 8);
        return new()
        {
            { "not a plugin", "GRUP"u8.ToArray().Concat(new byte[40]).ToArray() },
            { "cut short", good[..^5] },
            { "cut short in a top-level header", [.. good, .. "GRUP"u8, 1, 2, 3, 4] }, // not a clean end of file
            { "bad zlib", compressed },
            { "group smaller than its header", smallGroup },
            { "field past the record", new Plugin().Record("TES4", 0, [.. Encoding.ASCII.GetBytes("MAST"), .. U16(200), 1, 2]).Bytes() },
            { "QOBJ not 2 bytes", new Plugin().Record("TES4", 0, Header()).Group("QUST", g => g.Record("QUST", 1, Field("QOBJ", new byte[3]))).Bytes() },
            { "marker DATA too short", World(new Plugin().Record("TES4", 0, Header()), 0x3C, g => g.Record("REFR", 1, [.. Field("XMRK", []), .. Field("DATA", new byte[8])])).Bytes() },
            { "group longer than its parent", Nested() },
            { "huge record", [.. "TES4"u8, .. U32(0x7FFFFFFF), .. new byte[16]] },
        };
    }

    // A WRLD top group whose world-children group claims more bytes than the top group holds.
    private static byte[] Nested()
    {
        var bytes = World(new Plugin().Record("TES4", 0, Header()), 0x3C, g => g.Record("REFR", 1, Marker(Z("A"), 1, 1))).Bytes();
        var tes4 = 24 + Header().Length;
        var wrld = 24 + Named("Tamriel", Z("Skyrim")).Length;
        var child = tes4 + 24 + wrld; // the type 1 group's header
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(child + 4), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(child + 4)) + 100);
        return bytes;
    }

    [Fact]
    public void A_four_byte_name_in_a_plugin_without_strings_files_is_text_not_a_string_ID()
    {
        // Only a localised plugin holds string IDs; here "Axe" and its zero are the four bytes.
        var (_, records) = Read(new Plugin().Record("TES4", 0, Header()).Group("WEAP", g => g.Record("WEAP", 1, Named("Axe01", Z("Axe")))).Bytes());

        Assert.Equal(("Axe", 0u), (records.Single().Name, records.Single().StringId));
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_damaged_plugin_is_a_DecodeException(string what, byte[] bytes)
    {
        Assert.NotNull(what);
        Assert.Throws<DecodeException>(() => Read(bytes));
    }

    [Fact]
    public void A_damaged_string_table_is_a_DecodeException()
    {
        var table = Table(false, (1, "abc"u8.ToArray()));
        Assert.Throws<DecodeException>(() => StringTable.Read(table[..^1], lengthPrefixed: false)); // no terminator
        Assert.Throws<DecodeException>(() => StringTable.Read(table, lengthPrefixed: true)); // length runs past the data
        Assert.Throws<DecodeException>(() => StringTable.Read([.. U32(1000), .. U32(0)], lengthPrefixed: false));

        // An entry whose offset is past the end of the string data, not just at it.
        byte[] past = [.. U32(1), .. U32(1), .. U32(5), .. U32(10), 0];
        Assert.Throws<DecodeException>(() => StringTable.Read(past, lengthPrefixed: false));
        Assert.Throws<DecodeException>(() => StringTable.Read(past, lengthPrefixed: true));
    }

    // One string: count 1, data size, directory (ID, offset 0), then the string data as given.
    private static byte[] OneString(byte[] data) => [.. U32(1), .. U32((uint)data.Length), .. U32(5), .. U32(0), .. data];

    [Fact]
    public void An_empty_string_is_read_in_both_layouts()
    {
        Assert.Equal("", StringTable.Read(OneString([0]), lengthPrefixed: false)[5]);
        Assert.Equal("", StringTable.Read(OneString(U32(0)), lengthPrefixed: true)[5]); // no zero to strip
        Assert.Equal("ab", StringTable.Read(OneString([.. U32(2), .. "ab"u8]), lengthPrefixed: true)[5]); // nor here
        Assert.Equal("ab", StringTable.Read(OneString([.. U32(3), .. "ab"u8, 0]), lengthPrefixed: true)[5]);
    }

    [Fact]
    public void A_plain_string_without_its_zero_or_past_the_data_is_a_DecodeException()
    {
        Assert.Throws<DecodeException>(() => StringTable.Read(OneString("ab"u8.ToArray()), lengthPrefixed: false)); // no zero
        Assert.Throws<DecodeException>(() => StringTable.Read(OneString([]), lengthPrefixed: false)); // starts at the end of the data
    }

    [Theory]
    [InlineData(new byte[] { 1, 0 })] // under 4 bytes left for the length
    [InlineData(new byte[] { 3, 0, 0, 0, 0x61 })] // the length runs 2 bytes past the data
    public void A_length_prefixed_string_past_the_data_is_a_DecodeException(byte[] data)
    {
        Assert.Throws<DecodeException>(() => StringTable.Read(OneString(data), lengthPrefixed: true));
    }

    // A record written by hand, for record headers the Plugin writer will not produce.
    private static byte[] RawRecord(string type, uint flags, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(type), .. U32((uint)data.Length), .. U32(flags), .. U32(1), .. new byte[8], .. data];

    private static byte[] Zlib(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return packed.ToArray();
    }

    public static TheoryData<string, byte[], string> MalformedWithReason()
    {
        var tes4 = new Plugin().Record("TES4", 0, Header()).Bytes();
        var record = new Plugin().Record("WEAP", 1, Named("A", Z("B"))).Bytes();
        byte[] Top(string label, uint size, byte[] body) => [.. tes4, .. "GRUP"u8, .. U32(size), .. Encoding.ASCII.GetBytes(label), .. U32(0), .. new byte[8], .. body];
        byte[] Compressed(byte[] data) => Top("WEAP", (uint)(24 + 24 + data.Length), RawRecord("WEAP", 0x00040000, data));
        return new()
        {
            { "record past its group", Top("WEAP", (uint)(24 + record.Length - 1), record), "WEAP record runs past the end of its group" },
            { "compressed, no size", Compressed([1, 2]), "compressed WEAP record has no size" },
            { "compressed, huge size", Compressed([.. U32(uint.MaxValue), .. Zlib([1])]), "compressed WEAP record claims" },
            { "compressed, longer than stated", Compressed([.. U32(1), .. Zlib(Named("A", Z("B")))]), "longer than its stated 1 bytes" },
            { "skipped group past the end", Top("CELL", 24 + 1000, []), "group runs past the end of the plugin" },
            {
                "placed reference outside a world's children",
                new Plugin().Record("TES4", 0, Header()).Group("WRLD", g => g.Record("REFR", 1, Marker(Z("A"), 1, 1))).Bytes(),
                "outside any world's children"
            },
        };
    }

    [Theory]
    [MemberData(nameof(MalformedWithReason))]
    public void A_damaged_plugin_is_a_DecodeException_that_says_why(string what, byte[] bytes, string message)
    {
        Assert.NotNull(what);
        var e = Assert.Throws<DecodeException>(() => Read(bytes));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    /// <summary>A stream that cannot seek, as a browser file or a network download would be.</summary>
    private sealed class ForwardOnly(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void A_plugin_reads_from_a_stream_that_cannot_seek_skipping_groups_by_reading()
    {
        // A CELL group larger than the skip buffer (64 KB), then a record to read after it.
        var bytes = new Plugin().Record("TES4", 0, Header())
            .Group("CELL", g => g.Record("CELL", 2, new byte[70_000]))
            .Group("WEAP", g => g.Record("WEAP", 1, Named("IronSword", Z("Iron Sword"))))
            .Bytes();

        using var whole = new ForwardOnly(bytes);
        var (_, records) = PluginFile.ReadNames(whole);
        Assert.Equal("IronSword", Assert.Single(records).EditorId);

        var full = new Plugin().Record("TES4", 0, Header()).Group("CELL", g => g.Record("CELL", 2, new byte[100])).Bytes();
        using var cut = new ForwardOnly(full.AsSpan(0, full.Length - 50).ToArray());
        var e = Assert.Throws<DecodeException>(() => PluginFile.ReadNames(cut));
        Assert.Contains("group runs past the end of the plugin", e.Message, StringComparison.Ordinal);
    }

    // DATA layouts from UESP's Skyrim mod file format pages: SCRL, INGR and KEYM hold value (uint32) then weight (float).
    [Theory]
    [InlineData("SCRL", ItemGroup.Scrolls)]
    [InlineData("INGR", ItemGroup.Ingredients)]
    [InlineData("KEYM", ItemGroup.Keys)]
    [InlineData("SLGM", ItemGroup.Misc)]
    public void Scrolls_ingredients_keys_and_soul_gems_give_value_and_weight(string type, ItemGroup group)
    {
        byte[] data = [.. U32(30), .. Floats(0.5f)];
        Assert.Equal(new ItemInfo(group, 30, 0.5f), PluginFile.ItemData(type, data, []));
        Assert.Null(PluginFile.ItemData(type, data.AsSpan(0, 7), [])); // too short: no item
    }

    [Fact]
    public void Records_that_are_not_items_give_no_item_data()
    {
        Assert.Null(PluginFile.ItemData("ALCH", [1, 2, 3], [])); // no weight
        Assert.Null(PluginFile.ItemData("NPC_", [.. U32(30), .. Floats(0.5f)], []));
    }

    [Fact]
    public void A_later_plugins_item_data_replaces_the_earlier_and_records_of_unloaded_masters_are_left_out()
    {
        byte[] Armour(uint value) => [.. Named("ArmorIronCuirass", Z("Iron Armor")), .. Field("DATA", [.. U32(value), .. Floats(30)])];
        var skyrim = new Plugin().Record("TES4", 0, Header(), flags: 0x1)
            .Group("ARMO", g => g.Record("ARMO", 0x00012E4D, Armour(125))).Bytes();
        // Master 0 is Skyrim.esm; master 1 (Dawnguard.esm) is not in the load order.
        var patch = new Plugin().Record("TES4", 0, Header("Skyrim.esm", "Dawnguard.esm"))
            .Group("ARMO", g => g.Record("ARMO", 0x00012E4D, Armour(200)).Record("ARMO", 0x01000801, Armour(5))).Bytes();
        var files = new Files(new() { ["Skyrim.esm"] = skyrim, ["Patch.esp"] = patch });

        var names = PluginFormNames.Load(["Skyrim.esm", "Patch.esp"], [], files);

        Assert.Equal(new ItemInfo(ItemGroup.Apparel, 200, 30), names.Item(0x00012E4D));
        Assert.Equal(1, names.ItemCount);
        Assert.Equal(1, names.Count);
        Assert.Null(names.Item(0x01000801));
        Assert.Null(names.Name(0x01000801));
    }

    [Theory]
    [InlineData("Survival_PlayerTalkingQuest (editor ID)", true)]
    [InlineData("ModPerk (editor ID) r2", true)]
    [InlineData("Potion of Fire (editor ID)", false)] // a space before the suffix: a label, not an editor ID (heuristic)
    [InlineData("Survival_PlayerTalkingQuest", false)]
    [InlineData("ModPerk (editor ID) r", false)]
    [InlineData(null, false)]
    public void An_editor_ID_shown_for_a_missing_name_is_recognised(string? name, bool expected) =>
        Assert.Equal(expected, PluginFormNames.IsEditorIdName(name));
}
