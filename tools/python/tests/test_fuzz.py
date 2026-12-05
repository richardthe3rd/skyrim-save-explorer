"""Property tests: malformed input must fail with DecodeError and nothing else.

Save files are untrusted. Every reader, decompressor and body decoder is fed arbitrary or
corrupted bytes (and arbitrary change flags); any exception other than DecodeError
(IndexError, struct.error, KeyError, OverflowError, MemoryError, ...) is a bug in the
bounds checking. Where a decode succeeds, its result must be writable as JSON.

Hypothesis shrinks a failing input to a small example and prints it; add it as a unit
test in test_units.py when fixing the bug.
"""

import json
import struct

import essbuild as eb
import pytest
from hypothesis import example, given
from hypothesis import strategies as st

from essdecode import DecodeError, decode, decode_file, lz4block
from essdecode.changeforms import FLST_PARTS, QUST_PARTS, decode_flst, decode_npc, decode_qust
from essdecode.decode import CHANGE_FORM_DECODERS, ChangeFormDecoder
from essdecode.extradata import EXTRA_DATA_TYPES, read_extra_data
from essdecode.globaldata import DECODERS as GLOBAL_DATA_DECODERS
from essdecode.globaldata import decode_global_data
from essdecode.jsonout import dumps
from essdecode.npc import NPC_PARTS
from essdecode.reader import Reader
from essdecode.refid import PLAYER_REF, RefIdResolver
from essdecode.spec import Array, Bytes, Context, FlaggedParts, Float32s, Layout, Value

# A small formIDArray, so that some type-0 RefIDs resolve and others are out of range.
CTX = Context(RefIdResolver([0x0001A2B3, 0x02000D61, 0xFE000801]))

# Form IDs that select different paths: the player's ACHR tail, an ordinary reference,
# and a created reference (initial type 5).
FORM_IDS = st.sampled_from([PLAYER_REF, 0x00012345, 0xFF000801])
FLAGS = st.integers(min_value=0, max_value=0xFFFFFFFF)
BODY = st.binary(max_size=600)

# Example counts come from the Hypothesis profile loaded in tests/conftest.py.


def _check_json(value: Value) -> None:
    """Check that a successful decode serialises to valid JSON."""
    json.loads(dumps(value, indent=None))


# -- primitives ------------------------------------------------------------------------


@given(
    st.binary(max_size=16),
    st.sampled_from(
        [
            "uint8",
            "int8",
            "uint16",
            "int16",
            "uint32",
            "int32",
            "uint64",
            "float32",
            "wstring",
            "vsval",
            "refid_raw",
        ]
    ),
)
def test_reader_primitives_raise_only_decode_error(data: bytes, method: str) -> None:
    r = Reader(data)
    try:
        getattr(r, method)()
    except DecodeError:
        return
    assert 0 < r.pos <= len(data)


@given(st.integers(min_value=0, max_value=0x3FFFFF))
def test_vsval_round_trips(n: int) -> None:
    r = Reader(eb.vsval(n))
    assert r.vsval() == n
    assert r.at_end()


# -- decompression ---------------------------------------------------------------------


@given(st.binary(max_size=300), st.integers(min_value=0, max_value=4096))
@example(b"\xf0", 100)  # literal length extension cut off
@example(b"\x1f\x00\x01\x00", 30)  # match offset ok, match length extension cut off
@example(b"\x00\x00\x00", 4)  # offset 0
def test_lz4_raises_only_decode_error(src: bytes, size: int) -> None:
    try:
        out = lz4block.decompress(src, size)
    except DecodeError:
        return
    assert len(out) == size


@given(st.binary(max_size=2000))
def test_lz4_literal_blocks_round_trip(data: bytes) -> None:
    assert lz4block.decompress(eb.lz4_literals(data), len(data)) == data


