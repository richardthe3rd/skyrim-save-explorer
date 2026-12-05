"""Top-level structure of a Skyrim SE/AE .ess file.

UESP "Skyrim Mod:Save File Format", section File:

    magic                       char[13]  "TESV_SAVEGAME"
    headerSize                  uint32
    header                      Header
    screenshotData              uint8[4 * shotWidth * shotHeight]   (SE: RGBA)
    uncompressedLen             uint32    (SE, only if compressionType != 0)
    compressedLen               uint32    (SE, only if compressionType != 0)
    -- everything below is compressed when compressionType != 0 --
    formVersion                 uint8
    pluginInfoSize              uint32    (covers pluginInfo + lightPluginInfo)
    pluginInfo                  Plugin Info
    lightPluginInfo             Light Plugin Info   (SE, formVersion >= 78)
    fileLocationTable           File Location Table
    globalDataTable1            Global Data[globalDataTable1Count]   types 0-8
    globalDataTable2            Global Data[globalDataTable2Count]   types 100-114
    changeForms                 Change Form[changeFormCount]
    globalDataTable3            Global Data[globalDataTable3Count + 1]  types 1000-1005
                                          (the stored count is one short)
    formIDArrayCount            uint32
    formIDArray                 formID[formIDArrayCount]
    visitedWorldspaceArrayCount uint32
    visitedWorldspaceArray      formID[visitedWorldspaceArrayCount]
    unknown3TableSize           uint32
    unknown3Table               Unknown 3 Table

Python names are UESP's names converted to snake_case (formIDArray -> form_id_array).
The File Location Table's offsets count from the start of the file as if it were
uncompressed, i.e. the uncompressed body starts at the offset where the two
compression length fields sit. Each offset is checked against the position reached by
reading sequentially, so any misread section is detected.
"""

from __future__ import annotations

import datetime as dt
import zlib
from dataclasses import dataclass, field
from pathlib import Path
from typing import TYPE_CHECKING, NamedTuple

from . import lz4block
from .flags import CHANGE_FORM_TYPES
from .reader import DecodeError, Reader
from .refid import RefIdResolver

if TYPE_CHECKING:
    import os

MAGIC = b"TESV_SAVEGAME"
HEADER_VERSION_SE = 12  # LE uses 7-9; SE and AE both write 12
COMPRESSION_NONE, COMPRESSION_ZLIB, COMPRESSION_LZ4 = 0, 1, 2
FORM_VERSION_LIGHT_PLUGINS = 78  # UESP: "formVersion >= 78?"; ReSaver uses the same threshold


@dataclass
class Header:
    """UESP Save_File_Format#Header (SE layout)."""

    version: int
    save_number: int
    player_name: str
    player_level: int
    player_location: str
    game_date: str  # in-game play time as shown in the load menu, e.g. "018.14.42"
    player_race_editor_id: str
    player_sex: int  # 0 = male, 1 = female
    player_cur_exp: float
    player_lvl_up_exp: float
    filetime: int  # Windows FILETIME: 100 ns ticks since 1601-01-01 UTC
    shot_width: int
    shot_height: int
    compression_type: int

    @property
    def saved_at(self) -> dt.datetime:
        """`filetime` as a UTC datetime. Raises DecodeError if it is past year 9999."""
        try:
            return dt.datetime(1601, 1, 1, tzinfo=dt.timezone.utc) + dt.timedelta(
                microseconds=self.filetime // 10
            )
        except OverflowError:
            raise DecodeError(f"header filetime {self.filetime} is out of range") from None


@dataclass
class FileLocationTable:
    """UESP Save_File_Format#File_Location_Table.

    Offsets are absolute file offsets, counted as if the file were uncompressed.
    """

    form_id_array_count_offset: int
    unknown_table3_offset: int
    global_data_table1_offset: int
    global_data_table2_offset: int
    change_forms_offset: int
    global_data_table3_offset: int
    global_data_table1_count: int
    global_data_table2_count: int
    global_data_table3_count: int  # as stored: one less than the real number of entries
    change_form_count: int


@dataclass
class GlobalData:
    """UESP Save_File_Format#Global_Data: type uint32, length uint32, data uint8[length]."""

    type: int
    data: bytes


@dataclass
class ChangeForm:
    """UESP Save_File_Format#Change_Form (header plus data, decompressed if length2 != 0)."""

    form_id: int  # resolved 32-bit form ID
    ref_id: int  # the raw 24-bit RefID as stored
    change_flags: int
    type_code: int  # lower 6 bits of the type byte (index into CHANGE_FORM_TYPES)
    version: int
    data: bytes
    compressed: bool


