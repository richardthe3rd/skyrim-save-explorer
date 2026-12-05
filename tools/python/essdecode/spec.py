"""A small declarative layer, so that layouts read like the UESP tables they come from.

A layout is a list of (name, type) pairs. A type is one of:

    "uint8" "int8" "uint16" "int16" "uint32" "int32" "float32" "vsval" "wstring" "refid"
    Float32s(n)             fixed array of n floats (UESP `float[n]`)
    Bytes(n)                n raw bytes (decoded as bytes; jsonout writes them as hex)
    Array(count, item)      count is "vsval", "uint32" or a fixed int; item is any type
    [(name, type), ...]     a nested struct (decoded to a dict)
    callable(r, ctx)        anything that is not a straight sequence of fields

`refid` fields are resolved to FormId (an int whose repr and JSON form is 8 hex digits).

Decoded data is `Value`: dicts with str keys, lists, ints (FormId included), floats,
strings, bytes and None. That is all `jsonout` needs to know about.
"""

from __future__ import annotations

from collections.abc import Callable, Mapping, Sequence
from typing import Literal, NamedTuple, TypeAlias, Union

from .reader import DecodeError, Reader
from .refid import RefIdResolver, format_form_id

# -- decoded values ----------------------------------------------------------------------

# Union[...] rather than `|`: the alias is evaluated at runtime and refers to itself.
# Sequence and Mapping (not list and dict) so that e.g. a list[float] is a Value.
Value: TypeAlias = Union[int, float, str, bytes, "Sequence[Value]", "Mapping[str, Value]", None]
Record: TypeAlias = dict[str, Value]
"""One decoded structure: UESP field names (snake_case) to values."""


class FormId(int):
    """A resolved 32-bit form ID. Behaves as an int; shows as 8 hex digits."""

    __slots__ = ()

    def __repr__(self) -> str:
        return format_form_id(self)

    __str__ = __repr__


class Context:
    """What a decoder needs besides the bytes: the RefID resolver."""

    __slots__ = ("resolver",)

    def __init__(self, resolver: RefIdResolver) -> None:
        self.resolver = resolver

    def refid(self, r: Reader) -> FormId:
        """Read a 3-byte RefID and resolve it to a form ID."""
        raw = r.refid_raw()
        try:
            return FormId(self.resolver.resolve(raw))
        except DecodeError as e:  # re-raise with the reader's offset and context
            raise r.fail(str(e)) from None


# -- layout types ------------------------------------------------------------------------

Primitive: TypeAlias = Literal[
    "uint8", "int8", "uint16", "int16", "uint32", "int32", "float32", "vsval", "wstring", "refid"
]
CountType: TypeAlias = Literal["vsval", "uint32"]
FieldReader: TypeAlias = Callable[[Reader, Context], Value]


class Float32s(NamedTuple):
    """UESP `float[n]`: n consecutive float32 values."""

    n: int


class Bytes(NamedTuple):
    """UESP `uint8[n]` kept opaque: n raw bytes."""

    n: int


class Array(NamedTuple):
    """`n` items of `item`; n is read first ("vsval", "uint32") or fixed (an int)."""

    n: CountType | int
    item: Layout


Layout: TypeAlias = Union[
    Primitive, Float32s, Bytes, Array, "list[tuple[str, Layout]]", FieldReader
]
Struct: TypeAlias = list[tuple[str, Layout]]


_PRIMITIVES: dict[str, Callable[[Reader], Value]] = {
    "uint8": Reader.uint8,
    "int8": Reader.int8,
    "uint16": Reader.uint16,
    "int16": Reader.int16,
    "uint32": Reader.uint32,
    "int32": Reader.int32,
    "float32": Reader.float32,
    "vsval": Reader.vsval,
    "wstring": Reader.wstring,
}

# Smallest encoded size per primitive, for array-count sanity checks.
_MIN_SIZE = {
    "uint8": 1,
    "int8": 1,
    "uint16": 2,
    "int16": 2,
    "uint32": 4,
    "int32": 4,
    "float32": 4,
    "vsval": 1,
    "wstring": 2,
    "refid": 3,
}


def min_size(t: Layout) -> int:
    """Smallest number of bytes one value of layout `t` can occupy (1 for callables)."""
    if isinstance(t, str):
        return _MIN_SIZE[t]
    if isinstance(t, list):
        return sum(min_size(ft) for _, ft in t)
    if isinstance(t, Float32s):
        return 4 * t.n
    if isinstance(t, Bytes):
        return t.n
    return 1  # Array, callable: at least one byte (a count, a flag)


def read(r: Reader, t: Layout, ctx: Context) -> Value:
    """Decode one value of layout type `t`."""
    if isinstance(t, str):
        if t == "refid":
            return ctx.refid(r)
        return _PRIMITIVES[t](r)
    if isinstance(t, list):
        return read_struct(r, t, ctx)
    if isinstance(t, Float32s):
        return r.floats(t.n)
    if isinstance(t, Bytes):
        return r.bytes(t.n)
    if isinstance(t, Array):
        n = t.n if isinstance(t.n, int) else _read_count(r, t.n)
        r.count(n, min_size(t.item), "array")
        return [read(r, t.item, ctx) for _ in range(n)]
    return t(r, ctx)


def _read_count(r: Reader, count_type: CountType) -> int:
    return r.vsval() if count_type == "vsval" else r.uint32()


def read_struct(r: Reader, fields: Struct, ctx: Context) -> Record:
    """Decode the fields of `fields` in order into a dict keyed by field name."""
    return {name: read(r, t, ctx) for name, t in fields}


FlaggedParts: TypeAlias = list[tuple[int, Struct]]
"""A change form body: (change flag, fields) rows in stored order. A row's fields are
present only when its flag is set (UESP's ChangeFlags tables have this shape)."""


def read_flagged_parts(r: Reader, flags: int, parts: FlaggedParts, ctx: Context) -> Record:
    """Read, in order, the fields of every row of `parts` whose flag is set in `flags`."""
    out: Record = {}
    for flag, fields in parts:
        if flags & flag:
            out.update(read_struct(r, fields, ctx))
    return out
