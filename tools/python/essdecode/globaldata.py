"""Global data decoders (UESP "Save File Format/<name>" pages, one per type).

Types without a decoder here are returned as bytes by `decode_global_data`.
Each decoder must consume its data exactly; leftover bytes raise DecodeError.
"""

from __future__ import annotations

from collections.abc import Callable
from typing import TypeAlias

from .reader import Reader
from .spec import Array, Context, Record, Struct, Value, read_struct

GlobalDataDecoder: TypeAlias = Callable[[Reader, Context], Value]

GLOBAL_DATA_TYPES: dict[int, str] = {
    0: "Misc Stats",
    1: "Player Location",
    2: "TES",
    3: "Global Variables",
    4: "Created Objects",
    5: "Effects",
    6: "Weather",
    7: "Audio",
    8: "SkyCells",
    100: "Process Lists",
    101: "Combat",
    102: "Interface",
    103: "Actor Causes",
    104: "Unknown 104",
    105: "Detection Manager",
    106: "Location MetaData",
    107: "Quest Static Data",
    108: "StoryTeller",
    109: "Magic Favorites",
    110: "PlayerControls",
    111: "Story Event Manager",
    112: "Ingredient Shared",
    113: "MenuControls",
    114: "MenuTopicManager",
    1000: "Temp Effects",
    1001: "Papyrus",
    1002: "Anim Objects",
    1003: "Timer",
    1004: "Synchronized Animations",
    1005: "Main",
}

MISC_STAT_CATEGORIES = ["General", "Quest", "Combat", "Magic", "Crafting", "Crime", "DLC"]


def decode_misc_stats(r: Reader, ctx: Context) -> list[Value]:
    """Decode Misc Stats (type 0).

    count uint32; Misc Stat[count] = {name wstring; category uint8; value int32}.
    """
    n = r.count(r.uint32(), 7, "misc stats")
    return [{"name": r.wstring(), "category": r.uint8(), "value": r.int32()} for _ in range(n)]


_PLAYER_LOCATION: Struct = [
    ("next_objectid", "uint32"),
    ("world_space1", "refid"),
    ("coor_x", "int32"),
    ("coor_y", "int32"),
    ("world_space2", "refid"),
    ("pos_x", "float32"),
    ("pos_y", "float32"),
    ("pos_z", "float32"),
]


def decode_player_location(r: Reader, ctx: Context) -> Record:
    """Decode Player Location (type 1).

    nextObjectid uint32; worldSpace1 RefID; coorX, coorY int32; worldSpace2 RefID;
    posX, posY, posZ float32; unk uint8 (UESP: "vsval? It seems absent in 9th version").
    """
    out = read_struct(r, _PLAYER_LOCATION, ctx)
    if not r.at_end():
        out["unk"] = r.uint8()
    return out


def decode_global_variables(r: Reader, ctx: Context) -> list[Value]:
    """Decode Global Variables (type 3).

    count vsval; Global Variable[count] = {formID RefID; value float32}.
    """
    n = r.count(r.vsval(), 7, "global variables")
    return [{"form_id": ctx.refid(r), "value": r.float32()} for _ in range(n)]


_ENCHANTMENT: Struct = [
    ("ref_id", "refid"),
    ("times_used", "uint32"),
    (
        "effects",
        Array(
            "vsval",
            [
                ("effect_id", "refid"),
                ("info", [("magnitude", "float32"), ("duration", "uint32"), ("area", "uint32")]),
                ("price", "float32"),
            ],
        ),
    ),
]
_CREATED_OBJECTS: Struct = [
    (name, Array("vsval", _ENCHANTMENT))
    for name in ("weapon_ench_table", "armour_ench_table", "potion_table", "poison_table")
]


def decode_created_objects(r: Reader, ctx: Context) -> Record:
    """Decode Created Objects (type 4).

    weaponEnchTable, armourEnchTable, potionTable, poisonTable: each a vsval count,
    then Enchantment[count].
    """
    return read_struct(r, _CREATED_OBJECTS, ctx)


_EFFECTS: Struct = [
    (
        "image_space_modifiers",
        Array(
            "vsval",
            [
                ("strength", "float32"),
                ("timestamp", "float32"),
                ("unknown", "uint32"),
                ("effect_id", "refid"),
            ],
        ),
    ),
    ("unknown1", "float32"),
    ("unknown2", "float32"),
]


def decode_effects(r: Reader, ctx: Context) -> Record:
    """Decode Effects (type 5).

    count vsval; Effect[count] = {strength float32; timestamp float32; unknown uint32;
    effectID RefID}; then two unknown float32.
    """
    return read_struct(r, _EFFECTS, ctx)


_MAGIC_FAVORITES: Struct = [
    ("favorited_magics", Array("vsval", "refid")),
    ("magic_hot_keys", Array("vsval", "refid")),
]


def decode_magic_favorites(r: Reader, ctx: Context) -> Record:
    """Decode Magic Favorites (type 109).

    count0 vsval; favoritedMagics RefID[count0]; count1 vsval; magicHotKeys RefID[count1].
    """
    return read_struct(r, _MAGIC_FAVORITES, ctx)


def decode_ingredient_shared(r: Reader, ctx: Context) -> list[Value]:
    """Decode Ingredient Shared (type 112): pairs that failed to combine in alchemy.

    count uint32; Ingredients Combined[count] = {ingredient0, ingredient1 RefID}.
    """
    n = r.count(r.uint32(), 6, "ingredient pairs")
    return [{"ingredient0": ctx.refid(r), "ingredient1": ctx.refid(r)} for _ in range(n)]


DECODERS: dict[int, GlobalDataDecoder] = {
    0: decode_misc_stats,
    1: decode_player_location,
    3: decode_global_variables,
    4: decode_created_objects,
    5: decode_effects,
    109: decode_magic_favorites,
    112: decode_ingredient_shared,
}


def decode_global_data(gtype: int, data: bytes, ctx: Context) -> Value:
    """Decode one global data entry, or return None if its type has no decoder.

    The decoder must consume `data` exactly; leftover bytes raise DecodeError.
    """
    decoder = DECODERS.get(gtype)
    if decoder is None:
        return None
    r = Reader(data, context=f"global data {gtype} ({GLOBAL_DATA_TYPES.get(gtype, '?')})")
    value = decoder(r, ctx)
    r.expect_end()
    return value
