"""Change form bodies.

Sources: UESP "Save File Format" Change Form, "ChangeFlags", and the REFR / ACHR / NPC_ /
QUST / FLST change form pages.

Each body is a sequence of optional parts, present when the matching change flag is
set, in a fixed order. Decoders return a dict of the parts they found. A body that has
bytes left after the documented parts either raises (`strict=True`) or keeps them as
`"unparsed"` bytes, so nothing is silently dropped.

Type and flag constants live in flags.py; the NPC_ body in npc.py. Dispatch by type,
including ACHR (actor.py), is in decode.decode_change_form.
"""

from __future__ import annotations

from .extradata import NON_ACTOR_MAGIC_CASTER, read_extra_data, read_vs_bytes
from .flags import (
    CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS,
    CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER,
    CHANGE_ACTOR_EXTRA_PACKAGE_DATA,
    CHANGE_ACTOR_LEVELED_ACTOR,
    CHANGE_DOOR_EXTRA_TELEPORT,
    CHANGE_FORM_FLAGS,
    CHANGE_FORM_LIST_ADDED_FORM,
    CHANGE_OBJECT_EXTRA_AMMO,
    CHANGE_OBJECT_EXTRA_ITEM_DATA,
    CHANGE_OBJECT_EXTRA_LOCK,
    CHANGE_QUEST_ALREADY_RUN,
    CHANGE_QUEST_FLAGS,
    CHANGE_QUEST_INSTANCES,
    CHANGE_QUEST_OBJECTIVES,
    CHANGE_QUEST_RUNDATA,
    CHANGE_QUEST_SCRIPT_DELAY,
    CHANGE_QUEST_STAGES,
    CHANGE_REFR_ANIMATION,
    CHANGE_REFR_BASEOBJECT,
    CHANGE_REFR_CELL_CHANGED,
    CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN,
    CHANGE_REFR_EXTRA_CREATED_ONLY,
    CHANGE_REFR_EXTRA_ENCOUNTER_ZONE,
    CHANGE_REFR_EXTRA_GAME_ONLY,
    CHANGE_REFR_EXTRA_OWNERSHIP,
    CHANGE_REFR_HAVOK_MOVE,
    CHANGE_REFR_INVENTORY,
    CHANGE_REFR_LEVELED_INVENTORY,
    CHANGE_REFR_MOVE,
    CHANGE_REFR_PROMOTED,
    CHANGE_REFR_SCALE,
)
from .npc import CHANGE_FORM_FLAGS_PART, decode_npc_body
from .reader import DecodeError, Reader
from .refid import CREATED_FORM_ID_BASE
from .spec import (
    Array,
    Context,
    FlaggedParts,
    Float32s,
    Record,
    Struct,
    Value,
    read_flagged_parts,
    read_struct,
)

# Extra data is present on a REFR if any of these is set: UESP "Save File Format/REFR
# Changeform", exactly. (CHANGE_REFR_EXTRA_CREATED_ONLY is not in that list; no REFR in
# the 27 Nov saves sets it.)
REFR_EXTRA_FLAGS = (
    CHANGE_REFR_EXTRA_OWNERSHIP
    | CHANGE_OBJECT_EXTRA_LOCK
    | CHANGE_REFR_EXTRA_ENCOUNTER_ZONE
    | CHANGE_REFR_EXTRA_GAME_ONLY
    | CHANGE_OBJECT_EXTRA_AMMO
    | CHANGE_DOOR_EXTRA_TELEPORT
    | CHANGE_REFR_PROMOTED
    | CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN
    | CHANGE_OBJECT_EXTRA_ITEM_DATA
)
# ... and on an ACHR.
#   UESP (ACHR change form):    EXTRA_OWNERSHIP, PROMOTED, EXTRA_PACKAGE_DATA,
#                               EXTRA_MERCHANT_CONTAINER, EXTRA_DISMEMBERED_LIMBS,
#                               EXTRA_ACTIVATING_CHILDREN, EXTRA_ENCOUNTER_ZONE,
#                               EXTRA_CREATED_ONLY, EXTRA_GAME_ONLY.
#   Not in UESP's list: LEVELED_ACTOR, which ReSaver (ChangeFormACHR.java) includes. In
#                               Save 7 (27 Nov), 2,265 actors have extra data only because
#                               of it, and their documented parts decode only with it.
ACHR_EXTRA_FLAGS = (
    CHANGE_REFR_EXTRA_OWNERSHIP
    | CHANGE_REFR_PROMOTED
    | CHANGE_ACTOR_EXTRA_PACKAGE_DATA
    | CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER
    | CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS
    | CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN
    | CHANGE_REFR_EXTRA_ENCOUNTER_ZONE
    | CHANGE_REFR_EXTRA_CREATED_ONLY
    | CHANGE_REFR_EXTRA_GAME_ONLY
    | CHANGE_ACTOR_LEVELED_ACTOR
)


