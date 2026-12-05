"""Unit tests on hand-made bytes. Run: python3 -I -m pytest tools/tests (from the project folder).

Each test builds bytes from a layout as UESP states it and checks the decoded fields, so
a test fails if the decoder's reading of the layout changes. None of them depend on the
old parser or on a real save.
"""

import json
import struct
import zlib
from collections.abc import Iterable
from pathlib import Path
from typing import TYPE_CHECKING, Any

import essbuild as eb
import pytest

from essdecode import decode, decode_change_form, decode_file, decode_path, lz4block
from essdecode.actor import LocateError, _locate, decode_achr
from essdecode.changeforms import (
    EXPLOSION,
    decode_flst,
    decode_npc,
    decode_qust,
    decode_refr,
    initial_type,
    read_initial_data,
    read_inventory,
)
from essdecode.extradata import read_extra_data
from essdecode.flags import (
    CHANGE_ACTOR_BASE_FACTIONS,
    CHANGE_ACTOR_BASE_SPELLLIST,
    CHANGE_FORM_FLAGS,
    CHANGE_FORM_LIST_ADDED_FORM,
    CHANGE_NPC_FACE,
    CHANGE_QUEST_ALREADY_RUN,
    CHANGE_QUEST_FLAGS,
    CHANGE_QUEST_INSTANCES,
    CHANGE_QUEST_RUNDATA,
    CHANGE_QUEST_STAGES,
    CHANGE_REFR_EXTRA_CREATED_ONLY,
    CHANGE_REFR_EXTRA_ENCOUNTER_ZONE,
    CHANGE_REFR_HAVOK_MOVE,
    CHANGE_REFR_MOVE,
    CHANGE_REFR_PROMOTED,
    CHANGE_REFR_SCALE,
    TYPE_CODE,
)
from essdecode.globaldata import decode_global_data
from essdecode.jsonout import dumps
from essdecode.reader import DecodeError, Reader
from essdecode.refid import PLAYER_BASE, PLAYER_REF, RefIdResolver
from essdecode.savefile import _inflate
from essdecode.spec import Context, FormId, Record

if TYPE_CHECKING:
    from essdecode.savefile import SaveFile

R = eb.refid
SKYRIM = 1  # RefID type: default (Skyrim.esm)


def _ctx(form_id_array: Iterable[int] = ()) -> Context:
    return Context(RefIdResolver(list(form_id_array)))


# -- primitives ------------------------------------------------------------------------


def test_vsval_widths() -> None:
    # UESP example: bytes E1 13 -> 0x04F8
    assert Reader(bytes([0xE1, 0x13])).vsval() == 0x04F8
    assert Reader(bytes([0x08])).vsval() == 2
    assert Reader(bytes([0x02, 0x00, 0x01])).vsval() == 0x10000 >> 2
    for n in (0, 0x3F, 0x40, 0x3FFF, 0x4000, 0x3FFFFF):
        assert Reader(eb.vsval(n)).vsval() == n
    with pytest.raises(DecodeError):
        Reader(bytes([0x03])).vsval()


def test_reader_bounds_fail_loudly() -> None:
    r = Reader(b"\x01\x02", context="test")
    with pytest.raises(DecodeError, match="need 4 bytes"):
        r.uint32()
    r = Reader(b"\x01\x02")
    r.uint8()
    with pytest.raises(DecodeError, match="1 unread"):
        r.expect_end()
    with pytest.raises(DecodeError, match="cannot fit"):
        Reader(b"\x00" * 8).count(3, 4, "x")


def test_refid_types() -> None:
    res = RefIdResolver([0x02001234, 0xFE001816])
    assert res.resolve(0x41C0F2) == 0x0001C0F2  # UESP example: DragonsAbsorbed
    assert res.resolve(0x000000) == 0
    assert res.resolve(0x000001) == 0x02001234
    assert res.resolve(0x000002) == 0xFE001816
    assert res.resolve(0x800010) == 0xFF000010
    with pytest.raises(DecodeError, match="out of range"):
        res.resolve(0x000003)  # past the end of formIDArray
    with pytest.raises(DecodeError, match="type 3"):
        res.resolve(0xC00000)


