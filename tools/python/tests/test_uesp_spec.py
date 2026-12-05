"""Spec tests: every expected value here is typed from UESP, not imported from essdecode.

Sources (UESP wiki, wikitext read 28 Nov 2026):
    Skyrim Mod:Save File Format          header, change form header, type index list
    Skyrim Mod:ChangeFlags               flag values, initial type rules and sizes,
                                         ACBS/AIDT/DNAM sizes (24/20/52)
    Skyrim Mod:NPC ChangeForm            NPC_ part order, NPC face, FaceData
    Skyrim Mod:Save File Format/QUST Changeform
    Skyrim Mod:Save File Format/REFR Changeform
    Skyrim Mod:Save File Format/Effects, /Misc Stats
    Skyrim Mod:File Format Conventions   wstring is Windows-1252

Flag values are written as hex literals and the change form type as its UESP index, so
a wrong constant in essdecode/flags.py fails here instead of moving the test with it.
Bodies are written out byte by byte in UESP's order, with every optional part present
and distinct values in every field, so a part in the wrong place, a wrong width or a
wrong signedness misaligns the body or changes a value.
"""

import struct
import zlib

import essbuild as eb
import pytest

from essdecode import decode_file, flags
from essdecode.changeforms import decode_flst, decode_npc, decode_qust, decode_refr, initial_type
from essdecode.globaldata import decode_global_data
from essdecode.reader import DecodeError, Reader
from essdecode.refid import RefIdResolver
from essdecode.spec import Context

R = eb.refid
SKYRIM = 1  # RefID type 1: a Skyrim.esm form, value = form ID
CTX = Context(RefIdResolver([]))