# -- shared parts ------------------------------------------------------------------------

# UESP ChangeFlags "Initial type" codes. Types 1-3 belong to CELL change forms.
INITIAL_TYPE_NONE = 0
INITIAL_TYPE_MOVED = 4  # moved or Havok-moved reference
INITIAL_TYPE_CREATED = 5  # reference created during play (form ID FFxxxxxx)
INITIAL_TYPE_PROMOTED = 6  # promoted, or changed cell


def initial_type(form_id: int, change_flags: int) -> int:
    """Return the UESP ChangeFlags "Initial type" of a reference form (rules in UESP's order)."""
    if form_id >= CREATED_FORM_ID_BASE:
        return INITIAL_TYPE_CREATED
    if change_flags & (CHANGE_REFR_PROMOTED | CHANGE_REFR_CELL_CHANGED):
        return INITIAL_TYPE_PROMOTED
    if change_flags & (CHANGE_REFR_HAVOK_MOVE | CHANGE_REFR_MOVE):
        return INITIAL_TYPE_MOVED
    return INITIAL_TYPE_NONE


# UESP ChangeFlags "Initial type" layouts. Types 1-3 belong to CELL change forms, which
# are not decoded yet; they are listed for completeness.
INITIAL_LAYOUTS: dict[int, Struct] = {
    INITIAL_TYPE_NONE: [],
    1: [("unk", "uint16"), ("cell_x", "uint8"), ("cell_y", "uint8"), ("unk2", "uint32")],
    2: [("unk", "uint16"), ("unk1", "int16"), ("unk2", "int16"), ("unk3", "uint32")],
    3: [("unk", "uint32")],
    INITIAL_TYPE_MOVED: [("cell", "refid"), ("pos", Float32s(3)), ("rot", Float32s(3))],
    INITIAL_TYPE_CREATED: [
        ("cell", "refid"),
        ("pos", Float32s(3)),
        ("rot", Float32s(3)),
        ("unk", "uint8"),
        ("base_object", "refid"),
    ],
    INITIAL_TYPE_PROMOTED: [
        ("cell", "refid"),
        ("pos", Float32s(3)),
        ("rot", Float32s(3)),
        ("starting_cell", "refid"),
        ("unk1", "int16"),
        ("unk2", "int16"),
    ],
}


def read_initial_data(r: Reader, itype: int, ctx: Context) -> Record:
    """Read the "Initial data" part for initial type `itype` (see INITIAL_LAYOUTS)."""
    return {"initial_type": itype, **read_struct(r, INITIAL_LAYOUTS[itype], ctx)}


def read_inventory(r: Reader, ctx: Context) -> list[Value]:
    """Read UESP "Inventory": vsval count; Inventory item[count].

    An inventory item is
        item         refId
        item count   sint32   (signed: <= 0 can be a change against the base container)
        extra count  vsval
        extra datas  Extra data[extra count]   (each an Extra data list: one per stack)
    Keys are UESP's names in snake_case: item, item_count, extra_datas (extra count is
    the list's length).
    """
    n = r.count(r.vsval(), 8, "inventory")
    items: list[Value] = []
    for _ in range(n):
        item = ctx.refid(r)
        count = r.int32()
        stacks: list[Value] = [
            read_extra_data(r, ctx) for _ in range(r.count(r.vsval(), 1, "extra datas"))
        ]
        items.append({"item": item, "item_count": count, "extra_datas": stacks})
    return items


def _finish(r: Reader, out: Record, *, strict: bool) -> Record:
    """End a body: raise on leftover bytes if `strict`, else keep them as "unparsed"."""
    if not r.at_end():
        if strict:
            r.expect_end()
        out["unparsed"] = r.bytes(r.remaining)
    return out


# Parts after the initial data that REFR and ACHR share, in stored order. Where they
# differ (ACHR's two unknown fields, the extra-data flag sets) the decoders say so.
_HAVOK: FlaggedParts = [(CHANGE_REFR_HAVOK_MOVE, [("havok", read_vs_bytes)])]


def _reference_parts(extra_flags: int) -> FlaggedParts:
    return [
        (CHANGE_FORM_FLAGS, [("flags", CHANGE_FORM_FLAGS_PART)]),
        (CHANGE_REFR_BASEOBJECT, [("base_object", "refid")]),
        (CHANGE_REFR_SCALE, [("scale", "float32")]),
        (extra_flags, [("extra_data", read_extra_data)]),
        (CHANGE_REFR_INVENTORY | CHANGE_REFR_LEVELED_INVENTORY, [("inventory", read_inventory)]),
        (CHANGE_REFR_ANIMATION, [("animation", read_vs_bytes)]),
    ]