# -- LZ4 -------------------------------------------------------------------------------


def test_lz4_literals_and_overlapping_match() -> None:
    # token 0x41: 4 literals, match length 1+4; offset 2 -> "abcd" + "cdcdc"; then 0x10 'x'
    src = bytes([0x41]) + b"abcd" + struct.pack("<H", 2) + bytes([0x10]) + b"x"
    assert lz4block.decompress(src, 10) == b"abcdcdcdcx"
    with pytest.raises(DecodeError):
        lz4block.decompress(src, 11)


def test_lz4_output_is_capped_at_declared_size() -> None:
    # one sequence whose match would produce 4 + 15 + 255*40 bytes; header claims 100
    src = (
        bytes([0x4F])
        + b"abcd"
        + struct.pack("<H", 4)
        + bytes([255] * 40 + [0])
        + bytes([0x10])
        + b"x"
    )
    with pytest.raises(DecodeError, match="exceeds the declared 100"):
        lz4block.decompress(src, 100)


def test_truncated_lz4_raises_decode_error() -> None:
    with pytest.raises(DecodeError, match="ends inside"):
        lz4block.decompress(bytes([0xF0]), 100)


# -- file structure (synthetic saves) --------------------------------------------------


def test_synthetic_save_decodes() -> None:
    s = decode_file(eb.build())
    assert s.header.player_name == "Aldric"
    assert s.form_version == 78
    assert s.plugins == ["Skyrim.esm"]
    assert s.light_plugins == []
    assert sorted(s.global_data) == [0, 1, 109, 1000, 1001, 1002, 1003, 1004, 1005]
    assert s.unknown3_table == ["x"]


def test_file_location_table_offset_is_checked() -> None:
    with pytest.raises(DecodeError, match="globalDataTable1 expected"):
        decode_file(eb.build(flt_delta=1))


def test_plugin_info_size_is_checked() -> None:
    with pytest.raises(DecodeError, match="pluginInfoSize"):
        decode_file(eb.build(plugin_info_size_delta=1))


def test_global_data_table3_reads_count_plus_one() -> None:
    # UESP: the stored globalDataTable3Count is one short; 6 entries follow a stored 5
    s = decode_file(eb.build(table3_count=6))
    assert s.file_location_table.global_data_table3_count == 5
    assert sorted(t for t in s.global_data if t >= 1000) == list(range(1000, 1006))


def test_compressed_bodies() -> None:
    plain = decode_file(eb.build())
    lz4 = decode_file(eb.build(compression_type=2, body_transform=eb.lz4_literals))
    zl = decode_file(eb.build(compression_type=1, body_transform=zlib.compress))
    assert lz4.global_data == plain.global_data == zl.global_data


def test_zlib_body_length_is_checked() -> None:
    blob = eb.build(compression_type=1, body_transform=zlib.compress)
    # uncompressedLen sits right after the (empty) screenshot; make it one short
    at = blob.index(b"BretonRace") + len(b"BretonRace") + 2 + 8 + 8 + 8 + 2
    (n,) = struct.unpack_from("<I", blob, at)
    bad = blob[:at] + struct.pack("<I", n - 1) + blob[at + 4 :]
    with pytest.raises(DecodeError, match="zlib"):
        decode_file(bad)


def test_change_form_header_checks() -> None:
    ok = eb.change_form_record(R(SKYRIM, 0x1234), 0, TYPE_CODE["FLST"], b"")
    assert decode_file(eb.build(change_forms=[ok])).change_forms[0].form_id == 0x1234
    bad_type = eb.change_form_record(R(SKYRIM, 0x1234), 0, 55, b"")
    with pytest.raises(DecodeError, match="change form type 55"):
        decode_file(eb.build(change_forms=[bad_type]))
    bad_ref = eb.change_form_record(R(0, 5), 0, TYPE_CODE["FLST"], b"")  # formIDArray is empty
    with pytest.raises(DecodeError, match="change form header"):
        decode_file(eb.build(change_forms=[bad_ref]))