@dataclass
class SaveFile:
    """A decoded file structure. Change-form and global-data bodies are still bytes."""

    header: Header
    screenshot_rgba: bytes
    form_version: int
    plugins: list[str]
    light_plugins: list[str]
    file_location_table: FileLocationTable
    global_data: dict[int, GlobalData]  # tables 1-3 keyed by type
    change_forms: list[ChangeForm]
    form_id_array: list[int]
    visited_worldspace_array: list[int]
    unknown3_table: list[str]
    resolver: RefIdResolver = field(repr=False)
    # index for change_form(), built on first use; stale if change_forms is modified afterwards
    _by_form_id: dict[int, list[ChangeForm]] | None = field(
        default=None, init=False, repr=False, compare=False
    )

    def change_form(self, form_id: int, type_code: int | None = None) -> ChangeForm | None:
        """Return the change form for `form_id` (and `type_code`, if given), or None."""
        if self._by_form_id is None:
            self._by_form_id = {}
            for cf in self.change_forms:
                self._by_form_id.setdefault(cf.form_id, []).append(cf)
        for cf in self._by_form_id.get(form_id, ()):
            if type_code is None or cf.type_code == type_code:
                return cf
        return None


def _read_header(r: Reader) -> Header:
    """Read UESP Header (SE layout), field by field in stored order."""
    return Header(
        version=r.uint32(),
        save_number=r.uint32(),
        player_name=r.wstring(),
        player_level=r.uint32(),
        player_location=r.wstring(),
        game_date=r.wstring(),
        player_race_editor_id=r.wstring(),
        player_sex=r.uint16(),
        player_cur_exp=r.float32(),
        player_lvl_up_exp=r.float32(),
        filetime=r.uint64(),
        shot_width=r.uint32(),
        shot_height=r.uint32(),
        compression_type=r.uint16(),
    )


# Global data type ranges per table (UESP Save_File_Format#Global_Data).
_GLOBAL_DATA_TABLE1_TYPES = range(9)
_GLOBAL_DATA_TABLE2_TYPES = range(100, 115)
_GLOBAL_DATA_TABLE3_TYPES = range(1000, 1006)


def _read_global_data(r: Reader, count: int, valid: range, table: str) -> list[GlobalData]:
    """Read `count` Global Data entries, each of whose type must be in `valid`."""
    out = []
    for _ in range(count):
        gtype = r.uint32()
        if gtype not in valid:
            raise r.fail(
                f"{table}: global data type {gtype} outside {valid.start}-{valid.stop - 1}"
            )
        out.append(GlobalData(gtype, r.bytes(r.uint32())))
    return out


class _StoredChangeForm(NamedTuple):
    """A change form as stored, before its RefID is resolved and its data inflated."""

    ref_id: int
    change_flags: int
    type_code: int
    version: int
    data: bytes
    length2: int  # 0 = stored uncompressed; otherwise the zlib-inflated size


# Most bytes the change forms may inflate to, all together. Each compressed form is already held to
# zlib's 1032:1, but many forms of compressed zeros could still fill memory. No real save seen
# compresses any change form, so this is far above need.
MAX_INFLATED_CHANGE_FORMS = 256 << 20

_TYPE_CODE_MASK = 0x3F  # type byte: low 6 bits = type, high 2 bits = length width
_LENGTH_WIDTH_SHIFT = 6


def _read_change_form(r: Reader) -> _StoredChangeForm:
    """Read one UESP Change Form record.

    formID RefID; changeFlags uint32; type uint8; version uint8;
    length1, length2 (uint8, uint16 or uint32, by the type byte's top 2 bits); data[length1].
    """
    ref_id = r.refid_raw()
    change_flags = r.uint32()
    type_byte = r.uint8()
    type_code = type_byte & _TYPE_CODE_MASK
    if type_code >= len(CHANGE_FORM_TYPES):
        raise r.fail(f"change form type {type_code} outside 0-{len(CHANGE_FORM_TYPES) - 1}")
    version = r.uint8()
    length_width = type_byte >> _LENGTH_WIDTH_SHIFT  # 0 = uint8, 1 = uint16, 2 = uint32
    read_len = (r.uint8, r.uint16, r.uint32, None)[length_width]
    if read_len is None:
        raise r.fail("change form length width code 3")
    length1, length2 = read_len(), read_len()
    return _StoredChangeForm(ref_id, change_flags, type_code, version, r.bytes(length1), length2)


