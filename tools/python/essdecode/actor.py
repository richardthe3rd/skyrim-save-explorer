"""ACHR (actor reference) change forms.

The documented part (UESP "ACHR change form", which ReSaver also follows) ends with the
optional animation block. Everything after it is undocumented in both references: it is
the actor's runtime state (actor values, AI process and packages, magic, perks).

What this module adds beyond the documented part is INFERRED from this playthrough's
saves, not taken from a published layout. Each inferred part says how it was found:

  sequential  read in order from the end of the documented part, with every count and
              boundary checked; layout worked out from the bytes.
  located     the start is found by searching the undocumented bytes for a position
              where the whole structure decodes and passes strict checks; exactly one
              such position must exist, otherwise LocateError is raised.

Nothing here maps IDs to names. Actor value indices are the engine's ActorValue enum
(0 Aggression ... 6-23 the skills, 24 Health, 25 Magicka, 26 Stamina, ...).
"""

from __future__ import annotations

import math
from collections.abc import Callable
from typing import TypeAlias

from .changeforms import decode_achr_documented
from .reader import DecodeError, Reader
from .refid import PLAYER_REF
from .spec import Context, FormId, Record, Value


class LocateError(DecodeError):
    """An inferred structure was not found exactly once."""


# Largest actor value index: the ActorValue enum has fewer than 256 entries, and the
# signed-byte encoding of modifier indices (below) agrees.
_MAX_ACTOR_VALUE = 0xFF
# Only process head kind 1 is understood (see read_process_head).
_PROCESS_HEAD_KIND = 1


def decode_achr(r: Reader, form_id: int, flags: int, ctx: Context, strict: bool = True) -> Record:
    """Decode an ACHR change form: the documented part, then the inferred actor runtime state.

    Only the player's tail is decoded for now: other actors' AI process data is kept as
    bytes. `strict` is accepted for a uniform decoder signature; the undocumented tail is
    always kept.
    """
    out = decode_achr_documented(r, form_id, flags, ctx)
    rest = r.sub(r.remaining, f"ACHR {FormId(form_id)!r} undocumented tail")
    if form_id == PLAYER_REF:
        out["inferred"] = decode_player_tail(rest, ctx)
    else:
        out["undocumented"] = rest.bytes(rest.remaining)
    return out


# -- sequential: process header and the two 9-byte actor value lists -------------------


def read_actor_value_list_9(r: Reader) -> list[Value]:
    """Read an actor value list with 9-byte entries. INFERRED.

    uint32 count; count x {uint32 actorValue; float32 value; uint8 unknown}.
    The trailing byte is 0 or 1 and varies between actors for the same index; meaning
    unknown. Both lists hold the same fixed set of indices for every actor checked
    (45 and 23 entries for the player; 45 for each of the 26 other actors with this block).
    """
    n = r.count(r.uint32(), 9, "actor value list")
    out: list[Value] = []
    for _ in range(n):
        av, value, unk = r.uint32(), r.float32(), r.uint8()
        if av > _MAX_ACTOR_VALUE:
            raise r.fail(f"actor value index {av} out of range")
        out.append({"actor_value": av, "value": value, "unknown": unk})
    return out


def read_process_head(r: Reader) -> Record:
    """Read the start of an actor's process data. INFERRED, sequential.

    Seen on the player and on 26 other actors in Save 7 (the others' tails start
    differently, with package names, and are not decoded):
        float32   unknown (close to GameDaysPassed)
        uint32    unknown (0x0019300C on every actor seen)
        uint8     1 on these actors
        uint8[48] unknown
        actor value list 1 (9-byte entries) - player: Health here is the current value
        actor value list 2 (9-byte entries) - player: Health here is base + permanent modifiers
    """
    unknown_float, unknown_uint32, kind = r.float32(), r.uint32(), r.uint8()
    if kind != _PROCESS_HEAD_KIND:
        raise r.fail(f"process head kind {kind} (only kind 1 is understood)")
    return {
        "unknown_float": unknown_float,
        "unknown_uint32": unknown_uint32,
        "kind": kind,
        "unknown_bytes": r.bytes(48),
        "actor_values_1": read_actor_value_list_9(r),
        "actor_values_2": read_actor_value_list_9(r),
    }


# -- located: base actor values, modifiers and spell list (contiguous) ---------------

# Plausibility bounds used to tell a real table from bytes that merely decode.
_BASE_VALUES_COUNT = range(20, 201)
_FIRST_BASE_VALUE_MAX = 5  # the base table starts at one of the first actor values
_MODIFIERS_MAX = 200
_SPELLS_COUNT = range(1, 2001)
_PERKS_COUNT = range(3, 301)  # short lists match by chance; a player with < 3 perks fails loudly
_PERK_RANK = range(1, 6)

TryAt: TypeAlias = Callable[[bytes, int, Context], "tuple[Record, int] | None"]


