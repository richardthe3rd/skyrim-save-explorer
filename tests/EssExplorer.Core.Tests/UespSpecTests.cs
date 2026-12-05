using System.Reflection;
using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Tests.EssBuild;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Spec tests: every expected value is typed from UESP, not taken from the decoder (port of the
/// Python tests/test_uesp_spec.py, written after the 28 Nov test review found that tests importing
/// the decoder's own constants and tables move with a wrong constant instead of catching it).
/// </summary>
/// <remarks>
/// Sources (UESP wiki, wikitext read 28 Nov 2026): Skyrim Mod:Save File Format (header, change
/// form header, type index list); Skyrim Mod:ChangeFlags (flag values, initial type rules and sizes,
/// ACBS/AIDT/DNAM sizes 24/20/52); Skyrim Mod:NPC ChangeForm; Save File Format/QUST Changeform;
/// Save File Format/REFR Changeform; Save File Format/Effects, /Misc Stats; File Format Conventions
/// (wstring is Windows-1252). Flags are hex literals and change form types their UESP index. Bodies
/// are written byte by byte in UESP's order with every optional part present and distinct values,
/// so a part out of place, a wrong width or a wrong signedness misaligns the body or changes a value.
/// </remarks>
public class UespSpecTests
{
    private static readonly DecodeContext Ctx = new(new RefIdResolver([]));

    private static string J(object? value) => JsonOut.Dumps(value, null);

    /// <summary>Expected JSON written with single quotes, to keep the literals readable.</summary>
    private static string Q(string json) => json.Replace('\'', '"');

    // UESP ChangeFlags "All Change Flags (As of SkyrimSE 1.5.97)", plus the REFR, QUST and NPC
    // change form pages, which agree with it.
    private static readonly Dictionary<string, uint> UespFlags = new()
    {
        ["CHANGE_FORM_FLAGS"] = 0x00000001,
        ["CHANGE_REFR_MOVE"] = 0x00000002,
        ["CHANGE_REFR_HAVOK_MOVE"] = 0x00000004,
        ["CHANGE_REFR_CELL_CHANGED"] = 0x00000008,
        ["CHANGE_REFR_SCALE"] = 0x00000010,
        ["CHANGE_REFR_INVENTORY"] = 0x00000020,
        ["CHANGE_REFR_EXTRA_OWNERSHIP"] = 0x00000040,
        ["CHANGE_REFR_BASEOBJECT"] = 0x00000080,
        ["CHANGE_REFR_PROMOTED"] = 0x02000000,
        ["CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN"] = 0x04000000,
        ["CHANGE_REFR_LEVELED_INVENTORY"] = 0x08000000,
        ["CHANGE_REFR_ANIMATION"] = 0x10000000,
        ["CHANGE_REFR_EXTRA_ENCOUNTER_ZONE"] = 0x20000000,
        ["CHANGE_REFR_EXTRA_CREATED_ONLY"] = 0x40000000,
        ["CHANGE_REFR_EXTRA_GAME_ONLY"] = 0x80000000,
        ["CHANGE_OBJECT_EXTRA_ITEM_DATA"] = 0x00000400,
        ["CHANGE_OBJECT_EXTRA_AMMO"] = 0x00000800,
        ["CHANGE_OBJECT_EXTRA_LOCK"] = 0x00001000,
        ["CHANGE_DOOR_EXTRA_TELEPORT"] = 0x00020000,
        ["CHANGE_OBJECT_EMPTY"] = 0x00200000,
        ["CHANGE_OBJECT_OPEN_DEFAULT_STATE"] = 0x00400000,
        ["CHANGE_OBJECT_OPEN_STATE"] = 0x00800000,
        ["CHANGE_ACTOR_LIFESTATE"] = 0x00000400,
        ["CHANGE_ACTOR_EXTRA_PACKAGE_DATA"] = 0x00000800,
        ["CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER"] = 0x00001000,
        ["CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS"] = 0x00020000,
        ["CHANGE_ACTOR_LEVELED_ACTOR"] = 0x00040000,
        ["CHANGE_ACTOR_DISPOSITION_MODIFIERS"] = 0x00080000,
        ["CHANGE_ACTOR_TEMP_MODIFIERS"] = 0x00100000,
        ["CHANGE_ACTOR_DAMAGE_MODIFIERS"] = 0x00200000,
        ["CHANGE_ACTOR_OVERRIDE_MODIFIERS"] = 0x00400000,
        ["CHANGE_ACTOR_PERMANENT_MODIFIERS"] = 0x00800000,
        ["CHANGE_ACTOR_BASE_DATA"] = 0x00000002,
        ["CHANGE_ACTOR_BASE_ATTRIBUTES"] = 0x00000004,
        ["CHANGE_ACTOR_BASE_AIDATA"] = 0x00000008,
        ["CHANGE_ACTOR_BASE_SPELLLIST"] = 0x00000010,
        ["CHANGE_ACTOR_BASE_FULLNAME"] = 0x00000020,
        ["CHANGE_ACTOR_BASE_FACTIONS"] = 0x00000040,
        ["CHANGE_NPC_SKILLS"] = 0x00000200,
        ["CHANGE_NPC_CLASS"] = 0x00000400,
        ["CHANGE_NPC_FACE"] = 0x00000800,
        ["CHANGE_NPC_DEFAULT_OUTFIT"] = 0x00001000,
        ["CHANGE_NPC_SLEEP_OUTFIT"] = 0x00002000,
        ["CHANGE_NPC_GENDER"] = 0x01000000,
        ["CHANGE_NPC_RACE"] = 0x02000000,
        ["CHANGE_QUEST_FLAGS"] = 0x00000002,
        ["CHANGE_QUEST_SCRIPT_DELAY"] = 0x00000004,
        ["CHANGE_QUEST_ALREADY_RUN"] = 0x04000000,
        ["CHANGE_QUEST_INSTANCES"] = 0x08000000,
        ["CHANGE_QUEST_RUNDATA"] = 0x10000000,
        ["CHANGE_QUEST_OBJECTIVES"] = 0x20000000,
        ["CHANGE_QUEST_SCRIPT"] = 0x40000000,
        ["CHANGE_QUEST_STAGES"] = 0x80000000,
        ["CHANGE_BOOK_TEACHES"] = 0x00000020,
        ["CHANGE_BOOK_READ"] = 0x00000040,
        ["CHANGE_INGREDIENT_USE"] = 0x80000000,
        ["CHANGE_LOCATION_CLEARED"] = 0x80000000,
        ["CHANGE_NOTE_READ"] = 0x80000000,
        ["CHANGE_FACTION_FLAGS"] = 0x00000002,
        ["CHANGE_FACTION_REACTIONS"] = 0x00000004,
        ["CHANGE_FACTION_CRIME_COUNTS"] = 0x80000000,
        ["CHANGE_FORM_LIST_ADDED_FORM"] = 0x80000000,
    };

    // UESP Save File Format, Change Form "type": lower 6 bits, index -> record signature.
    private static readonly string[] UespChangeFormTypes =
    [
        "REFR", "ACHR", "PMIS", "PGRE", "PBEA", "PFLA", "CELL", "INFO", "QUST", "NPC_", "ACTI", "TACT",
        "ARMO", "BOOK", "CONT", "DOOR", "INGR", "LIGH", "MISC", "APPA", "STAT", "MSTT", "FURN", "WEAP",
        "AMMO", "KEYM", "ALCH", "IDLM", "NOTE", "ECZN", "CLAS", "FACT", "PACK", "NAVM", "WOOP", "MGEF",
        "SMQN", "SCEN", "LCTN", "RELA", "PHZD", "PBAR", "PCON", "FLST", "LVLN", "LVLI", "LVSP", "PARW",
        "ENCH",
    ];

    // -- constants ------------------------------------------------------------------------

    [Fact]
    public void Change_flag_values_match_uesp()
    {
        var defined = typeof(ChangeFlags)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.Name.StartsWith("CHANGE_", StringComparison.Ordinal))
            .ToDictionary(f => f.Name, f => (uint)f.GetRawConstantValue()!);
        // a new constant needs its UESP value typed in above
        Assert.Equal(UespFlags.OrderBy(kv => kv.Key), defined.OrderBy(kv => kv.Key));
    }

    [Fact]
    public void Change_form_type_indices_match_uesp()
    {
        Assert.Equal(UespChangeFormTypes, ChangeFlags.ChangeFormTypes);
        Assert.Equal(8, ChangeFlags.TypeCodes["QUST"]);
        Assert.Equal(9, ChangeFlags.TypeCodes["NPC_"]);
        Assert.Equal(43, ChangeFlags.TypeCodes["FLST"]);
    }

    // -- file structure -------------------------------------------------------------------

    [Fact]
    public void Header_fields_in_uesp_order()
    {
        // EssBuild.Header writes the UESP Header table in order with distinct values
        var h = SaveFileReader.DecodeFile(Build()).Header;
        Assert.Equal((12u, 7u, "Aldric", 10u), (h.Version, h.SaveNumber, h.PlayerName, h.PlayerLevel));
        Assert.Equal(("Whiterun", "001.02.03"), (h.PlayerLocation, h.GameDate));
        Assert.Equal(("BretonRace", (ushort)0), (h.PlayerRaceEditorId, h.PlayerSex));
        Assert.Equal((1.0, 2.0), (h.PlayerCurExp, h.PlayerLvlUpExp));
        Assert.Equal((133_000_000_000_000_000UL, 0u, 0u, (ushort)0), (h.Filetime, h.ShotWidth, h.ShotHeight, h.CompressionType));
    }

    [Fact]
    public void A_Legendary_Edition_save_is_named_as_such()
    {
        // UESP: LE headers are versions 7-9 and have no compressionType, so the SE layout would read
        // past the header; the version is checked first, by the full reader and the summary reader.
        var header = Header();
        byte[] le = [.. U32(9), .. header.AsSpan(4, header.Length - 6)];
        var file = Cat("TESV_SAVEGAME"u8.ToArray(), U32((uint)le.Length), le, new byte[64]);

        var full = Assert.Throws<DecodeException>(() => SaveFileReader.DecodeFile(file));
        var summary = Assert.Throws<DecodeException>(() => SaveSummaryReader.Read(new MemoryStream(file)));

        Assert.StartsWith("header version 9 (a Skyrim Legendary Edition save): only SE/AE (12) is supported", full.Message, StringComparison.Ordinal);
        Assert.Equal(full.Message, summary.Message);
    }

    [Fact]
    public void Light_plugin_info_only_from_form_version_78()
    {
        var old = SaveFileReader.DecodeFile(Build(formVersion: 77));
        Assert.Equal(77, old.FormVersion);
        Assert.Equal(["Skyrim.esm"], old.Plugins);
        Assert.Empty(old.LightPlugins);
        Assert.Equal(78, SaveFileReader.DecodeFile(Build(formVersion: 78)).FormVersion);
    }

    [Theory]
    [InlineData(0)] // uint8
    [InlineData(1)] // uint16
    [InlineData(2)] // uint32
    public void Change_form_length_width_codes(int width)
    {
        // UESP: the type byte's upper 2 bits give the size of length1/length2. BOOK is type 13.
        var rec = ChangeFormRecord(R(0x1234), 0x40, 13, [1, 2, 3], width: width);
        var cf = Assert.Single(SaveFileReader.DecodeFile(Build(changeForms: [rec])).ChangeForms);
        Assert.Equal((0x1234u, 0x40u, 13, (byte)74), (cf.FormId, cf.ChangeFlags, cf.TypeCode, cf.Version));
        Assert.Equal([1, 2, 3], cf.Data);
        Assert.False(cf.Compressed);
    }

    [Fact]
    public void Change_form_length_width_code_3_is_refused()
    {
        var rec = Cat(R(0x1234), U32(0), [(3 << 6) | 13, 74], [0, 0]);
        var e = Assert.ThrowsAny<DecodeException>(() => SaveFileReader.DecodeFile(Build(changeForms: [rec])));
        Assert.Contains("length width code 3", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Zlib_change_form_shorter_than_length2_is_refused()
    {
        var data = Enumerable.Range(0, 40).Select(i => (byte)i).ToArray();
        var rec = ChangeFormRecord(R(1), 0, 13, data, compress: true, length2: 41);
        var e = Assert.ThrowsAny<DecodeException>(() => SaveFileReader.DecodeFile(Build(changeForms: [rec])));
        Assert.Contains("inflated to 40 bytes, expected 41", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WString_is_windows_1252()
    {
        // 0x80 is the euro sign in Windows-1252 (and a control character in Latin-1)
        Assert.Equal("€ Éclat", new Reader(Cat(U16(7), [0x80, 0x20, 0xC9], "clat"u8.ToArray())).WString());
    }

    // -- initial type (UESP ChangeFlags "Initial type") -----------------------------------

    [Theory]
    [InlineData(0xFF000001u, 0x00000002u, 5)] // created (FormId >= FF000000) wins over everything
    [InlineData(0xFF000001u, 0x02000000u, 5)]
    [InlineData(0x00012345u, 0x00000008u, 6)] // CHANGE_REFR_CELL_CHANGED
    [InlineData(0x00012345u, 0x02000000u, 6)] // CHANGE_REFR_PROMOTED
    [InlineData(0x00012345u, 0x0000000Au, 6)] // CELL_CHANGED beats MOVE
    [InlineData(0x00012345u, 0x00000002u, 4)] // CHANGE_REFR_MOVE
    [InlineData(0x00012345u, 0x00000004u, 4)] // CHANGE_REFR_HAVOK_MOVE
    [InlineData(0x00012345u, 0x00000000u, 0)]
    [InlineData(0x00012345u, 0x000000F1u, 0)] // FORM_FLAGS, SCALE, INVENTORY, OWNERSHIP, BASEOBJECT
    public void Initial_type_rules(uint formId, uint changeFlags, int expected)
        => Assert.Equal(expected, ChangeForms.InitialType(formId, changeFlags));

    [Fact]
    public void Initial_data_type_5_and_6_field_order()
    {
        var posRot = F32s(1, 2, 3, 4, 5, 6);
        // type 5: RefId cell; float pos[3], rot[3]; uint8 unk; RefId base object (31 bytes)
        var t5 = Cat(R(0x3C), posRot, [9], R(0x55));
        Assert.Equal(
            """{"initial_type": 5, "cell": "0000003C", "pos": [1.0, 2.0, 3.0], "rot": [4.0, 5.0, 6.0], "unk": 9, "base_object": "00000055"}""",
            J(ChangeForms.DecodeRefr(new Reader(t5), 0xFF000001, 0x00000002, Ctx)["initial"]));
        // type 6: RefId cell; pos[3], rot[3]; RefId starting cell; sint16 unk1, unk2 (34 bytes)
        var t6 = Cat(R(0x3C), posRot, R(0x3D), I16(-1), I16(2));
        Assert.Equal(
            """{"initial_type": 6, "cell": "0000003C", "pos": [1.0, 2.0, 3.0], "rot": [4.0, 5.0, 6.0], "starting_cell": "0000003D", "unk1": -1, "unk2": 2}""",
            J(ChangeForms.DecodeRefr(new Reader(t6), 0x00012345, 0x00000008, Ctx)["initial"]));
    }

    // -- REFR: every part -----------------------------------------------------------------

    [Fact]
    public void Refr_all_parts_in_uesp_order()
    {
        const uint changeFlags =
            0x00000004 // CHANGE_REFR_HAVOK_MOVE -> initial type 4, Havok data
            | 0x00000001 // CHANGE_FORM_FLAGS
            | 0x00000080 // CHANGE_REFR_BASEOBJECT
            | 0x00000010 // CHANGE_REFR_SCALE
            | 0x00000040 // CHANGE_REFR_EXTRA_OWNERSHIP -> Extra data
            | 0x00000020 // CHANGE_REFR_INVENTORY
            | 0x10000000; // CHANGE_REFR_ANIMATION
        var body = Cat(
            R(0x3C), F32s(1, 2, 3, 4, 5, 6), // initial type 4: RefId cell; float pos[3], rot[3]
            VsVal(3), [0xAA, 0xBB, 0xCC], // Havok data: vsval count; uint8[count]
            U32(0x10), U16(0x20), // Change form flags: uint32 flag; uint16 unknown
            R(0x999), // Base object: refId
            F32(1.25f), // scale: float
            VsVal(1), [33], R(0x7), // Extra data: one Ownership (type 33, refID owner)
            VsVal(1), R(0xF), I32(-3), VsVal(0), // Inventory: item refId; sint32 count (negative); extra count
            VsVal(2), [1, 2]); // Animation: vsval count; uint8[count]
        Assert.Equal(
            Q("{'initial': {'initial_type': 4, 'cell': '0000003C', 'pos': [1.0, 2.0, 3.0], 'rot': [4.0, 5.0, 6.0]}, " +
            "'havok': 'aabbcc', 'flags': {'flag': 16, 'unknown': 32}, 'base_object': '00000999', 'scale': 1.25, " +
            "'extra_data': [{'type': 33, 'name': 'Ownership', 'owner': '00000007'}], " +
            "'inventory': [{'item': '0000000F', 'item_count': -3, 'extra_datas': []}], 'animation': '0102'}"),
            J(ChangeForms.DecodeRefr(new Reader(body), 0x00012345, changeFlags, Ctx)));
    }

    [Theory]
    [InlineData(0x40u)] // EXTRA_OWNERSHIP
    [InlineData(0x1000u)] // OBJECT_EXTRA_LOCK
    [InlineData(0x20000000u)] // EXTRA_ENCOUNTER_ZONE
    [InlineData(0x80000000u)] // EXTRA_GAME_ONLY
    [InlineData(0x800u)] // OBJECT_EXTRA_AMMO
    [InlineData(0x20000u)] // DOOR_EXTRA_TELEPORT
    [InlineData(0x04000000u)] // EXTRA_ACTIVATING_CHILDREN
    [InlineData(0x400u)] // OBJECT_EXTRA_ITEM_DATA
    public void Refr_extra_data_present_for_each_uesp_flag(uint extraFlag)
    {
        // CHANGE_REFR_PROMOTED is in UESP's list too; it also sets initial type 6 (next test).
        var output = ChangeForms.DecodeRefr(new Reader(Cat(VsVal(1), [22])), 0x00012345, extraFlag, Ctx);
        Assert.Equal("""[{"type": 22, "name": "Worn"}]""", J(output["extra_data"]));
    }

    [Fact]
    public void Refr_promoted_brings_extra_data()
    {
        var initial6 = Cat(R(0x3C), Zeros(24), R(0x3C), Zeros(4));
        var output = ChangeForms.DecodeRefr(new Reader(Cat(initial6, VsVal(1), [22])), 0x00012345, 0x02000000, Ctx);
        Assert.Equal("""[{"type": 22, "name": "Worn"}]""", J(output["extra_data"]));
    }

    // -- NPC_: every part -----------------------------------------------------------------

    [Fact]
    public void Npc_all_parts_in_uesp_order()
    {
        const uint changeFlags =
            0x00000001 // CHANGE_FORM_FLAGS
            | 0x00000002 // CHANGE_ACTOR_BASE_DATA
            | 0x00000040 // CHANGE_ACTOR_BASE_FACTIONS
            | 0x00000010 // CHANGE_ACTOR_BASE_SPELLLIST
            | 0x00000008 // CHANGE_ACTOR_BASE_AIDATA
            | 0x00000020 // CHANGE_ACTOR_BASE_FULLNAME
            | 0x00000200 // CHANGE_NPC_SKILLS
            | 0x00000400 // CHANGE_NPC_CLASS
            | 0x02000000 // CHANGE_NPC_RACE
            | 0x00000800 // CHANGE_NPC_FACE
            | 0x01000000 // CHANGE_NPC_GENDER
            | 0x00001000 // CHANGE_NPC_DEFAULT_OUTFIT
            | 0x00002000; // CHANGE_NPC_SLEEP_OUTFIT
        var acbs = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();
        var aidt = Enumerable.Range(30, 20).Select(i => (byte)i).ToArray();
        var dnam = Enumerable.Range(60, 52).Select(i => (byte)i).ToArray();
        var body = Cat(
            U32(0x11223344), U16(0x5566), // Flags
            acbs, // ACBS data: 24 bytes
            VsVal(1), R(0x13), [0xFE], // Factions: vsval count; {refID factionID; sint8 rank}
            VsVal(1), R(0x12FCD), VsVal(1), R(0x500), VsVal(1), R(0x600), // spells, leveled spells, shouts
            aidt, // AIDT field: 20 bytes
            WString("Aldric"), // Actor name: wstring
            dnam, // Skills (DNAM): 52 bytes
            R(0x700), // Class: refId
            R(0x13741), R(0x13742), // Race: refId race; refID old race
            [1], // Face: unk1 uint8 (non-zero: the rest follows)
            R(0xA0), [0x10, 0x20, 0x30, 0x40], R(0xA1), // hair color; skin tone uint8[4]; skin
            VsVal(2), R(0xA2), R(0xA3), // head parts
            [1], // unk2 uint8 (non-zero: FaceData follows)
            U32(2), F32(0.25f), F32(-0.5f), // face morphs: uint32 count; float[count]
            U32(1), I32(-7), // presets: uint32 count; sint32[count]
            [1], // Gender: uint8 (1 = female)
            R(0x800), // Def outfit
            R(0x801)); // Sleep outfit
        Assert.Equal(
            Q("{'flags': {'flag': 287454020, 'unknown': 21862}, " +
            $"'acbs': '{Convert.ToHexStringLower(acbs)}', " +
            "'factions': [{'faction_id': '00000013', 'rank': -2}], 'spells': ['00012FCD'], 'leveledspells': ['00000500'], 'shouts': ['00000600'], " +
            $"'aidt': '{Convert.ToHexStringLower(aidt)}', 'name': 'Aldric', 'dnam': '{Convert.ToHexStringLower(dnam)}', " +
            "'class': '00000700', 'race': '00013741', 'old_race': '00013742', " +
            "'face': {'unk1': 1, 'hair_color': '000000A0', 'skin_tone': '10203040', 'skin': '000000A1', 'head_parts': ['000000A2', '000000A3'], 'unk2': 1, 'face_morphs': [0.25, -0.5], 'face_part_presets': [-7]}, " +
            "'gender': 1, 'def_outfit': '00000800', 'sleep_outfit': '00000801'}"),
            J(ChangeForms.DecodeNpc(new Reader(body), 0x7, changeFlags, Ctx)));
    }

    [Fact]
    public void Npc_face_without_face_data()
    {
        // unk1 == 0: nothing else; unk2 == 0: no FaceData
        Assert.Equal("""{"face": {"unk1": 0}}""", J(ChangeForms.DecodeNpc(new Reader([0]), 0x7, 0x00000800, Ctx)));
        var noFaceData = Cat([1], R(1), Zeros(4), R(2), VsVal(0), [0]);
        var face = (Record)ChangeForms.DecodeNpc(new Reader(noFaceData), 0x7, 0x00000800, Ctx)["face"]!;
        Assert.False(face.ContainsKey("face_morphs"));
    }

    // -- QUST: every part -----------------------------------------------------------------

    [Fact]
    public void Qust_all_parts_in_uesp_order()
    {
        const uint changeFlags =
            0x00000001 // CHANGE_FORM_FLAGS
            | 0x00000002 // CHANGE_QUEST_FLAGS
            | 0x00000004 // CHANGE_QUEST_SCRIPT_DELAY
            | 0x80000000 // CHANGE_QUEST_STAGES
            | 0x20000000 // CHANGE_QUEST_OBJECTIVES
            | 0x10000000 // CHANGE_QUEST_RUNDATA
            | 0x08000000 // CHANGE_QUEST_INSTANCES
            | 0x04000000 // CHANGE_QUEST_ALREADY_RUN
            | 0x40000000; // CHANGE_QUEST_SCRIPT: UESP's table gives it no data
        var body = Cat(
            U32(1), U16(2), // Flags
            U16(0x0123), // quest flags: uint16
            F32(1.5f), // script delay: float
            VsVal(2), I16(-5), [1], I16(10), [0], // stages: vsval count; {sint16 stage; uint8 status}
            VsVal(1), U32(7), U32(8), // objectives: vsval count; {uint32 unk; uint32 unk2}
            // QuestRunData: uint8 unk; uint32 count; item[count]; uint32 count2; item2[count2]; uint8 flag; item3
            [3], U32(1), U32(9), [0], R(0x14), // QuestRunDataItem: uint32 unk; uint8 flag; 1 refID
            U32(1), U32(4), R(0x15), // QuestRunDataItem2: uint32 unk; refID ref
            [1], U32(11), F32(0.5f), U32(2), // Item3: uint32 unk1; float unk2; uint32 count
            U32(3), U32(99), // Item3Data type 3: uint32
            U32(1), R(0x16), // Item3Data type 1: refID
            U32(5), VsVal(1), // QuestInstances: uint32 unk; vsval count
            U32(6), // QuestInstanceData: uint32 unk
            VsVal(1), U32(7), R(0x17), // {uint32 unk; refID ref}[count]
            VsVal(1), R(0x18), U32(8), // {refID ref; uint32 unk}[count2]
            U16(9), [10], // uint16 unk; uint8 unk2
            [1]); // CHANGE_QUEST_ALREADY_RUN: uint8 unk
        Assert.Equal(
            Q("{'flags': {'flag': 1, 'unknown': 2}, 'quest_flags': 291, 'script_delay': 1.5, " +
            "'quest_stages': [{'stage': -5, 'stage_status_bool': 1}, {'stage': 10, 'stage_status_bool': 0}], " +
            "'quest_objectives': [{'unk': 7, 'unk2': 8}], " +
            "'quest_run_data': {'unk': 3, 'quest_run_data_item': [{'unk': 9, 'flag': 0, 'refs': ['00000014']}], " +
            "'quest_run_data_item2': [{'unk': 4, 'ref': '00000015'}], 'flag': 1, " +
            "'quest_run_data_item3': {'unk1': 11, 'unk2': 0.5, 'quest_run_data_item3_data': [{'type': 3, 'unk': 99}, {'type': 1, 'unk': '00000016'}]}}, " +
            "'quest_instances': {'unk': 5, 'quest_instance_data': [{'unk': 6, 'refs': [{'unk': 7, 'ref': '00000017'}], 'refs2': [{'ref': '00000018', 'unk': 8}], 'unk2': 9, 'unk3': 10}]}, " +
            "'unk': 1}"),
            J(ChangeForms.DecodeQust(new Reader(body), 0x100, changeFlags, Ctx)));
    }

    [Fact]
    public void Flst_added_forms_use_a_uint32_count()
    {
        var body = Cat(U32(1), U16(0), U32(2), R(5), RefId(2, 6));
        Assert.Equal(
            """{"flags": {"flag": 1, "unknown": 0}, "forms": ["00000005", "FF000006"]}""",
            J(ChangeForms.DecodeFlst(new Reader(body), 0x10, 0x80000001, Ctx)));
    }

    // -- global data ----------------------------------------------------------------------

    [Fact]
    public void Misc_stat_value_is_signed()
    {
        var data = Cat(U32(1), WString("Bounty"), [5], I32(-1));
        Assert.Equal("""[{"name": "Bounty", "category": 5, "value": -1}]""", J(GlobalData.Decode(0, data, Ctx)));
    }

    [Fact]
    public void Effects_layout()
    {
        // vsval count; Effect{float strength; float timestamp; uint32 unknown; RefID effectID}; float; float
        var data = Cat(VsVal(1), F32(0.5f), F32(2), U32(3), R(0x10), F32(7), F32(8));
        Assert.Equal(
            """{"image_space_modifiers": [{"strength": 0.5, "timestamp": 2.0, "unknown": 3, "effect_id": "00000010"}], "unknown1": 7.0, "unknown2": 8.0}""",
            J(GlobalData.Decode(5, data, Ctx)));
    }
}
