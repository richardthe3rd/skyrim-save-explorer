"""Builds small synthetic .ess files for the unit tests.

Writes the layout described in essdecode/savefile.py (UESP "Save File Format"), so the
tests exercise the File Location Table checks, the plugin-size check, global data
tables, change form headers and the trailing arrays without needing a real save.
"""

import struct
import zlib
from collections.abc import Callable, Sequence

MAGIC = b"TESV_SAVEGAME"


def wstring(s: str) -> bytes:
    b = s.encode("cp1252")
    return struct.pack("<H", len(b)) + b


def vsval(n: int) -> bytes:
    if n < 0x40:
        return bytes([n << 2])
    if n < 0x4000:
        return struct.pack("<H", n << 2 | 1)
    return struct.pack("<I", n << 2 | 2)[:3]


def refid(kind: int, value: int) -> bytes:
    raw = kind << 22 | value
    return bytes([raw >> 16 & 0xFF, raw >> 8 & 0xFF, raw & 0xFF])


def header(compression_type: int = 0, filetime: int = 133_000_000_000_000_000) -> bytes:
    return (
        struct.pack("<II", 12, 7)
        + wstring("Aldric")
        + struct.pack("<I", 10)
        + wstring("Whiterun")
        + wstring("001.02.03")
        + wstring("BretonRace")
        + struct.pack("<Hff", 0, 1.0, 2.0)
        + struct.pack("<Q", filetime)
        + struct.pack("<II", 0, 0)
        + struct.pack("<H", compression_type)
    )


def change_form_record(
    ref: bytes,
    flags: int,
    type_code: int,
    data: bytes,
    compress: bool = False,
    length2: int | None = None,
    width: int = 2,
) -> bytes:
    """Build one change form record.

    `compress` zlib-compresses the data; `length2` overrides the stored inflated length.
    `width` is the length-field width code in the type byte's top 2 bits (UESP: 0 = uint8,
    1 = uint16, 2 = uint32); the two lengths are packed at that width.
    """
    stored = zlib.compress(data) if compress else data
    l2 = (len(data) if compress else 0) if length2 is None else length2
    fmt = "<" + "BHI"[width] * 2
    return (
        ref
        + struct.pack("<IBB", flags, width << 6 | type_code, 74)
        + struct.pack(fmt, len(stored), l2)
        + stored
    )


def build(
    *,
    compression_type: int = 0,
    filetime: int = 133_000_000_000_000_000,
    change_forms: Sequence[bytes] = (),
    form_id_array: Sequence[int] = (),
    plugin_info_size_delta: int = 0,
    flt_delta: int = 0,
    table3_count: int = 6,
    body_transform: Callable[[bytes], bytes] | None = None,
    form_version: int = 78,
) -> bytes:
    """Build the whole file. `body_transform(body) -> bytes` compresses the body.

    The Light Plugin Info block (an empty one) is written only if `form_version` >= 78.
    """
    hdr = header(compression_type, filetime)
    prefix = MAGIC + struct.pack("<I", len(hdr)) + hdr  # 0x0 screenshot
    body_offset = len(prefix)  # where the FLT counts from

    plugins = bytes([1]) + wstring("Skyrim.esm")
    if form_version >= 78:
        plugins += struct.pack("<H", 0)
    head = (
        bytes([form_version]) + struct.pack("<I", len(plugins) + plugin_info_size_delta) + plugins
    )
    flt_size = 4 * 10 + 4 * 15

    def gd(t: int, data: bytes = b"") -> bytes:
        return struct.pack("<II", t, len(data)) + data

    table1 = gd(0, struct.pack("<I", 0)) + gd(
        1,
        struct.pack("<I", 1)
        + refid(1, 0x3C)
        + struct.pack("<ii", 2, 3)
        + refid(1, 0x3C)
        + struct.pack("<fff", 1, 2, 3),
    )
    table2 = gd(109, vsval(0) + vsval(0))
    forms = b"".join(change_forms)
    table3 = b"".join(gd(t) for t in range(1000, 1000 + table3_count))
    tail = (
        struct.pack("<I", len(form_id_array))
        + b"".join(struct.pack("<I", f) for f in form_id_array)
        + struct.pack("<I", 0)
    )
    u3 = struct.pack("<I", 1) + wstring("x")
    tail2 = struct.pack("<I", len(u3)) + u3

    o_t1 = body_offset + len(head) + flt_size
    o_t2 = o_t1 + len(table1)
    o_cf = o_t2 + len(table2)
    o_t3 = o_cf + len(forms)
    o_fa = o_t3 + len(table3)
    o_u3 = o_fa + len(tail)
    flt = struct.pack(
        "<10I",
        o_fa,
        o_u3,
        o_t1 + flt_delta,
        o_t2,
        o_cf,
        o_t3,
        2,
        1,
        table3_count - 1,
        len(change_forms),
    ) + bytes(4 * 15)
    body = head + flt + table1 + table2 + forms + table3 + tail + tail2
    if compression_type == 0:
        return prefix + body
    if body_transform is None:
        msg = "a compressed file needs body_transform"
        raise ValueError(msg)
    packed = body_transform(body)
    return prefix + struct.pack("<II", len(body), len(packed)) + packed


def lz4_literals(data: bytes) -> bytes:
    """Build an LZ4 block holding `data` as one literal-only sequence."""
    n = len(data)
    if n < 15:
        return bytes([n << 4]) + data
    out = bytearray([0xF0])
    n -= 15
    while n >= 255:
        out.append(255)
        n -= 255
    out.append(n)
    return bytes(out) + data


def actor_value_list_9(entries: Sequence[tuple[int, float]]) -> bytes:
    """Build an actor value list with 9-byte entries (actor.read_actor_value_list_9)."""
    return struct.pack("<I", len(entries)) + b"".join(
        struct.pack("<IfB", av, value, 0) for av, value in entries
    )


def player_tail(
    *,
    base: Sequence[tuple[int, float]],
    modifiers: Sequence[tuple[int, tuple[float, float, float]]],
    spells: Sequence[int],
    perks: Sequence[tuple[int, int]],
    perk_list_2: Sequence[int],
    gap: bytes = b"\xee" * 5,
) -> bytes:
    """Build the player's undocumented ACHR tail in the INFERRED layout of actor.py.

    Process head, `gap`, base values + modifiers + spells, `gap`, perk lists, `gap`.
    Spells and perks are Skyrim.esm form IDs.
    """
    head = struct.pack("<fIB", 12.5, 0x0019300C, 1) + bytes(48)
    head += actor_value_list_9([(24, 100.0), (25, 150.0)])
    head += actor_value_list_9([(24, 110.0)])
    tables = vsval(len(base)) + b"".join(struct.pack("<If", av, v) for av, v in base)
    tables += vsval(len(modifiers)) + b"".join(
        struct.pack("<i3f", av if av < 128 else av - 256, *vals) for av, vals in modifiers
    )
    tables += struct.pack("<I", len(spells)) + b"".join(refid(1, s) for s in spells)
    perk_bytes = vsval(len(perks)) + b"".join(refid(1, p) + bytes([rank]) for p, rank in perks)
    perk_bytes += vsval(len(perk_list_2)) + b"".join(refid(1, p) for p in perk_list_2)
    return head + gap + tables + gap + perk_bytes + gap
