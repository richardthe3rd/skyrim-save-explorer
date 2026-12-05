"""Extra data (UESP "Skyrim Mod:Save File Format/Extra data").

    count       vsval
    extra data  struct { uint8 type; <layout for type> }[count]

Names and layouts are UESP's. Where FallrimTools/ReSaver (ChangeFormExtraDataData.java)
differs, the note says so. Types with no complete layout in either source raise
DecodeError: the rest of the record can't be located safely after one.
"""

from __future__ import annotations

from typing import TYPE_CHECKING, Final

from .npc import decode_npc_body
from .spec import Array, Bytes, Context, Float32s, Layout, Record, Struct, Value, read, read_struct

if TYPE_CHECKING:
    from .reader import Reader

# Short names so that the tables below read like UESP's.
V: Final = "vsval"
U8: Final = "uint8"
I8: Final = "int8"
U16: Final = "uint16"
U32: Final = "uint32"
F: Final = "float32"
R: Final = "refid"
W: Final = "wstring"


def _vs_array(item: Layout) -> Array:
    """UESP `vsval count; item[count]`."""
    return Array(V, item)


def read_vs_bytes(r: Reader, ctx: Context) -> Value:
    """Read vsval count; uint8 data[count] (opaque blocks: Havok, animation, magic target data)."""
    return r.bytes(r.count(r.vsval(), 1, "byte array"))


_NO_ARROW_DATA = 0xFFFF  # AttachedArrows3D: unknU16 value after which nothing follows
_TEXT_DISPLAY_HAS_TEXT = -2  # TextDisplayData: unk value that (with null refs) carries text
_PACKAGE_DATA_NONE = 0xFF  # PackageData: unk == -1 (as uint8) means no package data

# -- composite layouts (UESP subsections of the Extra data page) -------------------

NON_ACTOR_MAGIC_CASTER_DATA: Struct = [
    ("unk", U32),
    ("ref", R),
    ("unk2", U32),
    ("unk3", U32),
    ("ref2", R),
    ("unk4", F),
]  # UESP names the last field unk3 too
NON_ACTOR_MAGIC_CASTER: Struct = [("data", NON_ACTOR_MAGIC_CASTER_DATA), ("ref", R), ("ref2", R)]


MAGIC_TARGET: Struct = [("ref", R), ("unk", U8), ("unk2", V), ("data", read_vs_bytes)]
INFO_GENERAL_TOPIC: Struct = [("unk", W), ("bytes", Bytes(5)), ("refs", Array(4, R))]
GROUP_CONSTRAINT: Struct = [
    ("unk", U32),
    ("ref", R),
    ("string", W),
    ("string2", W),
    ("floats", Float32s(3)),
    ("floats2", Float32s(3)),
    ("unk2", U32),
    ("unk3", F),
]
DISMEMBERED_LIMB_DATA: Struct = [("unk", Bytes(4)), ("refs", _vs_array(R))]
DISMEMBERED_LIMBS: Struct = [
    ("unk", U16),
    ("unk2", U32),
    ("unk3", U32),
    ("unk4", U8),
    ("ref", R),
    ("limb_data", _vs_array(DISMEMBERED_LIMB_DATA)),
]
SAY_TO_TOPIC_INFO_DATA2: Struct = [
    ("text1", W),
    ("text2", W),
    ("unk", U32),
    ("unk2", U32),
    ("unk3", U8),
    ("refs", Array(3, R)),
    ("unk4", U8),
]
SAY_TO_TOPIC_INFO_DATA: Struct = [
    ("data2", _vs_array(SAY_TO_TOPIC_INFO_DATA2)),
    ("unk", U16),
    ("refs", Array(4, R)),
]


def _attached_arrows_3d_data(r: Reader, ctx: Context) -> Value:
    """Read AttachedArrows3D data.

    ref refID; then, if ref != 0: unknU16 uint16, and unless that is 0xFFFF,
    unk2 uint32 and unks float[8].
    """
    ref = ctx.refid(r)
    out: Record = {"ref": ref}
    if ref:
        unkn_u16 = r.uint16()
        out["unkn_u16"] = unkn_u16
        if unkn_u16 != _NO_ARROW_DATA:
            out["unk2"] = r.uint32()
            out["unks"] = r.floats(8)
    return out


ATTACHED_ARROWS_3D: Struct = [
    ("arrows", _vs_array(_attached_arrows_3d_data)),
    ("unk", U16),
    ("unk1", U16),
]


def _text_display_data(r: Reader, ctx: Context) -> Value:
    """Read TextDisplayData.

    refID ref1, ref2; sint32 unk; wstring text only if unk == -2 and both refs are null.
    """
    ref1, ref2, unk = ctx.refid(r), ctx.refid(r), r.int32()
    out: Record = {"ref1": ref1, "ref2": ref2, "unk": unk}
    if unk == _TEXT_DISPLAY_HAS_TEXT and not ref1 and not ref2:
        out["text"] = r.wstring()
    return out