# UESP ChangeFlags "All Change Flags (As of SkyrimSE 1.5.97)", plus the REFR, QUST and
# NPC change form pages, which agree with it.
UESP_FLAGS = {
    "CHANGE_FORM_FLAGS": 0x00000001,
    # REFR, ACHR, projectiles
    "CHANGE_REFR_MOVE": 0x00000002,
    "CHANGE_REFR_HAVOK_MOVE": 0x00000004,
    "CHANGE_REFR_CELL_CHANGED": 0x00000008,
    "CHANGE_REFR_SCALE": 0x00000010,
    "CHANGE_REFR_INVENTORY": 0x00000020,
    "CHANGE_REFR_EXTRA_OWNERSHIP": 0x00000040,
    "CHANGE_REFR_BASEOBJECT": 0x00000080,
    "CHANGE_REFR_PROMOTED": 0x02000000,
    "CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN": 0x04000000,
    "CHANGE_REFR_LEVELED_INVENTORY": 0x08000000,
    "CHANGE_REFR_ANIMATION": 0x10000000,
    "CHANGE_REFR_EXTRA_ENCOUNTER_ZONE": 0x20000000,
    "CHANGE_REFR_EXTRA_CREATED_ONLY": 0x40000000,
    "CHANGE_REFR_EXTRA_GAME_ONLY": 0x80000000,
    # all except ACHR
    "CHANGE_OBJECT_EXTRA_ITEM_DATA": 0x00000400,
    "CHANGE_OBJECT_EXTRA_AMMO": 0x00000800,
    "CHANGE_OBJECT_EXTRA_LOCK": 0x00001000,
    "CHANGE_DOOR_EXTRA_TELEPORT": 0x00020000,
    "CHANGE_OBJECT_EMPTY": 0x00200000,
    "CHANGE_OBJECT_OPEN_DEFAULT_STATE": 0x00400000,
    "CHANGE_OBJECT_OPEN_STATE": 0x00800000,
    # ACHR only
    "CHANGE_ACTOR_LIFESTATE": 0x00000400,
    "CHANGE_ACTOR_EXTRA_PACKAGE_DATA": 0x00000800,
    "CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER": 0x00001000,
    "CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS": 0x00020000,
    "CHANGE_ACTOR_LEVELED_ACTOR": 0x00040000,
    "CHANGE_ACTOR_DISPOSITION_MODIFIERS": 0x00080000,
    "CHANGE_ACTOR_TEMP_MODIFIERS": 0x00100000,
    "CHANGE_ACTOR_DAMAGE_MODIFIERS": 0x00200000,
    "CHANGE_ACTOR_OVERRIDE_MODIFIERS": 0x00400000,
    "CHANGE_ACTOR_PERMANENT_MODIFIERS": 0x00800000,
    # NPC_
    "CHANGE_ACTOR_BASE_DATA": 0x00000002,
    "CHANGE_ACTOR_BASE_ATTRIBUTES": 0x00000004,
    "CHANGE_ACTOR_BASE_AIDATA": 0x00000008,
    "CHANGE_ACTOR_BASE_SPELLLIST": 0x00000010,
    "CHANGE_ACTOR_BASE_FULLNAME": 0x00000020,
    "CHANGE_ACTOR_BASE_FACTIONS": 0x00000040,
    "CHANGE_NPC_SKILLS": 0x00000200,
    "CHANGE_NPC_CLASS": 0x00000400,
    "CHANGE_NPC_FACE": 0x00000800,
    "CHANGE_NPC_DEFAULT_OUTFIT": 0x00001000,
    "CHANGE_NPC_SLEEP_OUTFIT": 0x00002000,
    "CHANGE_NPC_GENDER": 0x01000000,
    "CHANGE_NPC_RACE": 0x02000000,
    # QUST
    "CHANGE_QUEST_FLAGS": 0x00000002,
    "CHANGE_QUEST_SCRIPT_DELAY": 0x00000004,
    "CHANGE_QUEST_ALREADY_RUN": 0x04000000,
    "CHANGE_QUEST_INSTANCES": 0x08000000,
    "CHANGE_QUEST_RUNDATA": 0x10000000,
    "CHANGE_QUEST_OBJECTIVES": 0x20000000,
    "CHANGE_QUEST_SCRIPT": 0x40000000,
    "CHANGE_QUEST_STAGES": 0x80000000,
    # flag-only types
    "CHANGE_BOOK_TEACHES": 0x00000020,
    "CHANGE_BOOK_READ": 0x00000040,
    "CHANGE_INGREDIENT_USE": 0x80000000,
    "CHANGE_LOCATION_CLEARED": 0x80000000,
    "CHANGE_NOTE_READ": 0x80000000,
    "CHANGE_FACTION_FLAGS": 0x00000002,
    "CHANGE_FACTION_REACTIONS": 0x00000004,
    "CHANGE_FACTION_CRIME_COUNTS": 0x80000000,
    "CHANGE_FORM_LIST_ADDED_FORM": 0x80000000,
}

# UESP Save File Format, Change Form "type": lower 6 bits, index -> record signature.
UESP_CHANGE_FORM_TYPES = [
    "REFR",
    "ACHR",
    "PMIS",
    "PGRE",
    "PBEA",
    "PFLA",
    "CELL",
    "INFO",
    "QUST",
    "NPC_",
    "ACTI",
    "TACT",
    "ARMO",
    "BOOK",
    "CONT",
    "DOOR",
    "INGR",
    "LIGH",
    "MISC",
    "APPA",
    "STAT",
    "MSTT",
    "FURN",
    "WEAP",
    "AMMO",
    "KEYM",
    "ALCH",
    "IDLM",
    "NOTE",
    "ECZN",
    "CLAS",
    "FACT",
    "PACK",
    "NAVM",
    "WOOP",
    "MGEF",
    "SMQN",
    "SCEN",
    "LCTN",
    "RELA",
    "PHZD",
    "PBAR",
    "PCON",
    "FLST",
    "LVLN",
    "LVLI",
    "LVSP",
    "PARW",
    "ENCH",
]


# -- constants -------------------------------------------------------------------------


def test_change_flag_values_match_uesp() -> None:
    defined = {n: getattr(flags, n) for n in dir(flags) if n.startswith("CHANGE_") and n.isupper()}
    defined.pop("CHANGE_FORM_TYPES")
    assert defined == UESP_FLAGS  # a new constant needs its UESP value typed in above