def test_compressed_change_form_is_inflated_and_checked() -> None:
    data = bytes(range(40))
    cf = eb.change_form_record(R(SKYRIM, 1), 0, TYPE_CODE["BOOK"], data, compress=True)
    s = decode_file(eb.build(change_forms=[cf]))
    assert s.change_forms[0].data == data
    assert s.change_forms[0].compressed
    bad = eb.change_form_record(R(SKYRIM, 1), 0, TYPE_CODE["BOOK"], data, compress=True, length2=39)
    with pytest.raises(DecodeError, match="zlib"):
        decode_file(eb.build(change_forms=[bad]))


def test_compressed_change_forms_together_are_held_to_a_limit() -> None:
    # Two forms of 1,000 zeros each: within a 2,000-byte limit, refused under a 1,500-byte one.
    zeros = bytes(1000)
    forms = [
        eb.change_form_record(R(SKYRIM, 1), 0, TYPE_CODE["BOOK"], zeros, compress=True),
        eb.change_form_record(R(SKYRIM, 2), 0, TYPE_CODE["BOOK"], zeros, compress=True),
    ]
    blob = eb.build(change_forms=forms)
    assert len(decode_file(blob, max_inflated_change_forms=2000).change_forms) == 2
    with pytest.raises(DecodeError, match="inflate to more than 1500 bytes"):
        decode_file(blob, max_inflated_change_forms=1500)


def test_zlib_declared_size_zero_is_refused_before_inflating() -> None:

    with pytest.raises(DecodeError, match="declared inflated size 0"):
        _inflate(zlib.compress(bytes(10_000)), 0, "t")


def test_filetime_out_of_range_is_a_decode_error() -> None:
    player = eb.change_form_record(R(SKYRIM, 0x14), 0, TYPE_CODE["ACHR"], bytes(8) + bytes(80))
    s = decode_file(eb.build(filetime=2**64 - 1, change_forms=[player]))
    with pytest.raises(DecodeError, match="filetime"):
        decode(s)


def test_truncated_save_raises_decode_error() -> None:
    with pytest.raises(DecodeError):
        decode_file(b"TESV_SAVEGAME" + b"\x10\x00")
    with pytest.raises(DecodeError, match="magic"):
        decode_file(b"NOT_A_SAVE_AT_ALL")
    blob = eb.build()
    for cut in range(14, len(blob), 7):
        with pytest.raises(DecodeError):
            decode_file(blob[:cut])


# -- global data -----------------------------------------------------------------------


def test_global_data_decoders() -> None:
    ctx = _ctx()
    misc = (
        struct.pack("<I", 1)
        + eb.wstring("Locations Discovered")
        + bytes([0])
        + struct.pack("<i", 42)
    )
    assert decode_global_data(0, misc, ctx) == [
        {"name": "Locations Discovered", "category": 0, "value": 42}
    ]
    loc = (
        struct.pack("<I", 9)
        + R(SKYRIM, 0x3C)
        + struct.pack("<ii", -1, 2)
        + R(SKYRIM, 0x3C)
        + struct.pack("<fff", 1, 2, 3)
    )
    assert "unk" not in decode_global_data(1, loc, ctx)
    assert decode_global_data(1, loc + b"\x05", ctx)["unk"] == 5
    gv = eb.vsval(1) + R(SKYRIM, 0x1C0F2) + struct.pack("<f", 3.0)
    assert decode_global_data(3, gv, ctx) == [{"form_id": FormId(0x1C0F2), "value": 3.0}]
    fav = eb.vsval(2) + R(SKYRIM, 1) + R(SKYRIM, 2) + eb.vsval(0)
    assert decode_global_data(109, fav, ctx) == {"favorited_magics": [1, 2], "magic_hot_keys": []}
    pairs = struct.pack("<I", 1) + R(SKYRIM, 3) + R(SKYRIM, 4)
    assert decode_global_data(112, pairs, ctx) == [{"ingredient0": 3, "ingredient1": 4}]
    with pytest.raises(DecodeError, match="1 unread"):
        decode_global_data(112, pairs + b"\x00", ctx)