@given(st.binary(min_size=1, max_size=14), st.integers(min_value=1, max_value=18))
def test_lz4_overlapping_match_repeats_the_pattern(pattern: bytes, match_len: int) -> None:
    # literals = pattern, then one match at offset len(pattern) of match_len bytes (4-18,
    # so the length fits the token nibble); an overlapping match repeats the pattern
    n = len(pattern)
    match_len = max(match_len, lz4block.MIN_MATCH)
    block = bytes([n << 4 | (match_len - 4)]) + pattern + struct.pack("<H", n) + b"\x00"
    expected = (pattern * (match_len // n + 2))[: n + match_len]
    assert lz4block.decompress(block, n + match_len) == expected


# -- whole files -----------------------------------------------------------------------

_SYNTHETIC = eb.build()


@st.composite
def corrupted_saves(draw: st.DrawFn) -> bytes:
    """Generate a valid synthetic save with a few bytes overwritten, inserted or cut off."""
    data = bytearray(_SYNTHETIC)
    for _ in range(draw(st.integers(min_value=1, max_value=4))):
        i = draw(st.integers(min_value=0, max_value=len(data) - 1))
        action = draw(st.sampled_from(["set", "insert", "delete", "truncate"]))
        if action == "set":
            data[i] = draw(st.integers(min_value=0, max_value=255))
        elif action == "insert":
            data[i:i] = draw(st.binary(min_size=1, max_size=4))
        elif action == "delete":
            del data[i]
        else:
            del data[i:]
        if not data:
            break
    return bytes(data)


@given(corrupted_saves())
def test_corrupted_files_raise_only_decode_error(blob: bytes) -> None:
    try:
        save = decode_file(blob)
        result = decode(save, types={"REFR", "ACHR", "NPC_", "QUST", "FLST"})
    except DecodeError:
        return
    _check_json(result)


# -- change form bodies, extra data, global data ---------------------------------------


@given(st.sampled_from(sorted(CHANGE_FORM_DECODERS)), FORM_IDS, FLAGS, BODY, st.booleans())
def test_change_form_bodies_raise_only_decode_error(
    sig: str, form_id: int, flags: int, body: bytes, strict: bool
) -> None:
    try:
        out = CHANGE_FORM_DECODERS[sig](Reader(body), form_id, flags, CTX, strict)
    except DecodeError:
        return
    _check_json(out)


@given(st.sampled_from(sorted(EXTRA_DATA_TYPES)), st.binary(max_size=200))
def test_extra_data_raises_only_decode_error(code: int, payload: bytes) -> None:
    r = Reader(eb.vsval(1) + bytes([code]) + payload)
    try:
        out = read_extra_data(r, CTX)
    except DecodeError:
        return
    _check_json(out)


@given(st.binary(max_size=200))
def test_extra_data_lists_raise_only_decode_error(data: bytes) -> None:
    try:
        read_extra_data(Reader(data), CTX)
    except DecodeError:
        return


@given(st.sampled_from(sorted(GLOBAL_DATA_DECODERS)), st.binary(max_size=300))
def test_global_data_raises_only_decode_error(gtype: int, data: bytes) -> None:
    try:
        out = decode_global_data(gtype, data, CTX)
    except DecodeError:
        return
    _check_json(out)


# -- generated from the layout tables: the layout interpreter (spec.py) -------------------
#
# These generate bytes from essdecode's own layout tables (EXTRA_DATA_TYPES, NPC_PARTS,
# QUST_PARTS, FLST_PARTS) and check that the decoder consumes them exactly. Because the
# generator reads the same tables as the decoder, a wrong entry in a table changes both
# and passes. They test the interpreter of the layout mini-language (spec.read and
# read_flagged_parts: arrays, counts, nesting, flag gating) against this file's reading of
# that language. They say nothing about whether a table matches UESP; that is what
# test_uesp_spec.py and the real-save tests are for.

_PRIMITIVE_BYTES: dict[str, st.SearchStrategy[bytes]] = {
    "uint8": st.integers(0, 0xFF).map(lambda v: struct.pack("<B", v)),
    "int8": st.integers(-0x80, 0x7F).map(lambda v: struct.pack("<b", v)),
    "uint16": st.integers(0, 0xFFFF).map(lambda v: struct.pack("<H", v)),
    "int16": st.integers(-0x8000, 0x7FFF).map(lambda v: struct.pack("<h", v)),
    "uint32": st.integers(0, 0xFFFFFFFF).map(lambda v: struct.pack("<I", v)),
    "int32": st.integers(-(2**31), 2**31 - 1).map(lambda v: struct.pack("<i", v)),
    "float32": st.binary(min_size=4, max_size=4),
    "vsval": st.integers(0, 0x3FFFFF).map(eb.vsval),
    "wstring": st.binary(max_size=12).map(lambda b: struct.pack("<H", len(b)) + b),
    # RefID type 1 (Skyrim.esm): always resolves
    "refid": st.integers(0, 0x3FFFFF).map(lambda v: eb.refid(1, v)),
}


def layout_bytes(t: Layout) -> st.SearchStrategy[bytes] | None:
    """Bytes that conform to layout `t`, or None if `t` contains a callable."""
    if isinstance(t, str):
        return _PRIMITIVE_BYTES[t]
    if isinstance(t, (Float32s, Bytes)):
        size = 4 * t.n if isinstance(t, Float32s) else t.n
        return st.binary(min_size=size, max_size=size)
    if isinstance(t, Array):
        item = layout_bytes(t.item)
        if item is None:
            return None
        if isinstance(t.n, int):
            return st.lists(item, min_size=t.n, max_size=t.n).map(b"".join)
        prefix = eb.vsval if t.n == "vsval" else (lambda k: struct.pack("<I", k))
        return st.lists(item, max_size=3).map(lambda xs: prefix(len(xs)) + b"".join(xs))
    if isinstance(t, list):
        parts = [layout_bytes(ft) for _, ft in t]
        if any(p is None for p in parts):
            return None
        return st.tuples(*[p for p in parts if p is not None]).map(b"".join)
    return None


_STRUCT_EXTRA_TYPES = sorted(
    code
    for code, (_, layout) in EXTRA_DATA_TYPES.items()
    if isinstance(layout, list) and layout_bytes(layout) is not None
)


@st.composite
def extra_entries(draw: st.DrawFn) -> tuple[int, bytes]:
    code = draw(st.sampled_from(_STRUCT_EXTRA_TYPES))
    payload = layout_bytes(EXTRA_DATA_TYPES[code][1])
    assert payload is not None
    return code, draw(payload)


@given(extra_entries())
def test_layout_interpreter_consumes_table_shaped_extra_data(entry: tuple[int, bytes]) -> None:
    code, payload = entry
    r = Reader(eb.vsval(1) + bytes([code]) + payload)
    (out,) = read_extra_data(r, CTX)
    r.expect_end()
    assert out["type"] == code
    _check_json(out)


@st.composite
def flagged_bodies(draw: st.DrawFn, parts: FlaggedParts) -> tuple[int, bytes]:
    """Change flags plus a body holding exactly the parts those flags select."""
    flags, body = 0, b""
    for flag, fields in parts:
        gen = layout_bytes(fields)
        if gen is not None and draw(st.booleans()):
            flags |= flag
            body += draw(gen)
    return flags, body


@pytest.mark.parametrize(
    ("decoder", "parts"),
    [(decode_npc, NPC_PARTS), (decode_qust, QUST_PARTS), (decode_flst, FLST_PARTS)],
    ids=["NPC_", "QUST", "FLST"],
)
@given(data=st.data())
def test_layout_interpreter_consumes_table_shaped_change_form_bodies(
    decoder: ChangeFormDecoder, parts: FlaggedParts, data: st.DataObject
) -> None:
    flags, body = data.draw(flagged_bodies(parts))
    strict = True  # the body must be consumed to its last byte
    out = decoder(Reader(body), 0x12345, flags, CTX, strict)
    assert "unparsed" not in out
    _check_json(out)