def test_change_form_type_indices_match_uesp() -> None:
    assert flags.CHANGE_FORM_TYPES == UESP_CHANGE_FORM_TYPES
    assert flags.TYPE_CODE["QUST"] == 8
    assert flags.TYPE_CODE["NPC_"] == 9
    assert flags.TYPE_CODE["FLST"] == 43


# -- file structure ----------------------------------------------------------------------


def test_header_fields_in_uesp_order() -> None:
    # essbuild.header writes the UESP Header table in order with distinct values
    h = decode_file(eb.build()).header
    assert (h.version, h.save_number, h.player_name, h.player_level) == (12, 7, "Aldric", 10)
    assert (h.player_location, h.game_date) == ("Whiterun", "001.02.03")
    assert (h.player_race_editor_id, h.player_sex) == ("BretonRace", 0)
    assert (h.player_cur_exp, h.player_lvl_up_exp) == (1.0, 2.0)
    assert (h.filetime, h.shot_width, h.shot_height, h.compression_type) == (
        133_000_000_000_000_000,
        0,
        0,
        0,
    )


def test_a_legendary_edition_save_is_named_as_such() -> None:
    # UESP: LE headers are versions 7-9 and have no compressionType, so the SE layout would read
    # past the header; the version is checked first.
    le_header = eb.header()[:-2]
    le_header = struct.pack("<I", 9) + le_header[4:]
    data = b"TESV_SAVEGAME" + struct.pack("<I", len(le_header)) + le_header + bytes(64)
    with pytest.raises(DecodeError, match=r"header version 9 \(a Skyrim Legendary Edition save\)"):
        decode_file(data)


def test_light_plugin_info_only_from_form_version_78() -> None:
    old = decode_file(eb.build(form_version=77))
    assert (old.form_version, old.plugins, old.light_plugins) == (77, ["Skyrim.esm"], [])
    assert decode_file(eb.build(form_version=78)).form_version == 78


@pytest.mark.parametrize("width", [0, 1, 2], ids=["uint8", "uint16", "uint32"])
def test_change_form_length_width_codes(width: int) -> None:
    # UESP: type byte's upper 2 bits give the size of length1/length2: 0 uint8, 1 uint16,
    # 2 uint32. BOOK is type 13.
    rec = eb.change_form_record(R(SKYRIM, 0x1234), 0x40, 13, b"\x01\x02\x03", width=width)
    (cf,) = decode_file(eb.build(change_forms=[rec])).change_forms
    assert (cf.form_id, cf.change_flags, cf.type_code, cf.version) == (0x1234, 0x40, 13, 74)
    assert cf.data == b"\x01\x02\x03"
    assert not cf.compressed


def test_change_form_length_width_code_3_is_refused() -> None:
    rec = R(SKYRIM, 0x1234) + struct.pack("<IBB", 0, 3 << 6 | 13, 74) + b"\x00\x00"
    with pytest.raises(DecodeError, match="length width code 3"):
        decode_file(eb.build(change_forms=[rec]))


def test_zlib_change_form_shorter_than_length2_is_refused() -> None:
    data = bytes(range(40))
    rec = eb.change_form_record(R(SKYRIM, 1), 0, 13, data, compress=True, length2=41)
    with pytest.raises(DecodeError, match="inflated to 40 bytes, expected 41"):
        decode_file(eb.build(change_forms=[rec]))
    assert zlib.decompress(zlib.compress(data)) == data  # the stream itself is valid


def test_wstring_is_windows_1252() -> None:
    # 0x80 is the euro sign in Windows-1252 (and a control character in Latin-1)
    assert Reader(struct.pack("<H", 7) + b"\x80 \xc9clat").wstring() == "€ Éclat"


# -- initial type (UESP ChangeFlags "Initial type") ----------------------------------------