def _signed_byte(value: int) -> bool:
    return -128 <= value <= 127  # int8 range


def _try_actor_value_tables(d: bytes, p: int, ctx: Context) -> tuple[Record, int] | None:
    """Try to decode the base actor values, modifiers and spell list starting at `p`.

        base values  vsval n; n x {uint32 actorValue; float32 value}, indices strictly rising
        modifiers    vsval m; m x {int32 actorValue (sign-extended byte); float32[3] values}
                     (Survival's -75 Carry Weight sits in values[0]; the meaning of each
                     slot is not verified, and the player's Health damage is not here)
        spells       uint32 k; k x RefID (every RefID must resolve)

    Returns (decoded, end) or None. All layouts INFERRED.
    """
    r = Reader(d, p)
    try:
        n = r.vsval()
        if n not in _BASE_VALUES_COUNT:
            return None
        base: list[Value] = []
        last = -1
        for _ in range(n):
            av, value = r.uint32(), r.float32()
            if av <= last or av > _MAX_ACTOR_VALUE or math.isnan(value):
                return None
            if not base and av > _FIRST_BASE_VALUE_MAX:
                return None
            base.append({"actor_value": av, "value": value})
            last = av
        m = r.vsval()
        if m > _MODIFIERS_MAX:
            return None
        mods: list[Value] = []
        for _ in range(m):
            av = r.int32()
            if not _signed_byte(av):
                return None
            # index is a signed byte widened to int32: -124 means 132
            mods.append({"actor_value": av & 0xFF, "values": r.floats(3)})
        k = r.uint32()
        if k not in _SPELLS_COUNT or 3 * k > r.remaining:
            return None
        spells: list[Value] = [ctx.refid(r) for _ in range(k)]
    except DecodeError:
        return None
    return {"base_actor_values": base, "actor_value_modifiers": mods, "spells": spells}, r.pos


def _try_perks(d: bytes, p: int, ctx: Context) -> tuple[Record, int] | None:
    """Try to decode the perk lists starting at `p`.

        perks         vsval n; n x {RefID perk; uint8 rank}, rank 1-5
        perk_list_2   vsval m; m x RefID, every one also in `perks`

    (A third short list follows in both saves checked; its layout is unclear, so it is
    left in the undecoded span after this one.)
    Returns (decoded, end) or None. All layouts INFERRED.
    """
    r = Reader(d, p)
    try:
        n = r.vsval()
        if n not in _PERKS_COUNT:
            return None
        perks: list[Value] = []
        known: set[int] = set()
        for _ in range(n):
            perk, rank = ctx.refid(r), r.uint8()
            if not perk or rank not in _PERK_RANK:
                return None
            perks.append({"perk": perk, "rank": rank})
            known.add(perk)
        m = r.vsval()
        if not 1 <= m <= n:
            return None
        second = [ctx.refid(r) for _ in range(m)]
        if not set(second) <= known:
            return None
    except DecodeError:
        return None
    perk_list_2: list[Value] = list(second)
    return {"perks": perks, "perk_list_2": perk_list_2}, r.pos


def _locate(
    d: bytes, start: int, try_at: TryAt, ctx: Context, what: str
) -> tuple[int, Record, int]:
    """Find the one position in `d[start:]` where `try_at` succeeds.

    Returns (position, decoded, end). Raises LocateError if there is no such position or
    more than one (the scan stops at the second match).
    """
    hits: list[tuple[int, Record, int]] = []
    for p in range(start, len(d)):
        got = try_at(d, p, ctx)
        if got is not None:
            hits.append((p, *got))
            if len(hits) > 1:
                break
    if len(hits) != 1:
        found = "none" if not hits else "more than one"
        raise LocateError(
            f"{what}: expected exactly one match in the player's undocumented tail, found {found}"
        )
    return hits[0]


def decode_player_tail(r: Reader, ctx: Context) -> Record:
    """Decode the player's undocumented tail: the sequential head, then located structures.

    Byte ranges between them stay undecoded; their offsets are reported under "spans" as
    [start, end) pairs relative to the start of the tail.
    """
    t0 = r.pos
    out: Record = {"process_head": read_process_head(r)}
    d = r.data[: r.end]
    head_end = r.pos

    av_at, avs, av_end = _locate(d, head_end, _try_actor_value_tables, ctx, "actor value tables")
    perk_at, perks, perk_end = _locate(d, av_end, _try_perks, ctx, "perks")
    out.update(avs)
    out.update(perks)
    spans = {
        "process_head": (t0, head_end),
        "undecoded_1": (head_end, av_at),
        "actor_value_tables": (av_at, av_end),
        "undecoded_2": (av_end, perk_at),
        "perks": (perk_at, perk_end),
        "undecoded_3": (perk_end, len(d)),
    }
    out["spans"] = {k: [a - t0, b - t0] for k, (a, b) in spans.items()}
    return out
