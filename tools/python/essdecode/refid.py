"""refID: the save file's 3-byte form reference (UESP Save_File_Format#RefID).

byte0's top 2 bits are the type, the low 22 bits the value:
  0 = index into File.formIDArray (value 0 = null form, otherwise formIDArray[value - 1])
  1 = Default: a form from Skyrim.esm; the value is the form ID itself
  2 = Created: a form created in this game; form ID = 0xFF000000 | value
  3 = unknown (UESP "???")

Resolving to a full 32-bit form ID is structural (it needs only this save's own
formIDArray) so it belongs in decoding. Turning form IDs into names does not.
"""

from __future__ import annotations

from .reader import DecodeError

REFID_TYPE_FORM_ID_ARRAY = 0
REFID_TYPE_DEFAULT = 1
REFID_TYPE_CREATED = 2
REFID_TYPE_UNKNOWN = 3

_REFID_VALUE_BITS = 22
_REFID_VALUE_MASK = (1 << _REFID_VALUE_BITS) - 1
CREATED_FORM_ID_BASE = 0xFF000000  # load order index FF: forms created during play

# Fixed form IDs of the player (Skyrim.esm).
PLAYER_REF = 0x00000014  # the player's ACHR (reference)
PLAYER_BASE = 0x00000007  # the player's NPC_ (actor base)


class RefIdResolver:
    """Maps raw 24-bit RefIDs to 32-bit form IDs using File.formIDArray."""

    __slots__ = ("form_id_array",)

    def __init__(self, form_id_array: list[int]) -> None:
        self.form_id_array = form_id_array

    def resolve(self, raw: int) -> int:
        """Return the 32-bit form ID for a raw RefID.

        Raises DecodeError for an out-of-range formIDArray index or the undocumented type 3.
        """
        kind = raw >> _REFID_VALUE_BITS
        value = raw & _REFID_VALUE_MASK
        if kind == REFID_TYPE_FORM_ID_ARRAY:
            if value == 0:
                return 0
            if value > len(self.form_id_array):
                raise DecodeError(
                    f"RefID {raw:06X}: formIDArray index {value} out of range "
                    f"({len(self.form_id_array)} entries)"
                )
            return self.form_id_array[value - 1]
        if kind == REFID_TYPE_DEFAULT:
            return value
        if kind == REFID_TYPE_CREATED:
            return CREATED_FORM_ID_BASE | value
        raise DecodeError(f"RefID {raw:06X}: type 3 is undocumented")


def format_form_id(form_id: int) -> str:
    """Format a form ID as 8 upper-case hex digits, as the game console shows them."""
    return f"{form_id:08X}"