@pytest.mark.parametrize(
    ("form_id", "change_flags", "expected"),
    [
        (0xFF000001, 0x00000002, 5),  # created (FormId >= FF000000) wins over everything
        (0xFF000001, 0x02000000, 5),
        (0x00012345, 0x00000008, 6),  # CHANGE_REFR_CELL_CHANGED
        (0x00012345, 0x02000000, 6),  # CHANGE_REFR_PROMOTED
        (0x00012345, 0x0000000A, 6),  # CELL_CHANGED beats MOVE
        (0x00012345, 0x00000002, 4),  # CHANGE_REFR_MOVE
        (0x00012345, 0x00000004, 4),  # CHANGE_REFR_HAVOK_MOVE
        (0x00012345, 0x00000000, 0),
        (0x00012345, 0x000000F1, 0),  # FORM_FLAGS, SCALE, INVENTORY, OWNERSHIP, BASEOBJECT
    ],
)
def test_initial_type_rules(form_id: int, change_flags: int, expected: int) -> None:
    assert initial_type(form_id, change_flags) == expected


def test_initial_data_type_5_and_6_field_order() -> None:
    pos_rot = struct.pack("<6f", 1, 2, 3, 4, 5, 6)
    # type 5: RefId cell; float pos[3], rot[3]; uint8 unk; RefId base object (31 bytes)
    t5 = R(SKYRIM, 0x3C) + pos_rot + b"\x09" + R(SKYRIM, 0x55)
    out = decode_refr(Reader(t5), 0xFF000001, 0x00000002, CTX)
    assert out["initial"] == {
        "initial_type": 5,
        "cell": 0x3C,
        "pos": [1.0, 2.0, 3.0],
        "rot": [4.0, 5.0, 6.0],
        "unk": 9,
        "base_object": 0x55,
    }
    # type 6: RefId cell; pos[3], rot[3]; RefId starting cell; sint16 unk1, unk2 (34 bytes)
    t6 = R(SKYRIM, 0x3C) + pos_rot + R(SKYRIM, 0x3D) + struct.pack("<hh", -1, 2)
    out = decode_refr(Reader(t6), 0x00012345, 0x00000008, CTX)
    assert out["initial"]["starting_cell"] == 0x3D
    assert (out["initial"]["unk1"], out["initial"]["unk2"]) == (-1, 2)


# -- REFR: every part ----------------------------------------------------------------------


def test_refr_all_parts_in_uesp_order() -> None:
    change_flags = (
        0x00000004  # CHANGE_REFR_HAVOK_MOVE -> initial type 4, Havok data
        | 0x00000001  # CHANGE_FORM_FLAGS
        | 0x00000080  # CHANGE_REFR_BASEOBJECT
        | 0x00000010  # CHANGE_REFR_SCALE
        | 0x00000040  # CHANGE_REFR_EXTRA_OWNERSHIP -> Extra data
        | 0x00000020  # CHANGE_REFR_INVENTORY
        | 0x10000000  # CHANGE_REFR_ANIMATION
    )
    body = (
        R(SKYRIM, 0x3C)  # initial type 4: RefId cell; float pos[3], rot[3]
        + struct.pack("<6f", 1, 2, 3, 4, 5, 6)
        + eb.vsval(3)  # Havok data: vsval count; uint8[count]
        + b"\xaa\xbb\xcc"
        + struct.pack("<IH", 0x10, 0x20)  # Change form flags: uint32 flag; uint16 unknown
        + R(SKYRIM, 0x999)  # Base object: refId
        + struct.pack("<f", 1.25)  # scale: float
        + eb.vsval(1)  # Extra data: one Ownership (type 33, refID owner)
        + bytes([33])
        + R(SKYRIM, 0x7)
        + eb.vsval(1)  # Inventory: one item
        + R(SKYRIM, 0xF)  # item refId
        + struct.pack("<i", -3)  # item count: sint32 (negative: removed from the base)
        + eb.vsval(0)  # extra count
        + eb.vsval(2)  # Animation: vsval count; uint8[count]
        + b"\x01\x02"
    )
    assert decode_refr(Reader(body), 0x00012345, change_flags, CTX) == {
        "initial": {
            "initial_type": 4,
            "cell": 0x3C,
            "pos": [1.0, 2.0, 3.0],
            "rot": [4.0, 5.0, 6.0],
        },
        "havok": b"\xaa\xbb\xcc",
        "flags": {"flag": 0x10, "unknown": 0x20},
        "base_object": 0x999,
        "scale": 1.25,
        "extra_data": [{"type": 33, "name": "Ownership", "owner": 0x7}],
        "inventory": [{"item": 0xF, "item_count": -3, "extra_datas": []}],
        "animation": b"\x01\x02",
    }


