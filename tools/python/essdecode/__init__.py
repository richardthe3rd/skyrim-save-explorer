"""essdecode: a reference decoder for Skyrim Special/Anniversary Edition saves (.ess).

Decodes structure only. Form IDs come out as numbers (8 hex digits in JSON); turning
them into names needs the game's plugin files, which only the C# app reads.

Layout sources, in order of preference:
  1. UESP "Skyrim Mod:Save File Format" and its subpages (field names follow UESP,
     converted to snake_case: formIDArray -> form_id_array).
  2. FallrimTools/ReSaver (mdfairch/FallrimTools, resaver/ess/*.java) where UESP is silent
     or wrong; each such place says so.
  3. Inferred from this playthrough's saves: only in actor.py, and labelled there.

Treat save files as untrusted input: keep them in their own directory and run Python
with -I. Decoding never executes anything from the file; malformed data raises
DecodeError with the offset.

    from essdecode import read_save, decode
    save = read_save("SAVE.ess")
    data = decode(save)
"""

from .decode import decode, decode_change_form, decode_path
from .reader import DecodeError
from .savefile import SaveFile, decode_file, read_save
from .spec import FormId

__all__ = [
    "DecodeError",
    "FormId",
    "SaveFile",
    "decode",
    "decode_change_form",
    "decode_file",
    "decode_path",
    "read_save",
]