REFR_PARTS: FlaggedParts = _HAVOK + _reference_parts(REFR_EXTRA_FLAGS)
ACHR_PARTS_AFTER_UNKNOWNS: FlaggedParts = _reference_parts(ACHR_EXTRA_FLAGS)


# -- per-type bodies -------------------------------------------------------------------

# UESP REFR Changeform "Explosion" (see decode_refr for when it is read).
EXPLOSION: Struct = [
    ("unks", Float32s(4)),
    ("unk1", Array(2, "uint32")),
    ("unks2", Float32s(2)),
    ("unks3", Float32s(3)),
    ("unks4", Float32s(3)),
    ("unk5", "float32"),
    ("refs", Array(4, "refid")),
    ("unk6", "float32"),
    ("unk7", "uint32"),
    ("flag", "uint8"),
]
#   followed by NonActorMagicCaster (extradata.NON_ACTOR_MAGIC_CASTER) if flag != 0.


def _try_explosion(r: Reader, ctx: Context) -> Record | None:
    """Read the rest of `r` as an Explosion, if it fits exactly.

    Returns None (and leaves `r` unmoved) unless the Explosion decodes and consumes
    every remaining byte.
    """
    t = r.fork()
    try:
        out = read_struct(t, EXPLOSION, ctx)
        if out["flag"]:
            out["non_actor_magic_caster"] = read_struct(t, NON_ACTOR_MAGIC_CASTER, ctx)
    except DecodeError:
        return None
    if not t.at_end():
        return None
    r.pos = t.pos
    return out


def decode_refr(r: Reader, form_id: int, flags: int, ctx: Context, strict: bool = True) -> Record:
    """Decode a UESP "REFR change form" body: initial data, then REFR_PARTS."""
    itype = initial_type(form_id, flags)
    out: Record = {"initial": read_initial_data(r, itype, ctx)}
    out.update(read_flagged_parts(r, flags, REFR_PARTS, ctx))
    # UESP also lists an Explosion part, present when the initial type is 5 and the base
    # object is an EXPL. The save does not say which base objects are EXPL (that needs the
    # plugin files), so it is recognised by fit instead: on a type-5 REFR with bytes left,
    # the remainder is read as an Explosion and accepted only if it ends exactly at the
    # end of the record. Otherwise the strict end check reports the leftover bytes.
    if not r.at_end() and itype == INITIAL_TYPE_CREATED:
        explosion = _try_explosion(r, ctx)
        if explosion is not None:
            out["explosion"] = explosion
    return _finish(r, out, strict=strict)


def decode_achr_documented(r: Reader, form_id: int, flags: int, ctx: Context) -> Record:
    """Decode UESP "ACHR change form", up to its "TODO: Parse rest of ACHR form".

    Layout: initial data, the Havok part, two fields that are always present
    (unknownInteger uint32, unknownData uint8[4]), then ACHR_PARTS_AFTER_UNKNOWNS.
    The reader is left at the first undocumented byte (see actor.py for the rest).
    """
    out: Record = {"initial": read_initial_data(r, initial_type(form_id, flags), ctx)}
    out.update(read_flagged_parts(r, flags, _HAVOK, ctx))
    out["unknown_integer"] = r.uint32()
    out["unknown_data"] = r.bytes(4)
    out.update(read_flagged_parts(r, flags, ACHR_PARTS_AFTER_UNKNOWNS, ctx))
    return out


def decode_npc(r: Reader, form_id: int, flags: int, ctx: Context, strict: bool = True) -> Record:
    """Decode an NPC_ change form body (npc.NPC_PARTS) and check it ends where the data does."""
    return _finish(r, decode_npc_body(r, flags, ctx), strict=strict)


def _quest_run_data_item(r: Reader, ctx: Context) -> Value:
    """Read QuestRunDataItem: unk uint32; flag uint8; refs refID[1 if flag == 0 else 5]."""
    unk, flag = r.uint32(), r.uint8()
    refs: list[Value] = [ctx.refid(r) for _ in range(1 if flag == 0 else 5)]
    return {"unk": unk, "flag": flag, "refs": refs}


# QuestRunDataItem3Data types whose `unk` is a RefID (UESP lists 1, 2, 4; see below for 0).
_RUN_DATA_ITEM3_REFID_TYPES = (0, 1, 2, 4)
_RUN_DATA_ITEM3_UINT32_TYPE = 3