@pytest.mark.parametrize(
    "extra_flag",
    [0x40, 0x1000, 0x20000000, 0x80000000, 0x800, 0x20000, 0x04000000, 0x400],
    ids=[
        "EXTRA_OWNERSHIP",
        "OBJECT_EXTRA_LOCK",
        "EXTRA_ENCOUNTER_ZONE",
        "EXTRA_GAME_ONLY",
        "OBJECT_EXTRA_AMMO",
        "DOOR_EXTRA_TELEPORT",
        "EXTRA_ACTIVATING_CHILDREN",
        "OBJECT_EXTRA_ITEM_DATA",
    ],
)
def test_refr_extra_data_present_for_each_uesp_flag(extra_flag: int) -> None:
    # CHANGE_REFR_PROMOTED is in UESP's list too; it also sets initial type 6, so it has
    # its own test below.
    out = decode_refr(Reader(eb.vsval(1) + bytes([22])), 0x00012345, extra_flag, CTX)
    assert out["extra_data"] == [{"type": 22, "name": "Worn"}]


def test_refr_promoted_brings_extra_data() -> None:
    initial6 = R(SKYRIM, 0x3C) + bytes(24) + R(SKYRIM, 0x3C) + bytes(4)
    out = decode_refr(Reader(initial6 + eb.vsval(1) + bytes([22])), 0x00012345, 0x02000000, CTX)
    assert out["extra_data"] == [{"type": 22, "name": "Worn"}]


# -- NPC_: every part ----------------------------------------------------------------------


def test_npc_all_parts_in_uesp_order() -> None:
    change_flags = (
        0x00000001  # CHANGE_FORM_FLAGS
        | 0x00000002  # CHANGE_ACTOR_BASE_DATA
        | 0x00000040  # CHANGE_ACTOR_BASE_FACTIONS
        | 0x00000010  # CHANGE_ACTOR_BASE_SPELLLIST
        | 0x00000008  # CHANGE_ACTOR_BASE_AIDATA
        | 0x00000020  # CHANGE_ACTOR_BASE_FULLNAME
        | 0x00000200  # CHANGE_NPC_SKILLS
        | 0x00000400  # CHANGE_NPC_CLASS
        | 0x02000000  # CHANGE_NPC_RACE
        | 0x00000800  # CHANGE_NPC_FACE
        | 0x01000000  # CHANGE_NPC_GENDER
        | 0x00001000  # CHANGE_NPC_DEFAULT_OUTFIT
        | 0x00002000  # CHANGE_NPC_SLEEP_OUTFIT
    )
    acbs, aidt, dnam = bytes(range(1, 25)), bytes(range(30, 50)), bytes(range(60, 112))
    body = (
        struct.pack("<IH", 0x11223344, 0x5566)  # Flags
        + acbs  # ACBS data: 24 bytes
        + eb.vsval(1)  # Factions: vsval count; {refID factionID; sint8 rank}
        + R(SKYRIM, 0x13)
        + struct.pack("<b", -2)
        + eb.vsval(1)  # Spells: spells, leveled spells, shouts; each vsval count; refID[]
        + R(SKYRIM, 0x12FCD)
        + eb.vsval(1)
        + R(SKYRIM, 0x500)
        + eb.vsval(1)
        + R(SKYRIM, 0x600)
        + aidt  # AIDT field: 20 bytes
        + eb.wstring("Aldric")  # Actor name: wstring
        + dnam  # Skills (DNAM): 52 bytes
        + R(SKYRIM, 0x700)  # Class: refId
        + R(SKYRIM, 0x13741)  # Race: refId race; refID old race
        + R(SKYRIM, 0x13742)
        + b"\x01"  # Face: unk1 uint8 (non-zero: the rest follows)
        + R(SKYRIM, 0xA0)  # hair color form
        + b"\x10\x20\x30\x40"  # skin tone uint8[4]
        + R(SKYRIM, 0xA1)  # skin
        + eb.vsval(2)  # head parts
        + R(SKYRIM, 0xA2)
        + R(SKYRIM, 0xA3)
        + b"\x01"  # unk2 uint8 (non-zero: FaceData follows)
        + struct.pack("<I2f", 2, 0.25, -0.5)  # face morphs: uint32 count; float[count]
        + struct.pack("<Ii", 1, -7)  # presets: uint32 count; sint32[count]
        + b"\x01"  # Gender: uint8 (1 = female)
        + R(SKYRIM, 0x800)  # Def outfit: refId
        + R(SKYRIM, 0x801)  # Sleep outfit: refId
    )
    assert decode_npc(Reader(body), 0x7, change_flags, CTX) == {
        "flags": {"flag": 0x11223344, "unknown": 0x5566},
        "acbs": acbs,
        "factions": [{"faction_id": 0x13, "rank": -2}],
        "spells": [0x12FCD],
        "leveledspells": [0x500],
        "shouts": [0x600],
        "aidt": aidt,
        "name": "Aldric",
        "dnam": dnam,
        "class": 0x700,
        "race": 0x13741,
        "old_race": 0x13742,
        "face": {
            "unk1": 1,
            "hair_color": 0xA0,
            "skin_tone": b"\x10\x20\x30\x40",
            "skin": 0xA1,
            "head_parts": [0xA2, 0xA3],
            "unk2": 1,
            "face_morphs": [0.25, -0.5],
            "face_part_presets": [-7],
        },
        "gender": 1,
        "def_outfit": 0x800,
        "sleep_outfit": 0x801,
    }


