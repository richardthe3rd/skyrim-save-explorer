"""Whole-save decoding into plain data (dicts, lists, numbers, strings).

Form IDs are FormId ints (8 hex digits in JSON). No IDs are turned into names here.
"""

from __future__ import annotations

import dataclasses
from collections import Counter
from collections.abc import Callable
from typing import TypeAlias

from .actor import decode_achr
from .changeforms import decode_flst, decode_npc, decode_qust, decode_refr
from .flags import CHANGE_FORM_TYPES, TYPE_CODE
from .globaldata import GLOBAL_DATA_TYPES, decode_global_data
from .reader import DecodeError, Reader
from .refid import PLAYER_BASE, PLAYER_REF
from .savefile import ChangeForm, SaveFile, read_save
from .spec import Context, FormId, Record, Value

# decoder(reader over the body, form ID, change flags, context, strict) -> decoded body
ChangeFormDecoder: TypeAlias = Callable[[Reader, int, int, Context, bool], Record]

# Change form types with a body decoder. Every other type is returned as raw bytes.
CHANGE_FORM_DECODERS: dict[str, ChangeFormDecoder] = {
    "REFR": decode_refr,
    "ACHR": decode_achr,
    "NPC_": decode_npc,
    "QUST": decode_qust,
    "FLST": decode_flst,
}


def decode_change_form(cf: ChangeForm, ctx: Context, strict: bool = True) -> Record:
    """Decode a ChangeForm's body by its type; types without a decoder give {"raw": bytes}.

    With `strict`, bytes left after a documented layout raise DecodeError; otherwise they
    are kept as "unparsed". (ACHR keeps its undocumented tail as bytes itself, so `strict`
    does not apply to it.)
    """
    sig = CHANGE_FORM_TYPES[cf.type_code]
    decoder = CHANGE_FORM_DECODERS.get(sig)
    if decoder is None:
        return {"raw": cf.data}
    r = Reader(cf.data, context=f"{sig} change form {FormId(cf.form_id)!r}")
    return decoder(r, cf.form_id, cf.change_flags, ctx, strict)


def header_dict(save: SaveFile) -> Record:
    """Return the file header as a dict, with the save time also as ISO 8601 UTC."""
    h = save.header
    return {
        "version": h.version,
        "save_number": h.save_number,
        "player_name": h.player_name,
        "player_level": h.player_level,
        "player_location": h.player_location,
        "game_date": h.game_date,
        "player_race_editor_id": h.player_race_editor_id,
        "player_sex": h.player_sex,
        "player_cur_exp": h.player_cur_exp,
        "player_lvl_up_exp": h.player_lvl_up_exp,
        "filetime": h.filetime,
        "saved_at_utc": h.saved_at.isoformat(),
        "shot_width": h.shot_width,
        "shot_height": h.shot_height,
        "compression_type": h.compression_type,
    }


def change_form_dict(cf: ChangeForm, ctx: Context, strict: bool = True) -> Record:
    """Return a change form's header fields and its decoded body (under "data")."""
    return {
        "form_id": FormId(cf.form_id),
        "type": CHANGE_FORM_TYPES[cf.type_code],
        "change_flags": cf.change_flags,
        "version": cf.version,
        "length": len(cf.data),
        "data": decode_change_form(cf, ctx, strict),
    }


def _global_data_dict(save: SaveFile, ctx: Context, *, include_raw: bool) -> Record:
    """Return every global data entry by type (as a string key), decoded where documented."""
    out: Record = {}
    for gtype, g in sorted(save.global_data.items()):
        entry: Record = {"name": GLOBAL_DATA_TYPES.get(gtype, "?"), "length": len(g.data)}
        decoded = decode_global_data(gtype, g.data, ctx)
        if decoded is not None:
            entry["decoded"] = decoded
        elif include_raw:
            entry["raw"] = g.data
        out[str(gtype)] = entry
    return out


def decode(
    save: SaveFile,
    *,
    types: set[str] | None = None,
    form_ids: set[int] | None = None,
    include_raw_global_data: bool = False,
) -> Record:
    """Decode a SaveFile.

    Change forms: the player (ACHR 00000014 and NPC_ 00000007) always; others only if
    their type is in `types` or their form ID in `form_ids`. A failure in the player's
    forms raises; a failure in any other form is recorded on that form as "error" and
    counted in "decode_errors", so a bulk dump still completes but nothing is hidden.
    """
    ctx = Context(save.resolver)
    out: Record = {
        "header": header_dict(save),
        "form_version": save.form_version,
        "plugins": save.plugins,
        "light_plugins": save.light_plugins,
        "file_location_table": dataclasses.asdict(save.file_location_table),
        "form_id_array_count": len(save.form_id_array),
        "visited_worldspace_array": [FormId(x) for x in save.visited_worldspace_array],
        "unknown3_table": save.unknown3_table,
        "global_data": _global_data_dict(save, ctx, include_raw=include_raw_global_data),
        "change_form_counts": dict(
            Counter(CHANGE_FORM_TYPES[cf.type_code] for cf in save.change_forms)
        ),
    }

    player = save.change_form(PLAYER_REF, TYPE_CODE["ACHR"])
    player_base = save.change_form(PLAYER_BASE, TYPE_CODE["NPC_"])
    if player is None:
        raise DecodeError("no player ACHR (00000014) change form")
    out["player"] = change_form_dict(player, ctx)
    out["player_base"] = change_form_dict(player_base, ctx) if player_base else None

    selected: list[Value] = []
    errors: Counter[str] = Counter()
    types = types or set()
    form_ids = form_ids or set()
    for cf in save.change_forms:
        if cf is player or cf is player_base:
            continue
        sig = CHANGE_FORM_TYPES[cf.type_code]
        if sig not in types and cf.form_id not in form_ids:
            continue
        try:
            selected.append(change_form_dict(cf, ctx))
        except DecodeError as e:
            errors[sig] += 1
            selected.append(
                {
                    "form_id": FormId(cf.form_id),
                    "type": sig,
                    "change_flags": cf.change_flags,
                    "error": str(e),
                    "raw": cf.data,
                }
            )
    out["change_forms"] = selected
    out["decode_errors"] = dict(errors)
    return out


def decode_path(
    path: str,
    *,
    types: set[str] | None = None,
    form_ids: set[int] | None = None,
    include_raw_global_data: bool = False,
) -> Record:
    """Read and decode the save at `path` (see `decode` for the options)."""
    return decode(
        read_save(path),
        types=types,
        form_ids=form_ids,
        include_raw_global_data=include_raw_global_data,
    )