def test_created_objects_layout() -> None:
    effect = R(SKYRIM, 0x3EB15) + struct.pack("<fIIf", 25.0, 60, 0, 10.5)
    potion = R(2, 0x10) + struct.pack("<I", 1) + eb.vsval(1) + effect
    data = eb.vsval(0) + eb.vsval(0) + eb.vsval(1) + potion + eb.vsval(0)
    got = decode_global_data(4, data, _ctx())
    assert got["potion_table"] == [
        {
            "ref_id": 0xFF000010,
            "times_used": 1,
            "effects": [
                {
                    "effect_id": 0x3EB15,
                    "info": {"magnitude": 25.0, "duration": 60, "area": 0},
                    "price": 10.5,
                }
            ],
        }
    ]


# -- change form bodies ----------------------------------------------------------------


def test_initial_type_rules() -> None:
    assert initial_type(0xFF000001, 0) == 5
    assert initial_type(0x14, CHANGE_REFR_PROMOTED | CHANGE_REFR_MOVE) == 6
    assert initial_type(0x14, CHANGE_REFR_HAVOK_MOVE) == 4
    assert initial_type(0x14, 0) == 0


@pytest.mark.parametrize(
    ("itype", "size"), [(0, 0), (1, 8), (2, 10), (3, 4), (4, 27), (5, 31), (6, 34)]
)
def test_initial_type_sizes_match_uesp(itype: int, size: int) -> None:
    r = Reader(bytes(60))  # all-zero: null RefIDs, zero floats
    read_initial_data(r, itype, _ctx())
    assert r.pos == size


def test_refr_extra_data_flags_follow_uesp() -> None:
    # UESP REFR Changeform: ENCOUNTER_ZONE etc. bring extra data; EXTRA_CREATED_ONLY does not
    data = eb.vsval(1) + bytes([33]) + R(SKYRIM, 7)
    out = decode_refr(Reader(data), 0x1234, CHANGE_REFR_EXTRA_ENCOUNTER_ZONE, _ctx())
    assert out["extra_data"] == [{"type": 33, "name": "Ownership", "owner": FormId(7)}]
    assert "extra_data" not in decode_refr(
        Reader(b""),
        0x1234,
        CHANGE_REFR_EXTRA_CREATED_ONLY,
        _ctx(),
    )


def test_refr_explosion_recognised_by_exact_fit() -> None:

    init5 = (
        R(SKYRIM, 0x3C) + bytes(24) + b"\x00" + R(SKYRIM, 0x1234)
    )  # initial type 5 (created form)
    expl = bytes(16 + 8 + 8 + 12 + 12 + 4) + R(SKYRIM, 1) * 4 + bytes(4 + 4) + b"\x00"
    out = decode_refr(Reader(init5 + expl), 0xFF000001, CHANGE_REFR_MOVE, _ctx())
    assert out["explosion"]["flag"] == 0
    assert out["explosion"]["refs"] == [1, 1, 1, 1]
    assert len(EXPLOSION) == 10
    with pytest.raises(DecodeError, match="unread"):  # one byte short of an Explosion
        decode_refr(Reader(init5 + expl[:-2]), 0xFF000001, CHANGE_REFR_MOVE, _ctx())


def test_refr_strict_and_unparsed() -> None:
    data = struct.pack("<f", 2.0) + b"\xaa"
    with pytest.raises(DecodeError, match="1 unread"):
        decode_refr(Reader(data), 0x1234, CHANGE_REFR_SCALE, _ctx())
    out = decode_refr(Reader(data), 0x1234, CHANGE_REFR_SCALE, _ctx(), strict=False)
    assert out["scale"] == 2.0
    assert out["unparsed"] == b"\xaa"


def test_npc_body() -> None:
    flags = (
        CHANGE_FORM_FLAGS
        | CHANGE_ACTOR_BASE_FACTIONS
        | CHANGE_ACTOR_BASE_SPELLLIST
        | CHANGE_NPC_FACE
    )
    data = (
        struct.pack("<IH", 9, 0)
        + eb.vsval(1)
        + R(SKYRIM, 0x13)
        + struct.pack("<b", -1)
        + eb.vsval(1)
        + R(SKYRIM, 0x12FCD)
        + eb.vsval(0)
        + eb.vsval(0)
        + bytes([1])
        + R(SKYRIM, 0xA0)
        + bytes(4)
        + R(SKYRIM, 0xA1)
        + eb.vsval(1)
        + R(SKYRIM, 0xA2)
        + bytes([1])
        + struct.pack("<I", 1)
        + struct.pack("<f", 0.5)
        + struct.pack("<Ii", 1, 3)
    )
    out = decode_npc(Reader(data), 7, flags, _ctx())
    assert out["flags"] == {"flag": 9, "unknown": 0}
    assert out["factions"] == [{"faction_id": 0x13, "rank": -1}]
    assert out["spells"] == [0x12FCD]
    assert out["leveledspells"] == []
    assert out["shouts"] == []
    assert out["face"]["head_parts"] == [0xA2]
    assert out["face"]["face_morphs"] == [0.5]
    assert out["face"]["face_part_presets"] == [3]