def _inflate(data: bytes, expected_size: int, what: str) -> bytes:
    """Inflate zlib `data`, which must produce exactly `expected_size` bytes.

    Output is capped at that size, so a crafted save cannot make the decoder allocate more.
    """
    if expected_size <= 0:  # zlib treats max_length 0 as "no limit", so refuse it here
        raise DecodeError(f"{what}: declared inflated size {expected_size}")
    d = zlib.decompressobj()
    try:
        out = d.decompress(data, expected_size)
        if d.unconsumed_tail or d.unused_data or not d.eof:
            raise DecodeError(
                f"{what}: zlib stream does not end at the declared {expected_size} bytes"
            )
    except zlib.error as e:
        raise DecodeError(f"{what}: zlib: {e}") from None
    if len(out) != expected_size:
        raise DecodeError(f"{what}: inflated to {len(out)} bytes, expected {expected_size}")
    return out


def _read_file_header(r: Reader) -> Header:
    """Read magic, headerSize and Header, checking the size and that the save is SE/AE."""
    if r.bytes(len(MAGIC)) != MAGIC:
        raise DecodeError("not a Skyrim save: magic is not TESV_SAVEGAME")
    header_size = r.uint32()
    header_start = r.pos
    # Check the version first: an LE header (7-9) has no compressionType, so reading it with the
    # SE layout would run past the header and report a misleading "need 2 bytes".
    if header_size >= 4:
        version = r.uint32()
        if version != HEADER_VERSION_SE:
            raise DecodeError(_unsupported_version(version))
        r.pos = header_start
    header = _read_header(r)
    if r.pos - header_start != header_size:
        raise r.fail(f"header is {r.pos - header_start} bytes, headerSize says {header_size}")
    if header.version != HEADER_VERSION_SE:
        raise DecodeError(_unsupported_version(header.version))
    return header


def _unsupported_version(version: int) -> str:
    """UESP: LE (2011) saves are header versions 7-9; SE and AE write 12."""
    era = " (a Skyrim Legendary Edition save)" if 7 <= version <= 9 else ""
    return f"header version {version}{era}: only SE/AE (12) is supported"


def _read_body(r: Reader, compression_type: int) -> bytes:
    """Read the rest of the file as the (decompressed) body.

    Compressed bodies are preceded by uncompressedLen and compressedLen (uint32 each) and
    must end the file.
    """
    if compression_type == COMPRESSION_NONE:
        return r.bytes(r.remaining)
    uncompressed_len, compressed_len = r.uint32(), r.uint32()
    packed = r.bytes(compressed_len)
    if compression_type == COMPRESSION_LZ4:
        body = lz4block.decompress(packed, uncompressed_len)
    elif compression_type == COMPRESSION_ZLIB:
        body = _inflate(packed, uncompressed_len, "body")
    else:
        raise DecodeError(f"unknown compressionType {compression_type}")
    r.expect_end()
    return body


def _read_plugin_info(b: Reader, form_version: int) -> tuple[list[str], list[str]]:
    """Read pluginInfoSize, Plugin Info and (formVersion >= 78) Light Plugin Info.

    pluginInfoSize spans pluginInfo and lightPluginInfo together (as ReSaver checks;
    UESP describes it as the size of pluginInfo only).
    """
    plugin_info_size = b.uint32()
    plugin_start = b.pos
    plugins = [b.wstring() for _ in range(b.uint8())]
    light_plugins = (
        [b.wstring() for _ in range(b.uint16())]
        if form_version >= FORM_VERSION_LIGHT_PLUGINS
        else []
    )
    if b.pos - plugin_start != plugin_info_size:
        raise b.fail(
            f"plugin info is {b.pos - plugin_start} bytes, pluginInfoSize says {plugin_info_size}"
        )
    return plugins, light_plugins


def _seek_check(b: Reader, offset: int, what: str) -> None:
    """Check that section `what` starts where sequential reading got to.

    Sections are contiguous, so the File Location Table's offset must equal the
    current file position.
    """
    if b.base + b.pos != offset:
        raise b.fail(f"{what} expected at 0x{offset:X} (File Location Table)")