def test_npc_face_without_face_data() -> None:
    # unk1 == 0: nothing else; unk2 == 0: no FaceData
    assert decode_npc(Reader(b"\x00"), 0x7, 0x00000800, CTX) == {"face": {"unk1": 0}}
    no_face_data = b"\x01" + R(SKYRIM, 1) + bytes(4) + R(SKYRIM, 2) + eb.vsval(0) + b"\x00"
    assert "face_morphs" not in decode_npc(Reader(no_face_data), 0x7, 0x00000800, CTX)["face"]


# -- QUST: every part ----------------------------------------------------------------------


def test_qust_all_parts_in_uesp_order() -> None:
    change_flags = (
        0x00000001  # CHANGE_FORM_FLAGS
        | 0x00000002  # CHANGE_QUEST_FLAGS
        | 0x00000004  # CHANGE_QUEST_SCRIPT_DELAY
        | 0x80000000  # CHANGE_QUEST_STAGES
        | 0x20000000  # CHANGE_QUEST_OBJECTIVES
        | 0x10000000  # CHANGE_QUEST_RUNDATA
        | 0x08000000  # CHANGE_QUEST_INSTANCES
        | 0x04000000  # CHANGE_QUEST_ALREADY_RUN
        | 0x40000000  # CHANGE_QUEST_SCRIPT: UESP's table gives it no data
    )
    body = (
        struct.pack("<IH", 1, 2)  # Flags
        + struct.pack("<H", 0x0123)  # quest flags: uint16
        + struct.pack("<f", 1.5)  # script delay: float
        + eb.vsval(2)  # quest stages: vsval count; {sint16 stage; uint8 stage_status_bool}
        + struct.pack("<hB", -5, 1)
        + struct.pack("<hB", 10, 0)
        + eb.vsval(1)  # quest objectives: vsval count; {uint32 unk; uint32 unk2}
        + struct.pack("<II", 7, 8)
        # QuestRunData: uint8 unk; uint32 count; item[count]; uint32 count2; item2[count2];
        # uint8 flag; QuestRunDataItem3 if flag != 0
        + b"\x03"
        + struct.pack("<I", 1)
        + struct.pack("<IB", 9, 0)  # QuestRunDataItem: uint32 unk; uint8 flag; 1 refID
        + R(SKYRIM, 0x14)
        + struct.pack("<I", 1)
        + struct.pack("<I", 4)  # QuestRunDataItem2: uint32 unk; refID ref
        + R(SKYRIM, 0x15)
        + b"\x01"
        + struct.pack("<IfI", 11, 0.5, 2)  # Item3: uint32 unk1; float unk2; uint32 count
        + struct.pack("<II", 3, 99)  # Item3Data type 3: uint32
        + struct.pack("<I", 1)  # Item3Data type 1: refID
        + R(SKYRIM, 0x16)
        # QuestInstances: uint32 unk; vsval count; QuestInstanceData[count]
        + struct.pack("<I", 5)
        + eb.vsval(1)
        + struct.pack("<I", 6)  # QuestInstanceData: uint32 unk
        + eb.vsval(1)  # {uint32 unk; refID ref}[count]
        + struct.pack("<I", 7)
        + R(SKYRIM, 0x17)
        + eb.vsval(1)  # {refID ref; uint32 unk}[count2]
        + R(SKYRIM, 0x18)
        + struct.pack("<I", 8)
        + struct.pack("<HB", 9, 10)  # uint16 unk; uint8 unk2
        + b"\x01"  # CHANGE_QUEST_ALREADY_RUN: uint8 unk
    )
    assert decode_qust(Reader(body), 0x100, change_flags, CTX) == {
        "flags": {"flag": 1, "unknown": 2},
        "quest_flags": 0x0123,
        "script_delay": 1.5,
        "quest_stages": [
            {"stage": -5, "stage_status_bool": 1},
            {"stage": 10, "stage_status_bool": 0},
        ],
        "quest_objectives": [{"unk": 7, "unk2": 8}],
        "quest_run_data": {
            "unk": 3,
            "quest_run_data_item": [{"unk": 9, "flag": 0, "refs": [0x14]}],
            "quest_run_data_item2": [{"unk": 4, "ref": 0x15}],
            "flag": 1,
            "quest_run_data_item3": {
                "unk1": 11,
                "unk2": 0.5,
                "quest_run_data_item3_data": [{"type": 3, "unk": 99}, {"type": 1, "unk": 0x16}],
            },
        },
        "quest_instances": {
            "unk": 5,
            "quest_instance_data": [
                {
                    "unk": 6,
                    "refs": [{"unk": 7, "ref": 0x17}],
                    "refs2": [{"ref": 0x18, "unk": 8}],
                    "unk2": 9,
                    "unk3": 10,
                }
            ],
        },
        "unk": 1,
    }