def test_qust_stages() -> None:
    data = (
        struct.pack("<H", 3) + eb.vsval(2) + struct.pack("<hB", 10, 1) + struct.pack("<hB", 20, 0)
    )
    out = decode_qust(Reader(data), 0x100, CHANGE_QUEST_FLAGS | CHANGE_QUEST_STAGES, _ctx())
    assert out["quest_flags"] == 3
    assert out["quest_stages"] == [
        {"stage": 10, "stage_status_bool": 1},
        {"stage": 20, "stage_status_bool": 0},
    ]
    with pytest.raises(DecodeError, match="1 unread"):
        decode_qust(Reader(data + b"\x00"), 0x100, CHANGE_QUEST_FLAGS | CHANGE_QUEST_STAGES, _ctx())


def test_qust_run_data_instances_and_already_run() -> None:
    item = struct.pack("<IB", 1, 0) + R(SKYRIM, 0x14)  # flag 0 -> 1 ref
    item5 = struct.pack("<IB", 2, 1) + R(SKYRIM, 1) * 5  # flag != 0 -> 5 refs
    item2 = struct.pack("<I", 3) + R(SKYRIM, 2)
    item3 = (
        struct.pack("<IfI", 7, 0.5, 3)
        + struct.pack("<I", 1)
        + R(SKYRIM, 0x14)
        + struct.pack("<II", 3, 99)
        + struct.pack("<I", 0)
        + R(0, 0)
    )  # types 1, 3, 0 (inferred)
    run = (
        bytes([9])
        + struct.pack("<I", 2)
        + item
        + item5
        + struct.pack("<I", 1)
        + item2
        + b"\x01"
        + item3
    )
    inst = (
        struct.pack("<I", 4)
        + eb.vsval(1)
        + struct.pack("<I", 5)
        + eb.vsval(1)
        + struct.pack("<I", 6)
        + R(SKYRIM, 3)
        + eb.vsval(1)
        + R(SKYRIM, 4)
        + struct.pack("<I", 7)
        + struct.pack("<HB", 8, 9)
    )
    flags = CHANGE_QUEST_RUNDATA | CHANGE_QUEST_INSTANCES | CHANGE_QUEST_ALREADY_RUN
    out = decode_qust(Reader(run + inst + b"\x01"), 0x100, flags, _ctx())
    rd: Any = out["quest_run_data"]
    assert [len(i["refs"]) for i in rd["quest_run_data_item"]] == [1, 5]
    assert rd["quest_run_data_item2"] == [{"unk": 3, "ref": 2}]
    assert [d["type"] for d in rd["quest_run_data_item3"]["quest_run_data_item3_data"]] == [1, 3, 0]
    qi = out["quest_instances"]["quest_instance_data"][0]
    assert qi["refs"] == [{"unk": 6, "ref": 3}]
    assert qi["refs2"] == [{"ref": 4, "unk": 7}]
    assert (qi["unk2"], qi["unk3"]) == (8, 9)
    assert out["unk"] == 1
    bad = run.replace(struct.pack("<II", 3, 99), struct.pack("<II", 5, 99))
    with pytest.raises(DecodeError, match="type 5 is undocumented"):
        decode_qust(Reader(bad + inst + b"\x01"), 0x100, flags, _ctx())


def test_flst_body() -> None:
    data = struct.pack("<I", 2) + R(SKYRIM, 5) + R(2, 6)
    assert decode_flst(Reader(data), 0x10, CHANGE_FORM_LIST_ADDED_FORM, _ctx()) == {
        "forms": [5, 0xFF000006]
    }