def _resolve_change_forms(
    stored: list[_StoredChangeForm], resolver: RefIdResolver, max_inflated: int
) -> list[ChangeForm]:
    """Inflate compressed change form data and resolve each header's RefID."""
    change_forms = []
    left = max_inflated
    for cf in stored:
        data = cf.data
        if cf.length2:  # UESP: non-zero length2 = zlib-compressed, length2 = inflated size
            # Checked before inflating, so the limit also bounds what is allocated.
            left -= cf.length2
            if left < 0:
                raise DecodeError(
                    f"change form {cf.ref_id:06X}: compressed change forms inflate to "
                    f"more than {max_inflated} bytes in all"
                )
            data = _inflate(cf.data, cf.length2, f"change form {cf.ref_id:06X}")
        try:
            form_id = resolver.resolve(cf.ref_id)
        except DecodeError as e:
            raise DecodeError(f"change form header: {e}") from None
        change_forms.append(
            ChangeForm(
                form_id,
                cf.ref_id,
                cf.change_flags,
                cf.type_code,
                cf.version,
                data,
                compressed=bool(cf.length2),
            )
        )
    return change_forms


def _index_global_data(tables: list[GlobalData]) -> dict[int, GlobalData]:
    """Key global data by type; each type may appear only once across the three tables."""
    global_data: dict[int, GlobalData] = {}
    for g in tables:
        if g.type in global_data:
            raise DecodeError(f"global data type {g.type} appears twice")
        global_data[g.type] = g
    return global_data


def decode_file(
    blob: bytes, max_inflated_change_forms: int = MAX_INFLATED_CHANGE_FORMS
) -> SaveFile:
    """Decode the file structure (see the module docstring for the layout).

    Change-form and global-data contents stay as bytes; see globaldata.py and
    changeforms.py for their layouts.
    """
    r = Reader(blob, context="file")
    header = _read_file_header(r)
    screenshot = r.bytes(4 * header.shot_width * header.shot_height)
    body_file_offset = r.pos  # file offset the File Location Table counts the body from
    body = _read_body(r, header.compression_type)

    b = Reader(body, base=body_file_offset, context="body")
    form_version = b.uint8()
    plugins, light_plugins = _read_plugin_info(b, form_version)
    flt = FileLocationTable(*(b.uint32() for _ in range(10)))
    b.bytes(4 * 15)  # unused uint32[15]

    _seek_check(b, flt.global_data_table1_offset, "globalDataTable1")
    tables = _read_global_data(
        b, flt.global_data_table1_count, _GLOBAL_DATA_TABLE1_TYPES, "globalDataTable1"
    )
    _seek_check(b, flt.global_data_table2_offset, "globalDataTable2")
    tables += _read_global_data(
        b, flt.global_data_table2_count, _GLOBAL_DATA_TABLE2_TYPES, "globalDataTable2"
    )

    _seek_check(b, flt.change_forms_offset, "changeForms")
    stored_forms = [_read_change_form(b) for _ in range(flt.change_form_count)]

    _seek_check(b, flt.global_data_table3_offset, "globalDataTable3")
    # UESP: the stored count omits one entry (type 1001, Papyrus); the last entry
    # (1005) is then never read by the game. ReSaver also reads count + 1.
    tables += _read_global_data(
        b, flt.global_data_table3_count + 1, _GLOBAL_DATA_TABLE3_TYPES, "globalDataTable3"
    )

    _seek_check(b, flt.form_id_array_count_offset, "formIDArrayCount")
    form_id_array = [b.uint32() for _ in range(b.count(b.uint32(), 4, "formIDArray"))]
    visited = [b.uint32() for _ in range(b.count(b.uint32(), 4, "visitedWorldspaceArray"))]

    _seek_check(b, flt.unknown_table3_offset, "unknown3TableSize")
    u3 = b.sub(b.uint32(), "unknown3Table")
    unknown3 = [u3.wstring() for _ in range(u3.count(u3.uint32(), 2, "unknown3Table"))]
    u3.expect_end()
    b.expect_end()

    resolver = RefIdResolver(form_id_array)
    return SaveFile(
        header,
        screenshot,
        form_version,
        plugins,
        light_plugins,
        flt,
        _index_global_data(tables),
        _resolve_change_forms(stored_forms, resolver, max_inflated_change_forms),
        form_id_array,
        visited,
        unknown3,
        resolver,
    )


def read_save(path: str | os.PathLike[str]) -> SaveFile:
    """Read and decode the file structure of the save at `path`."""
    return decode_file(Path(path).read_bytes())
