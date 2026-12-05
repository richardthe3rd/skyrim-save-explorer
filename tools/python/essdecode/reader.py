"""Bounds-checked little-endian cursor over a bytes buffer.

Type names follow UESP "Skyrim Mod:File Format Conventions": uint8, uint16, uint32,
int32, float32, wstring, vsval, plus the save-specific 3-byte RefID.
Every read checks bounds; running off the end raises DecodeError with the offset,
so a wrong layout fails loudly instead of yielding garbage.
"""

from __future__ import annotations

import struct

_U8 = struct.Struct("<B")
_I8 = struct.Struct("<b")
_U16 = struct.Struct("<H")
_I16 = struct.Struct("<h")
_U32 = struct.Struct("<I")
_I32 = struct.Struct("<i")
_U64 = struct.Struct("<Q")
_F32 = struct.Struct("<f")

# vsval width codes (low 2 bits of the first byte): 0 = 1 byte, 1 = 2 bytes, 2 = 3 bytes.
_VSVAL_WIDTH_MASK = 0b11
_VSVAL_1_BYTE, _VSVAL_2_BYTES, _VSVAL_3_BYTES = 0, 1, 2


class DecodeError(ValueError):
    """The data does not match the expected layout."""


class Reader:
    """Sequential reader over `data[pos:end]`.

    `pos` and `end` are indices into `data`. `base` is added to offsets in error messages
    so that they can be matched to the enclosing buffer (e.g. the file offset of a
    decompressed body); `context` names what is being read.
    """

    __slots__ = ("base", "context", "data", "end", "pos")

    def __init__(
        self,
        data: bytes,
        pos: int = 0,
        end: int | None = None,
        base: int = 0,
        context: str = "",
    ) -> None:
        self.data = data
        self.pos = pos
        self.end = len(data) if end is None else end
        self.base = base
        self.context = context

    # -- bookkeeping -------------------------------------------------------
    @property
    def remaining(self) -> int:
        """Bytes left before `end`."""
        return self.end - self.pos

    def at_end(self) -> bool:
        """Return True once every byte up to `end` has been read."""
        return self.pos >= self.end

    def fail(self, message: str) -> DecodeError:
        """Build (not raise) a DecodeError that names the context and current offset."""
        where = f" in {self.context}" if self.context else ""
        return DecodeError(f"{message}{where} at offset 0x{self.base + self.pos:X}")

    def _need(self, n: int) -> None:
        if n < 0 or self.pos + n > self.end:
            raise self.fail(f"need {n} bytes, {self.remaining} left")

    def expect_end(self) -> None:
        """Raise if any bytes are left unread (layout incomplete or wrong)."""
        if self.pos != self.end:
            raise self.fail(f"{self.remaining} unread bytes")

    def sub(self, length: int, context: str) -> Reader:
        """Return a reader over the next `length` bytes and advance this one past them."""
        self._need(length)
        r = Reader(self.data, self.pos, self.pos + length, self.base, context)
        self.pos += length
        return r

    def fork(self) -> Reader:
        """Return an independent reader at the same position (for trial decoding)."""
        return Reader(self.data, self.pos, self.end, self.base, self.context)

    # -- primitives --------------------------------------------------------
    def _int(self, s: struct.Struct) -> int:
        self._need(s.size)
        value: int = s.unpack_from(self.data, self.pos)[0]
        self.pos += s.size
        return value

    def uint8(self) -> int:
        """Read an unsigned 8-bit integer."""
        return self._int(_U8)

    def int8(self) -> int:
        """Read a signed 8-bit integer."""
        return self._int(_I8)

    def uint16(self) -> int:
        """Read an unsigned 16-bit integer."""
        return self._int(_U16)

    def int16(self) -> int:
        """Read a signed 16-bit integer."""
        return self._int(_I16)

    def uint32(self) -> int:
        """Read an unsigned 32-bit integer."""
        return self._int(_U32)

    def int32(self) -> int:
        """Read a signed 32-bit integer."""
        return self._int(_I32)

    def uint64(self) -> int:
        """Read an unsigned 64-bit integer."""
        return self._int(_U64)

    def float32(self) -> float:
        """Read an IEEE 754 single-precision float."""
        self._need(_F32.size)
        value: float = _F32.unpack_from(self.data, self.pos)[0]
        self.pos += _F32.size
        return value

    def floats(self, n: int) -> list[float]:
        """Read `n` consecutive float32 values (UESP `float[n]`)."""
        self._need(4 * n)
        values = list(struct.unpack_from(f"<{n}f", self.data, self.pos))
        self.pos += 4 * n
        return values

    def bytes(self, n: int) -> bytes:
        """Read `n` raw bytes."""
        self._need(n)
        value = bytes(self.data[self.pos : self.pos + n])
        self.pos += n
        return value

    def wstring(self) -> str:
        """Read a uint16 length, then that many Windows-1252 bytes (not zero-terminated)."""
        n = self.uint16()
        return self.bytes(n).decode("cp1252", "replace")

    def vsval(self) -> int:
        """Read a variable-sized value.

        The low 2 bits of the first byte give the width (0 = 1 byte, 1 = 2 bytes,
        2 = 3 bytes); the value is the whole little-endian number shifted right by 2.
        UESP calls width code 2 "uint32", but the stored value is 3 bytes.
        """
        b0 = self.uint8()
        width = b0 & _VSVAL_WIDTH_MASK
        if width == _VSVAL_1_BYTE:
            return b0 >> 2
        if width == _VSVAL_2_BYTES:
            return (b0 | self.uint8() << 8) >> 2
        if width == _VSVAL_3_BYTES:
            b1 = self.uint8()
            return (b0 | b1 << 8 | self.uint8() << 16) >> 2
        raise self.fail("vsval with width code 3")

    def refid_raw(self) -> int:
        """Read a RefID as its raw 24-bit big-endian value (byte0 holds the type bits)."""
        self._need(3)
        d, p = self.data, self.pos
        self.pos += 3
        return d[p] << 16 | d[p + 1] << 8 | d[p + 2]

    def count(self, value: int, item_size: int, what: str) -> int:
        """Check that `value` items of at least `item_size` bytes fit in what is left.

        Returns `value`, so a count can be read and checked in one expression. This
        catches misaligned reads early, and stops a corrupt count from driving a long
        loop of reads that are bound to fail.
        """
        if value * item_size > self.remaining:
            raise self.fail(f"{what} count {value} cannot fit in {self.remaining} bytes")
        return value