def test_types_without_decoder_stay_raw() -> None:
    s = decode_file(
        eb.build(
            change_forms=[eb.change_form_record(R(SKYRIM, 1), 0x40, TYPE_CODE["BOOK"], b"\x01")]
        )
    )
    assert decode_change_form(s.change_forms[0], Context(s.resolver)) == {"raw": b"\x01"}


# -- extra data ------------------------------------------------------------------------


def _extra(code: int, payload: bytes) -> Any:
    r = Reader(eb.vsval(1) + bytes([code]) + payload)
    got = read_extra_data(r, _ctx())
    r.expect_end()
    return got[0]


def test_extra_data_entries() -> None:
    # count 2: Worn (22, no data), Ownership (33, refID 40 00 07)
    r = Reader(bytes([0x08, 22, 33, 0x40, 0x00, 0x07]))
    got = read_extra_data(r, _ctx())
    assert [e["name"] for e in got] == ["Worn", "Ownership"]
    assert got[1]["owner"] == FormId(7)
    r.expect_end()


def test_inventory_item_has_list_of_extra_data_lists() -> None:
    # one item: refID 0000000F (gold), count 100, 2 stacks: [] and [Worn]
    data = bytes([0x04, 0x40, 0x00, 0x0F]) + struct.pack("<i", 100) + bytes([0x08, 0x00, 0x04, 22])
    r = Reader(data)
    inv = read_inventory(r, _ctx())
    r.expect_end()
    assert inv == [
        {
            "item": FormId(0xF),
            "item_count": 100,
            "extra_datas": [[], [{"type": 22, "name": "Worn"}]],
        }
    ]


def test_unknown_extra_type_raises() -> None:
    with pytest.raises(DecodeError, match="unknown extra data type 200"):
        read_extra_data(Reader(bytes([0x04, 200])), _ctx())


def test_package_data_and_trespass_package() -> None:
    assert _extra(108, b"\xff")["data"] == {"unk": 0xFF}
    with pytest.raises(DecodeError, match="PackageData: unk = 0x12"):
        _extra(108, b"\x12")
    assert _extra(26, R(0, 0))["data"] == {"unk": 0}
    with pytest.raises(DecodeError, match="TresPassPackage"):
        _extra(26, R(SKYRIM, 1))


def test_attached_arrows_3d_branches() -> None:
    full = R(SKYRIM, 1) + struct.pack("<HI", 1, 2) + struct.pack("<8f", *range(8))
    payload = (
        eb.vsval(3)
        + R(0, 0)
        + R(SKYRIM, 1)
        + struct.pack("<H", 0xFFFF)
        + full
        + struct.pack("<HH", 4, 5)
    )
    arrows = _extra(152, payload)["arrows"]
    assert arrows[0] == {"ref": 0}
    assert arrows[1] == {"ref": 1, "unkn_u16": 0xFFFF}
    assert arrows[2]["unk2"] == 2
    assert arrows[2]["unks"] == [float(i) for i in range(8)]


def test_text_display_data_text_only_for_minus_two_and_null_refs() -> None:
    with_text = R(0, 0) + R(0, 0) + struct.pack("<i", -2) + eb.wstring("Lydia")
    assert _extra(153, with_text)["data"]["text"] == "Lydia"
    without = R(SKYRIM, 1) + R(0, 0) + struct.pack("<i", -2)
    assert "text" not in _extra(153, without)["data"]


def test_leveled_creature_embeds_npc_body() -> None:
    payload = (
        R(SKYRIM, 1) + R(SKYRIM, 2) + struct.pack("<I", CHANGE_ACTOR_BASE_FACTIONS) + eb.vsval(0)
    )
    assert _extra(45, payload)["data"]["npc"] == {"factions": []}


def test_scripted_anim_dependence_uses_uint32_count() -> None:
    payload = struct.pack("<I", 1) + R(SKYRIM, 1) + struct.pack("<I", 9)
    assert _extra(175, payload)["deps"] == [{"ref": 1, "unk": 9}]