def _leveled_creature(r: Reader, ctx: Context) -> Value:
    """Read LeveledCreature.

    refID unk1, unk2; uint32 NPC change flags; then an NPC_ change form body
    decoded with those flags.
    """
    unk1, unk2, npc_change_flags = ctx.refid(r), ctx.refid(r), r.uint32()
    return {
        "unk1": unk1,
        "unk2": unk2,
        "npc_change_flags": npc_change_flags,
        "npc": decode_npc_body(r, npc_change_flags, ctx),
    }


def _tres_pass_package(r: Reader, ctx: Context) -> Value:
    """Read TresPassPackage.

    UESP: refId unk; "if refId != 0, more data follows. To be updated."

    The null case is complete. The rest is undocumented (ReSaver rejects a null refID and
    gives no layout either), so a non-null refID raises: the record can't be followed.
    """
    unk = ctx.refid(r)
    if unk:
        raise r.fail("extra data TresPassPackage: layout after a non-null refID is undocumented")
    return {"unk": unk}


def _package_data(r: Reader, ctx: Context) -> Value:
    """Read PackageData.

    UESP: uint8 unk; "if unk != -1, then package data follows. To be updated."

    unk == 0xFF (-1) is complete. Otherwise the layout is undocumented and this raises.
    (In the 27 Nov saves every PackageData seen starts 0x12, so all of them raise.)
    """
    unk = r.uint8()
    if unk != _PACKAGE_DATA_NONE:
        raise r.fail(
            f"extra data PackageData: unk = 0x{unk:02X}; the package data that "
            f"follows is undocumented"
        )
    return {"unk": unk}


# Type 135's per-breadcrumb struct (UESP).
_FOLLOWER_SWIM_BREADCRUMB: Struct = [
    ("unks2", Float32s(3)),
    ("ref", R),
    ("unks3", Float32s(3)),
    ("ref2", R),
    ("unk2", U8),
]


