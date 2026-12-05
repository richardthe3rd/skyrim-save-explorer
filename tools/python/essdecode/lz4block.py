"""LZ4 block-format decompressor (pure Python), used for SE compressionType 2.

Format (lz4 Block_format.md): a sequence of tokens. Each token byte holds the
literal length (high nibble) and match length - 4 (low nibble); a nibble of 15 is
extended by following bytes until one is < 255. Literals follow, then a uint16
little-endian match offset back into the output. The last sequence has literals only.

The output is never allowed to grow past `expected_size` (the header's uncompressedLen),
so a crafted save cannot make the decoder allocate more than the header declares.
"""

from __future__ import annotations

from .reader import DecodeError

_NIBBLE_EXTENDED = 15  # a length nibble of 15 continues in the following bytes
_BYTE_CONTINUES = 255  # an extension byte of 255 is followed by another
MIN_MATCH = 4  # the match length nibble stores length - 4


def decompress(src: bytes, expected_size: int) -> bytes:
    """Decompress an LZ4 block that must expand to exactly `expected_size` bytes.

    Raises DecodeError for truncated or malformed input, or a size mismatch.
    """
    try:
        return _decompress(src, expected_size)
    except IndexError:
        raise DecodeError("LZ4 input ends inside a sequence") from None


def _read_length(src: bytes, i: int, nibble: int) -> tuple[int, int]:
    """Return (length, next input index) for a token nibble and its extension bytes."""
    length = nibble
    if nibble == _NIBBLE_EXTENDED:
        while True:
            b = src[i]
            i += 1
            length += b
            if b != _BYTE_CONTINUES:
                break
    return length, i


def _check_room(out: bytearray, extra: int, expected_size: int) -> None:
    if len(out) + extra > expected_size:
        raise DecodeError(f"LZ4 output exceeds the declared {expected_size} bytes")


def _decompress(src: bytes, expected_size: int) -> bytes:
    out = bytearray()
    i, n = 0, len(src)
    while i < n:
        token = src[i]
        i += 1

        literal_len, i = _read_length(src, i, token >> 4)
        _check_room(out, literal_len, expected_size)
        if i + literal_len > n:
            raise DecodeError("LZ4 input ends inside a literal run")
        out += src[i : i + literal_len]
        i += literal_len
        if i >= n:  # final sequence: literals only
            break

        offset = src[i] | src[i + 1] << 8
        i += 2
        if offset == 0 or offset > len(out):
            raise DecodeError(f"LZ4 match offset {offset} invalid at input byte {i - 2}")
        match_len, i = _read_length(src, i, token & 0x0F)
        match_len += MIN_MATCH
        _check_room(out, match_len, expected_size)

        start = len(out) - offset
        if offset >= match_len:
            out += out[start : start + match_len]
        else:  # overlapping copy: the match repeats the last `offset` bytes
            pattern = bytes(out[start:])
            reps, rest = divmod(match_len, offset)
            out += pattern * reps + pattern[:rest]

    if len(out) != expected_size:
        raise DecodeError(f"LZ4 output {len(out)} bytes, header says {expected_size}")
    return bytes(out)