def test_follower_swim_breadcrumbs() -> None:
    crumb = (
        struct.pack("<3f", 1, 2, 3)
        + R(SKYRIM, 1)
        + struct.pack("<3f", 4, 5, 6)
        + R(SKYRIM, 2)
        + b"\x07"
    )
    payload = (
        struct.pack("<3f", 0, 0, 0) + R(SKYRIM, 3) + struct.pack("<I", 8) + eb.vsval(1) + crumb
    )
    e = _extra(135, payload)
    assert e["breadcrumbs"][0]["ref2"] == 2
    assert e["breadcrumbs"][0]["unk2"] == 7


# -- inferred player state -------------------------------------------------------------


def test_locate_requires_exactly_one_match() -> None:
    def at_x(d: bytes, p: int, ctx: Context) -> tuple[Record, int] | None:
        return ({"x": p}, p + 1) if d[p : p + 1] == b"X" else None

    assert _locate(b"..X....", 0, at_x, _ctx(), "x")[0] == 2
    with pytest.raises(LocateError, match="more than one"):
        _locate(b"..X..X..", 0, at_x, _ctx(), "x")
    with pytest.raises(LocateError, match="none"):
        _locate(b"....", 0, at_x, _ctx(), "x")


def test_savefile_change_form_lookup() -> None:
    forms = [
        eb.change_form_record(R(SKYRIM, 5), 0, TYPE_CODE["BOOK"], b""),
        eb.change_form_record(R(SKYRIM, 5), 0, TYPE_CODE["FLST"], b""),
    ]
    s: SaveFile = decode_file(eb.build(change_forms=forms))
    assert s.change_form(5).type_code == TYPE_CODE["BOOK"]
    assert s.change_form(5, TYPE_CODE["FLST"]).type_code == TYPE_CODE["FLST"]
    assert s.change_form(6) is None


# The base table needs 20+ rising indices starting at 0-5; perks need 3+ entries.
_BASE = [(i, float(i)) for i in range(2, 30)]
_MODS = [(32, (-75.0, 0.0, 0.0)), (132, (1.0, 2.0, 3.0))]
_PERKS = [(0x000BABE4, 1), (0x000581E7, 3), (0x000F2CA7, 1)]


def _player_achr_body(tail: bytes) -> bytes:
    # flags 0: initial type 0 (no data), then unknownInteger uint32 and unknownData[4]
    return struct.pack("<I", 7) + b"\x01\x02\x03\x04" + tail


def test_player_tail_inferred_layout() -> None:
    tail = eb.player_tail(
        base=_BASE, modifiers=_MODS, spells=[0x12FCD], perks=_PERKS, perk_list_2=[0x000581E7]
    )
    out = decode_achr(Reader(_player_achr_body(tail)), PLAYER_REF, 0, _ctx())
    assert out["unknown_integer"] == 7
    inf: Any = out["inferred"]
    head = inf["process_head"]
    assert head["kind"] == 1
    assert [e["actor_value"] for e in head["actor_values_1"]] == [24, 25]
    assert head["actor_values_2"] == [{"actor_value": 24, "value": 110.0, "unknown": 0}]
    assert [e["actor_value"] for e in inf["base_actor_values"]] == list(range(2, 30))
    # a modifier index is a signed byte widened to int32: -124 means 132
    assert inf["actor_value_modifiers"] == [
        {"actor_value": 32, "values": [-75.0, 0.0, 0.0]},
        {"actor_value": 132, "values": [1.0, 2.0, 3.0]},
    ]
    assert inf["spells"] == [0x12FCD]
    assert inf["perks"] == [{"perk": p, "rank": r} for p, r in _PERKS]
    assert inf["perk_list_2"] == [0x000581E7]
    spans = inf["spans"]
    assert spans["undecoded_1"][1] - spans["undecoded_1"][0] == 5
    assert spans["undecoded_3"] == [len(tail) - 5, len(tail)]
    assert spans["process_head"][0] == 0


def test_other_actors_keep_their_tail_as_bytes() -> None:
    out = decode_achr(Reader(_player_achr_body(b"\xaa\xbb")), 0x1234, 0, _ctx())
    assert out["undocumented"] == b"\xaa\xbb"