# type -> (UESP name, layout). Layout [] means the type carries no data.
EXTRA_DATA_TYPES: dict[int, tuple[str, Layout]] = {
    22: ("Worn", []),
    23: ("WornLeft", []),
    24: ("PackageStartLocation", [("unk", R), ("pos", Float32s(3)), ("unk1", F)]),
    25: ("Package", [("unk", R), ("unk2", R), ("unk3", U32), ("unk4", Bytes(3))]),
    26: ("TresPassPackage", _tres_pass_package),
    27: ("RunOncePacks", [("packs", _vs_array([("id", R), ("unk", U8)]))]),
    28: ("ReferenceHandle", [("id", R)]),
    29: ("unknown29", []),
    30: ("LevCreaModifier", [("mod", U32)]),
    31: ("Ghost", [("unk", U8)]),
    32: ("Unknown32", []),  # ReSaver only
    33: ("Ownership", [("owner", R)]),
    34: ("Global", [("unk", R)]),
    35: ("Rank", [("rank_id", R)]),
    36: ("Count", [("count", U16)]),
    37: ("Health", [("health", F)]),
    39: ("TimeLeft", [("time", U32)]),
    40: ("Charge", [("charge", F)]),
    42: ("Lock", [("unks", Bytes(2)), ("unk_id", R), ("unks2", Array(2, U32))]),
    43: ("Teleport", [("unk", Float32s(3)), ("unk2", Float32s(3)), ("unk3", U8), ("ref", R)]),
    44: ("MapMarker", [("unk", U8)]),
    45: ("LeveledCreature", _leveled_creature),
    46: ("LeveledItem", [("unk", U32), ("unk2", U8)]),
    47: ("Scale", [("scale", F)]),
    49: ("NonActorMagicCaster", NON_ACTOR_MAGIC_CASTER),
    50: ("NonActorMagicTarget", [("ref", R), ("targets", _vs_array(MAGIC_TARGET))]),
    52: ("PlayerCrimeList", [("crimes", _vs_array([("unk", U32), ("unk2", U32)]))]),
    53: ("Unknown53", []),  # ReSaver only
    56: ("ItemDropper", [("unk", R)]),
    61: ("CannotWear", []),  # ReSaver reads a refID here
    62: ("ExtraPoison", [("ref", R), ("unk", U32)]),
    68: ("FriendHits", [("unk", _vs_array(F))]),
    69: ("HeadingTarget", [("target_id", R)]),
    72: ("StartingWorldOrCell", [("world_or_cell_id", R)]),  # UESP spells it "wordOrCellID"
    73: ("Hotkey", [("key", U8)]),
    76: ("InfoGeneralTopic", INFO_GENERAL_TOPIC),
    77: ("HasNoRumors", [("unk", U8)]),
    79: ("TerminalState", [("unks", Bytes(2))]),
    83: ("unknown83", [("unk", U32)]),
    84: ("CanTalkToPlayer", [("flag", U8)]),
    85: ("ObjectHealth", [("health", F)]),
    88: ("ModelSwap", [("model_id", R), ("unk", U32)]),
    89: ("Radius", [("radius", U32)]),  # ReSaver reads a float
    91: (
        "FactionChanges",
        [("changes", _vs_array([("faction", R), ("rank", I8)])), ("faction2", R), ("rank2", I8)],
    ),
    92: ("DismemberedLimbs", DISMEMBERED_LIMBS),
    93: ("ActorCause", [("actor_cause_id", U32)]),
    101: ("CombatStyle", [("combat_style", R)]),
    102: ("Unknown102", [("ref1", R), ("ref2", R)]),  # ReSaver only ("MYSTERIOUS")
    104: ("OpenCloseActivateRef", [("ref", R)]),
    106: ("Ammo", [("ammo_id", R), ("ammo_count", U32)]),
    108: ("PackageData", _package_data),
    111: (
        "SayTopicInfoOnceADay",
        [("infos", _vs_array([("info", R), ("unk1", U32), ("unk2", U32)]))],
    ),
    112: ("EncounterZone", [("ref", R)]),
    # UESP's row ends with SayToTopicInfoData. No type 113 occurs in the 27 Nov saves.
    113: (
        "SayToTopicInfo",
        [("ref", R), ("unk", U8), ("unk2", U32), ("ref2", R), ("data", SAY_TO_TOPIC_INFO_DATA)],
    ),
    120: ("GuardedRefData", [("refs", _vs_array([("ref", R), ("unk1", U32), ("unk2", U8)]))]),
    133: ("AshPileRef", [("ref", R)]),
    # ReSaver reads four refIDs here (marked "TEST"). UESP's layout is used: with it, all
    # 185 actors carrying type 135 in the 27 Nov Save 7 decode to the end of their inventory.
    135: (
        "FollowerSwimBreadcrumbs",
        [
            ("unks", Float32s(3)),
            ("ref", R),
            ("unk", U32),
            ("breadcrumbs", _vs_array(_FOLLOWER_SWIM_BREADCRUMB)),
        ],
    ),
    136: ("AliasInstanceArray", [("aliases", _vs_array([("ref", R), ("unk", U32)]))]),
    140: ("PromotedRef", [("refs", _vs_array(R))]),
    142: ("OutfitItem", [("item", R)]),
    146: ("SceneData", [("ref", R)]),
    149: ("FromAlias", [("ref", R), ("unk", U32)]),
    150: ("ShouldWear", [("unk", U8)]),
    152: ("AttachedArrows3D", ATTACHED_ARROWS_3D),
    153: ("TextDisplayData", _text_display_data),
    155: ("Enchantment", [("ref", R), ("unk", U16)]),
    156: ("Soul", [("unk", U8)]),
    157: ("ForcedTarget", [("target_id", R)]),
    159: ("UniqueID", [("id", U32), ("id2", U16)]),
    160: ("Flags", [("flags", U32)]),
    161: ("RefrPath", [("unks", Float32s(18)), ("unks2", Array(4, U32))]),
    164: ("ForcedLandingMarker", [("ref", R)]),
    169: ("Interaction", [("unk", U32), ("ref1", R), ("ref2", R), ("unk2", U8)]),
    174: ("GroupConstraint", GROUP_CONSTRAINT),
    175: ("ScriptedAnimDependence", [("deps", Array(U32, [("ref", R), ("unk", U32)]))]),
    176: ("CachedScale", [("scale1", F), ("scale2", F)]),
}
# Note on ReSaver's extra "types" 0, 4, 8 and 12 ("NULL", "ExtraExtraData1-3"): ReSaver
# reads one Extra data per inventory item, where UESP has a vsval count of Extra data
# structures. Read UESP's way, a "type" 0/4/8/12 is the count byte (0-3 entries) of the
# next list, so those types are not real and are not listed here.


def read_extra_entry(r: Reader, ctx: Context) -> Record:
    """Read one {uint8 type; data} entry as {"type", "name", **fields}.

    A type whose layout is a callable puts its result under "data".
    """
    code = r.uint8()
    if code not in EXTRA_DATA_TYPES:
        raise r.fail(f"unknown extra data type {code}")
    name, layout = EXTRA_DATA_TYPES[code]
    entry: Record = {"type": code, "name": name}
    if isinstance(layout, list):
        entry.update(read_struct(r, layout, ctx))
    else:
        entry["data"] = read(r, layout, ctx)
    return entry


def read_extra_data(r: Reader, ctx: Context) -> list[Value]:
    """Read an Extra data list: vsval count, then that many entries."""
    n = r.count(r.vsval(), 1, "extra data")
    return [read_extra_entry(r, ctx) for _ in range(n)]