def test_flst_added_forms_use_a_uint32_count() -> None:
    body = struct.pack("<IH", 1, 0) + struct.pack("<I", 2) + R(SKYRIM, 5) + R(2, 6)
    out = decode_flst(Reader(body), 0x10, 0x80000001, CTX)
    assert out == {"flags": {"flag": 1, "unknown": 0}, "forms": [5, 0xFF000006]}


# -- global data ----------------------------------------------------------------------------


def test_misc_stat_value_is_signed() -> None:
    data = struct.pack("<I", 1) + eb.wstring("Bounty") + b"\x05" + struct.pack("<i", -1)
    assert decode_global_data(0, data, CTX) == [{"name": "Bounty", "category": 5, "value": -1}]


def test_effects_layout() -> None:
    # vsval count; Effect{float strength; float timestamp; uint32 unknown; RefID effectID};
    # float unknown; float unknown
    data = (
        eb.vsval(1)
        + struct.pack("<ffI", 0.5, 2.0, 3)
        + R(SKYRIM, 0x10)
        + struct.pack("<ff", 7.0, 8.0)
    )
    assert decode_global_data(5, data, CTX) == {
        "image_space_modifiers": [
            {"strength": 0.5, "timestamp": 2.0, "unknown": 3, "effect_id": 0x10}
        ],
        "unknown1": 7.0,
        "unknown2": 8.0,
    }