@pytest.mark.parametrize(
    ("change", "error"),
    [
        ({"perks": _PERKS[:2]}, "perks: expected exactly one match"),  # < 3 perks
        ({"perk_list_2": [0x00012345]}, "perks: expected exactly one match"),  # not in perks
        ({"base": _BASE[:5]}, "actor value tables: expected exactly one match"),  # < 20
        ({"base": [(i + 10, 1.0) for i in range(25)]}, "actor value tables"),  # starts past 5
        ({"spells": []}, "actor value tables"),  # spell list must not be empty
    ],
)
def test_player_tail_structures_must_match_exactly_once(change: dict[str, Any], error: str) -> None:
    args: dict[str, Any] = {
        "base": _BASE,
        "modifiers": _MODS,
        "spells": [0x12FCD],
        "perks": _PERKS,
        "perk_list_2": [0x000581E7],
    }
    tail = eb.player_tail(**{**args, **change})
    with pytest.raises(LocateError, match=error):
        decode_achr(Reader(_player_achr_body(tail)), PLAYER_REF, 0, _ctx())


def test_process_head_kind_other_than_1_is_refused() -> None:
    tail = struct.pack("<fIB", 0.0, 0, 2) + bytes(60)
    with pytest.raises(DecodeError, match="process head kind 2"):
        decode_achr(Reader(_player_achr_body(tail)), PLAYER_REF, 0, _ctx())


def test_actor_value_index_over_255_is_refused() -> None:
    tail = struct.pack("<fIB", 0.0, 0, 1) + bytes(48) + eb.actor_value_list_9([(256, 1.0)])
    with pytest.raises(DecodeError, match="actor value index 256"):
        decode_achr(Reader(_player_achr_body(tail)), PLAYER_REF, 0, _ctx())


def _record(kind_value: int, type_sig: str, data: bytes) -> bytes:
    return eb.change_form_record(R(SKYRIM, kind_value), 0, TYPE_CODE[type_sig], data)


def test_decode_whole_save_selects_forms_and_records_errors() -> None:
    tail = eb.player_tail(
        base=_BASE, modifiers=_MODS, spells=[0x12FCD], perks=_PERKS, perk_list_2=[0x000581E7]
    )
    forms = [
        _record(PLAYER_REF, "ACHR", _player_achr_body(tail)),
        _record(PLAYER_BASE, "NPC_", b""),
        _record(0x100, "QUST", b""),  # flags 0, empty body: decodes
        _record(0x101, "QUST", b"\xff"),  # one stray byte: strict decoding fails
        _record(0x200, "BOOK", b"\x01"),  # not selected
    ]
    save = decode_file(eb.build(change_forms=forms))
    out: Any = decode(save, types={"QUST"}, form_ids={0x200})
    assert out["player"]["type"] == "ACHR"
    assert out["player"]["data"]["inferred"]["spells"] == [0x12FCD]
    assert out["player_base"]["data"] == {}
    assert out["change_form_counts"] == {"ACHR": 1, "NPC_": 1, "QUST": 2, "BOOK": 1}
    assert [cf["form_id"] for cf in out["change_forms"]] == [0x100, 0x101, 0x200]
    assert out["change_forms"][0]["data"] == {}
    assert "unread bytes" in out["change_forms"][1]["error"]
    assert out["change_forms"][1]["raw"] == b"\xff"
    assert out["change_forms"][2]["data"] == {"raw": b"\x01"}
    assert out["decode_errors"] == {"QUST": 1}
    assert out["file_location_table"]["change_form_count"] == len(forms)
    json.loads(dumps(out))


def test_decode_requires_the_player() -> None:
    with pytest.raises(DecodeError, match="no player ACHR"):
        decode(decode_file(eb.build()))


def test_decode_path_reads_the_file(tmp_path: Path) -> None:
    tail = eb.player_tail(
        base=_BASE, modifiers=_MODS, spells=[0x12FCD], perks=_PERKS, perk_list_2=[0x000581E7]
    )
    path = tmp_path / "SAVE.ess"
    path.write_bytes(eb.build(change_forms=[_record(PLAYER_REF, "ACHR", _player_achr_body(tail))]))
    out: Any = decode_path(str(path), include_raw_global_data=True)
    assert out["player_base"] is None
    assert out["global_data"]["1000"]["raw"] == b""
