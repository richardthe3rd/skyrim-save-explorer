"""NPC_ (actor base) change form body (UESP "Skyrim Mod:NPC ChangeForm").

Checked against that page (last edited 8 Jan 2021): part order, types and sizes match.
Keys are UESP's field names in snake_case (factionID -> faction_id, leveledspells,
defOutfit -> def_outfit); the NPC face table has prose names only, so its keys are
descriptive (hair_color, skin_tone, head_parts, face_morphs, face_part_presets).

Kept apart from changeforms.py because extra data type 45 (LeveledCreature) embeds an
NPC_ body, and changeforms.py in turn reads extra data.
"""

from __future__ import annotations

from typing import TYPE_CHECKING

from .flags import (
    CHANGE_ACTOR_BASE_AIDATA,
    CHANGE_ACTOR_BASE_DATA,
    CHANGE_ACTOR_BASE_FACTIONS,
    CHANGE_ACTOR_BASE_FULLNAME,
    CHANGE_ACTOR_BASE_SPELLLIST,
    CHANGE_FORM_FLAGS,
    CHANGE_NPC_CLASS,
    CHANGE_NPC_DEFAULT_OUTFIT,
    CHANGE_NPC_FACE,
    CHANGE_NPC_GENDER,
    CHANGE_NPC_RACE,
    CHANGE_NPC_SKILLS,
    CHANGE_NPC_SLEEP_OUTFIT,
)
from .spec import Array, Bytes, Context, FlaggedParts, Record, Struct, Value, read_flagged_parts

if TYPE_CHECKING:
    from .reader import Reader

# UESP "Change form flags" part (CHANGE_FORM_FLAGS), shared by every change form type.
CHANGE_FORM_FLAGS_PART: Struct = [("flag", "uint32"), ("unknown", "uint16")]


def _read_npc_face(r: Reader, ctx: Context) -> Value:
    """Read UESP "NPC face" and its "FaceData".

    unk1        uint8      0 = no face data follows
    hairColor   refID
    skinTone    uint32     (kept as 4 bytes: an RGBA colour)
    skin        refID
    headParts   vsval count; refID[count]
    unk2        uint8      0 = no FaceData follows
    FaceData    uint32 count; float32[count] morphs; uint32 count2; int32[count2] presets
    """
    unk1 = r.uint8()
    face: Record = {"unk1": unk1}
    if not unk1:
        return face
    face["hair_color"] = ctx.refid(r)
    face["skin_tone"] = r.bytes(4)
    face["skin"] = ctx.refid(r)
    face["head_parts"] = [ctx.refid(r) for _ in range(r.count(r.vsval(), 3, "head parts"))]
    unk2 = r.uint8()
    face["unk2"] = unk2
    if unk2:
        face["face_morphs"] = r.floats(r.count(r.uint32(), 4, "face morphs"))
        n = r.count(r.uint32(), 4, "face presets")
        face["face_part_presets"] = [r.int32() for _ in range(n)]
    return face


# UESP "NPC_ change form": parts in stored order, each present when its flag is set.
# ACBS, AIDT and DNAM are kept as bytes: their layout is that of the plugin record
# subfields of the same name.
NPC_PARTS: FlaggedParts = [
    (CHANGE_FORM_FLAGS, [("flags", CHANGE_FORM_FLAGS_PART)]),
    (CHANGE_ACTOR_BASE_DATA, [("acbs", Bytes(24))]),
    (
        CHANGE_ACTOR_BASE_FACTIONS,
        [("factions", Array("vsval", [("faction_id", "refid"), ("rank", "int8")]))],
    ),
    (
        CHANGE_ACTOR_BASE_SPELLLIST,
        [
            ("spells", Array("vsval", "refid")),
            ("leveledspells", Array("vsval", "refid")),
            ("shouts", Array("vsval", "refid")),
        ],
    ),
    (CHANGE_ACTOR_BASE_AIDATA, [("aidt", Bytes(20))]),
    (CHANGE_ACTOR_BASE_FULLNAME, [("name", "wstring")]),
    (CHANGE_NPC_SKILLS, [("dnam", Bytes(52))]),
    (CHANGE_NPC_CLASS, [("class", "refid")]),
    (CHANGE_NPC_RACE, [("race", "refid"), ("old_race", "refid")]),
    (CHANGE_NPC_FACE, [("face", _read_npc_face)]),
    (CHANGE_NPC_GENDER, [("gender", "uint8")]),
    (CHANGE_NPC_DEFAULT_OUTFIT, [("def_outfit", "refid")]),
    (CHANGE_NPC_SLEEP_OUTFIT, [("sleep_outfit", "refid")]),
]


def decode_npc_body(r: Reader, flags: int, ctx: Context) -> Record:
    """Decode an NPC_ change form body (NPC_PARTS) with change flags `flags`.

    Does not check for trailing bytes; the caller does.
    """
    return read_flagged_parts(r, flags, NPC_PARTS, ctx)