def _quest_run_data_item3_data(r: Reader, ctx: Context) -> Value:
    """Read QuestRunDataItem3Data: type uint32; unk: RefID for types 1, 2, 4, uint32 for 3.

    Type 0 is not in UESP's list. Reading it as a RefID is INFERRED: in the 27 Nov saves
    about 50 quests have type 0 entries, and with a RefID every QUST change form decodes
    to its last byte, while uint32 or no data leaves them misaligned. The values seen
    (00000000, 00000014 = player, other references) fit a RefID. Other types raise.
    """
    item_type = r.uint32()
    if item_type in _RUN_DATA_ITEM3_REFID_TYPES:
        return {"type": item_type, "unk": ctx.refid(r)}
    if item_type == _RUN_DATA_ITEM3_UINT32_TYPE:
        return {"type": item_type, "unk": r.uint32()}
    raise r.fail(f"QuestRunDataItem3Data type {item_type} is undocumented")


_QUEST_RUN_DATA: Struct = [
    ("unk", "uint8"),
    ("quest_run_data_item", Array("uint32", _quest_run_data_item)),
    ("quest_run_data_item2", Array("uint32", [("unk", "uint32"), ("ref", "refid")])),
    ("flag", "uint8"),
]
_QUEST_RUN_DATA_ITEM3: Struct = [
    ("unk1", "uint32"),
    ("unk2", "float32"),
    ("quest_run_data_item3_data", Array("uint32", _quest_run_data_item3_data)),
]


def _quest_run_data(r: Reader, ctx: Context) -> Value:
    """Read QuestRunData.

    unk uint8; count uint32; QuestRunDataItem[count]; count2 uint32;
    QuestRunDataItem2[count2]; flag uint8; QuestRunDataItem3 if flag != 0.
    """
    out = read_struct(r, _QUEST_RUN_DATA, ctx)
    if out["flag"]:
        out["quest_run_data_item3"] = read_struct(r, _QUEST_RUN_DATA_ITEM3, ctx)
    return out


_QUEST_INSTANCE_DATA: Struct = [
    ("unk", "uint32"),
    ("refs", Array("vsval", [("unk", "uint32"), ("ref", "refid")])),  # UESP: count, struct[count]
    (
        "refs2",
        Array("vsval", [("ref", "refid"), ("unk", "uint32")]),
    ),  # UESP: count2, struct[count2]
    ("unk2", "uint16"),  # UESP: unk (second of that name)
    ("unk3", "uint8"),  # UESP: unk2
]
_QUEST_INSTANCES: Struct = [
    ("unk", "uint32"),
    ("quest_instance_data", Array("vsval", _QUEST_INSTANCE_DATA)),
]

# UESP "Save File Format/QUST Changeform": all parts, in stored order. Where UESP gives an
# array no name ("struct {...}[count]") or reuses a name within one structure, the key is
# made up in UESP's style and the comment gives UESP's wording.
# CHANGE_QUEST_SCRIPT has no data of its own here.
QUST_PARTS: FlaggedParts = [
    (CHANGE_FORM_FLAGS, [("flags", CHANGE_FORM_FLAGS_PART)]),
    (CHANGE_QUEST_FLAGS, [("quest_flags", "uint16")]),
    (CHANGE_QUEST_SCRIPT_DELAY, [("script_delay", "float32")]),
    (
        CHANGE_QUEST_STAGES,
        [("quest_stages", Array("vsval", [("stage", "int16"), ("stage_status_bool", "uint8")]))],
    ),
    (
        CHANGE_QUEST_OBJECTIVES,
        [("quest_objectives", Array("vsval", [("unk", "uint32"), ("unk2", "uint32")]))],
    ),
    (CHANGE_QUEST_RUNDATA, [("quest_run_data", _quest_run_data)]),
    (CHANGE_QUEST_INSTANCES, [("quest_instances", _QUEST_INSTANCES)]),
    (CHANGE_QUEST_ALREADY_RUN, [("unk", "uint8")]),
]


def decode_qust(r: Reader, form_id: int, flags: int, ctx: Context, strict: bool = True) -> Record:
    """Decode a UESP "QUST change form" body (QUST_PARTS)."""
    return _finish(r, read_flagged_parts(r, flags, QUST_PARTS, ctx), strict=strict)


# UESP "FLST change form": CHANGE_FORM_LIST_ADDED_FORM adds uint32 count, refId[count].
FLST_PARTS: FlaggedParts = [
    (CHANGE_FORM_FLAGS, [("flags", CHANGE_FORM_FLAGS_PART)]),
    (CHANGE_FORM_LIST_ADDED_FORM, [("forms", Array("uint32", "refid"))]),
]


def decode_flst(r: Reader, form_id: int, flags: int, ctx: Context, strict: bool = True) -> Record:
    """Decode a UESP "FLST change form" body (FLST_PARTS)."""
    return _finish(r, read_flagged_parts(r, flags, FLST_PARTS, ctx), strict=strict)
