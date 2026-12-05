"""JSON output: FormId -> "XXXXXXXX", bytes -> hex, NaN/inf -> strings."""

from __future__ import annotations

import json
import math
from collections.abc import Mapping, Sequence
from typing import TypeAlias, Union

from .refid import format_form_id
from .spec import FormId, Value

# Union[...]: a recursive alias, evaluated at runtime.
JsonValue: TypeAlias = Union[bool, int, float, str, "list[JsonValue]", "dict[str, JsonValue]", None]


def to_jsonable(value: Value) -> JsonValue:
    """Convert decoded data to values `json` can write, without loss.

    Form IDs become 8-digit hex strings, bytes become hex, and non-finite floats become
    "nan", "inf" or "-inf" (JSON has no literal for them). Mapping keys become strings.
    """
    if isinstance(value, FormId):
        return format_form_id(value)
    if isinstance(value, Mapping):
        return {str(k): to_jsonable(v) for k, v in value.items()}
    if isinstance(value, (bytes, bytearray)):
        return value.hex()
    if isinstance(value, str):
        return value
    if isinstance(value, Sequence):
        return [to_jsonable(v) for v in value]
    if isinstance(value, float) and not math.isfinite(value):
        return str(value)
    return value


def dumps(value: Value, indent: int | None = 1) -> str:
    """Serialise decoded data as JSON text (UTF-8 characters kept, not escaped)."""
    return json.dumps(to_jsonable(value), indent=indent, ensure_ascii=False)
