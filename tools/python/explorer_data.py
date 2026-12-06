#!/usr/bin/env python3
"""Explorer data for one save, built on essdecode (the tested decoder) plus name lookup.

    python3 -I /mnt/project-files/tools/explorer_data.py SAVE.ess > SAVE.json
    python3 -I /mnt/project-files/tools/build_explorer.py OUTDIR --detail 3 all/*.json

Writes the JSON shape that build_explorer.py and explorer_template.html read (the shape
skyrim_save_parser.py used to write), so the explorer itself is unchanged. Keys ending in
_inferred keep their old names for the explorer, even where the data is now documented.

Where the data comes from:
  documented   decoded by essdecode from a UESP layout: header, stats, position, game
               time, survival globals, favourites, player-made items, inventories,
               player factions, quests, books, cleared locations, map markers, enchantments
  inferred     essdecode's labelled inferred layouts (essdecode/actor.py): perks, spells,
               skills, attributes
  heuristic    read here from change-form bodies essdecode keeps as raw bytes, using the
               layouts the old parser worked out from this playthrough's saves (marked
               HEURISTIC below): active effects, crime counters, known ingredient
               effects, words of power

No names: the Python has no reader for the game's plugin files, so every form shows as its ID in
8 hex digits, and an ingredient's effects as "effect 1" to "effect 4". The C# app names them from
the game's own files.
"""
from __future__ import annotations

import base64
import datetime
import json
import os
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from essdecode import decode, read_save                       # noqa: E402
from essdecode.flags import (CHANGE_BOOK_READ, CHANGE_BOOK_TEACHES,  # noqa: E402
                             CHANGE_FACTION_CRIME_COUNTS, CHANGE_FACTION_FLAGS,
                             CHANGE_FACTION_REACTIONS, CHANGE_INGREDIENT_USE,
                             CHANGE_LOCATION_CLEARED, CHANGE_QUEST_FLAGS, CHANGE_FORM_TYPES)
from essdecode.reader import Reader                           # noqa: E402

def hx(form_id: int) -> str:
    return "%08X" % form_id


def nm(form_id: int) -> str:
    return hx(form_id)


PERKS = {0x000F2CA6: 'Novice Alteration', 0x000F2CA7: 'Novice Conjuration', 0x000F2CA8: 'Novice Destruction',
         0x000F2CAA: 'Novice Restoration', 0x000C44B7: 'Apprentice Alteration', 0x000C44BF: 'Apprentice Destruction',
         0x000C44C0: 'Adept Destruction', 0x000581E7: 'Augmented Flames 1', 0x0010FCF8: 'Augmented Flames 2',
         0x000581EA: 'Augmented Frost 1', 0x0010FCF9: 'Augmented Frost 2', 0x00058200: 'Augmented Shock 1',
         0x000153CF: 'Destruction Dual Casting', 0x000640B3: 'Mystic Binding', 0x000153D2: 'Impact', 0x0010D969: 'Well Rested (hidden)', 0x00053128: 'Magic Resistance 1',
         0x000D7999: 'Mage Armor 1', 0x000D799A: 'Mage Armor 2', 0x000D799B: 'Mage Armor 3', 0x000BEE97: 'Enchanter 1',
         0x000C367C: 'Enchanter 2', 0x000C367D: 'Enchanter 3', 0x000581F4: 'Recovery 1', 0x000581F5: 'Recovery 2',
         0x000E5F49: 'Mage Stone (stone perk)', 0x0006BC37: 'MGEnthirVendorPerk (hidden)'}
SPELLS = {0x00012FCD: 'Flames', 0x00012FCC: 'Healing', 0x00012FD0: 'Firebolt', 0x0001C789: 'Fireball',
          0x0002B96B: 'Frostbite', 0x0002B96C: 'Ice Spike', 0x0002DD2A: 'Sparks', 0x0002DD29: 'Lightning Bolt',
          0x0005DB90: 'Fire Rune', 0x000204C3: 'Conjure Flame Atronach', 0x000640B6: 'Conjure Familiar',
          0x000211EB: 'Bound Sword', 0x0007E8E1: 'Raise Zombie', 0x0005AD5C: 'Oakflesh', 0x0005AD5D: 'Stoneflesh',
          0x00043324: 'Candlelight', 0x000211EE: 'Detect Life', 0x0004DEE8: 'Courage', 0x00021143: 'Clairvoyance',
          0x00013018: 'Lesser Ward', 0x000AA022: 'Dragonskin', 0x000E5F47: 'Mage Stone (ability)'}
SKILLS = ['One-Handed', 'Two-Handed', 'Archery', 'Block', 'Smithing', 'Heavy Armor', 'Light Armor', 'Pickpocket',
          'Lockpicking', 'Sneak', 'Alchemy', 'Speech', 'Alteration', 'Conjuration', 'Destruction', 'Illusion',
          'Restoration', 'Enchanting']
SKILL_AVS = range(6, 24)          # ActorValue indices of the 18 skills, in SKILLS order
ATTRIBUTE_AVS = {24: 'Health', 25: 'Magicka', 26: 'Stamina', 27: 'HealRate', 28: 'MagickaRate',
                 29: 'StaminaRate', 32: 'CarryWeight'}
MONTHS = ['Morning Star', "Sun's Dawn", 'First Seed', "Rain's Hand", 'Second Seed', 'Midyear', "Sun's Height",
          'Last Seed', 'Hearthfire', 'Frostfall', "Sun's Dusk", 'Evening Star']
CRIME = {0x000267E3: 'Eastmarch', 0x000267EA: 'Whiterun', 0x0002816B: 'The Rift', 0x0002816C: 'The Reach',
         0x0002816D: 'Hjaalmarch', 0x0002816E: 'The Pale', 0x0002816F: 'Winterhold', 0x00028170: 'Falkreath',
         0x00029DB0: 'Haafingar', 0x00028848: 'Imperial', 0x00028849: 'Stormcloak', 0x00028713: 'Orcs',
         0x0010B1FC: 'Cidhna Mine'}
# Word wall locations per shout, from UESP Skyrim:Word_Wall (fetched 25 Nov 2026)
WORDWALLS = {"Ancient's Ascent": 'Animal Allegiance', 'Angarvunde': 'Animal Allegiance', "Ysgramor's Tomb": 'Animal Allegiance',
             'Northwind Summit': 'Aura Whisper', 'Valthume': 'Aura Whisper', 'Volunruud': 'Aura Whisper', "Vahlok's Tomb": 'Battle Fury',
             'Ironbind Barrow': 'Become Ethereal', 'Lost Valley Redoubt': 'Become Ethereal', 'Ustengrav': 'Become Ethereal',
             "Saering's Watch": 'Bend Will', 'Benkongerike': 'Cyclone', 'Kolbjorn Barrow': 'Cyclone', 'White Ridge Sanctum': 'Cyclone',
             'Eldersblood Peak': 'Disarm', 'Silverdrift Lair': 'Disarm', 'Snow Veil Sanctum': 'Disarm', 'Dead Crone Rock': 'Dismay',
             'Lost Tongue Overlook': 'Dismay', "Shalidor's Maze": 'Dismay', 'Raven Rock Mine': 'Dragon Aspect', 'Temple of Miraak': 'Dragon Aspect',
             'Arcwind Point': 'Drain Vitality', 'Dimhollow Crypt': 'Drain Vitality', 'Forgotten Vale': 'Drain Vitality',
             'Dragontooth Crater': 'Elemental Fury', 'Shriekwind Bastion': 'Elemental Fury', "Dustman's Cairn": 'Fire Breath',
             'Sunderstone Gorge': 'Fire Breath', 'Throat of the World': 'Fire Breath', 'Bonestrewn Crest': 'Frost Breath',
             'Folgunthur': 'Frost Breath', 'Skyborn Altar': 'Frost Breath', 'Frostmere Crypt': 'Ice Form', 'Mount Anthor': 'Ice Form',
             'Saarthal': 'Ice Form', 'Ragnvald': "Kyne's Peace", "Rannveig's Fast": "Kyne's Peace", 'Shroud Hearth Barrow': "Kyne's Peace",
             'Autumnwatch Tower': 'Marked for Death', 'Forsaken Cave': 'Marked for Death', "Hag's End": 'Slow Time', 'Korvanjund': 'Slow Time',
             'Labyrinthian': 'Slow Time', 'Forelhost': 'Storm Call', 'High Gate Ruins': 'Storm Call', 'Skuldafn': 'Storm Call',
             'Shearpoint': 'Throw Voice', 'Bleak Falls Barrow': 'Unrelenting Force', "Dead Men's Respite": 'Whirlwind Sprint',
             'Volskygge': 'Whirlwind Sprint'}
# Faction names: 0DB1 and 1F259 recalled (PlayerFaction, College of Winterhold), not checked against a source.
FACTIONS = {0x00000DB1: 'PlayerFaction (recalled)', 0x0001F259: 'College of Winterhold (recalled)'}

# vanilla globals (Skyrim.esm): GameYear, GameMonth, GameDay, GameHour, GameDaysPassed
GAME_YEAR, GAME_MONTH, GAME_DAY, GAME_HOUR, GAME_DAYS_PASSED = 0x35, 0x36, 0x37, 0x38, 0x39
# Survival Mode needs; identified from values across saves (inferred)
SURVIVAL_NEEDS = (('fatigue', 0xFE001816), ('hunger', 0xFE00181A), ('cold', 0xFE00181B))
FOLLOWER_QUEST = 0x000750BA       # DialogueFollower
TAMRIEL = 0x0000003C
EXTRA_WORN, EXTRA_WORN_LEFT, EXTRA_OWNERSHIP, EXTRA_MAP_MARKER = 22, 23, 33, 44


# -- helpers ---------------------------------------------------------------------------

def _png(rgba: bytes, w: int, h: int) -> bytes:
    raw = b"".join(b"\0" + rgba[y * w * 4:(y + 1) * w * 4] for y in range(h))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def _contains_form_id(value, form_id: int) -> bool:
    if isinstance(value, dict):
        return any(_contains_form_id(v, form_id) for v in value.values())
    if isinstance(value, list):
        return any(_contains_form_id(v, form_id) for v in value)
    return isinstance(value, int) and not isinstance(value, bool) and value == form_id


def _made_names(potion_tables: dict) -> dict[int, str]:
    """Labels for potions and poisons the player made (forms the save created, FF......), which no
    plugin names: "Player-made potion: " and the effects in stored order. Not the game's own name,
    which UESP says comes from the most valuable effect; the effects' values are not known here."""
    names = {}
    for kind, key in (("potion", "potion_table"), ("poison", "poison_table")):
        for e in potion_tables[key]:
            effects = ", ".join(dict.fromkeys(nm(x["effect_id"]) for x in e["effects"]))
            names[e["ref_id"]] = f"Player-made {kind}: {effects}"
    return names


def _inventory(items: list[dict], made: dict[int, str]) -> list[dict]:
    out = []
    for it in items:
        name = made.get(it["item"]) or nm(it["item"])
        row = {"item": name, "id": hx(it["item"]), "count": it["item_count"]}
        entries = [e for stack in it["extra_datas"] for e in stack]
        if any(e["type"] in (EXTRA_WORN, EXTRA_WORN_LEFT) for e in entries):
            row["worn"] = True
        owners = [e["owner"] for e in entries if e["type"] == EXTRA_OWNERSHIP]
        if owners:
            row["owner"] = hx(owners[0])
            row["owner_name"] = nm(owners[0])
        out.append(row)
    return out


# -- HEURISTIC readings of bodies essdecode keeps as raw bytes ---------------------------

def _active_effects(player_body: bytes, resolve) -> list[dict]:
    """HEURISTIC (old parser): scan the player's ACHR body for records
    03 00 00 00, spell RefID, effect index, uint8, A8, float elapsed, float magnitude,
    float duration, uint32 flags, ..., caster and target RefIDs (40 00 14 = player),
    3 bytes, source item RefID. Flag 0x8000 = inactive (conditions not met)."""
    d = player_body
    out = []
    for p in range(len(d) - 40):
        if d[p:p + 4] == b"\x03\0\0\0" and d[p + 9] == 0xA8:
            _elapsed, mag, _dur, fl = struct.unpack_from("<fffI", d, p + 10)
            q = d.find(b"\x40\x00\x14\x40\x00\x14", p, p + 60)
            src = resolve(d[q + 9] << 16 | d[q + 10] << 8 | d[q + 11]) if q > 0 else 0
            spell = resolve(d[p + 4] << 16 | d[p + 5] << 8 | d[p + 6])
            out.append({"spell": nm(spell), "effect_index": d[p + 7], "magnitude": round(mag, 3),
                        "active": not fl & 0x8000, "flags": "%08X" % fl, "source": nm(src) if src else None})
    return out


def _safe_resolver(resolver):
    def resolve(raw: int) -> int:
        try:
            return resolver.resolve(raw)
        except ValueError:
            return 0
    return resolve


def _crime(cf) -> dict | None:
    """HEURISTIC: FACT body = reactions (CHANGE_FACTION_REACTIONS: vsval n, n x 11 bytes),
    faction flags uint32 (CHANGE_FACTION_FLAGS), then with CHANGE_FACTION_CRIME_COUNTS two
    uint32 counters whose meaning is not confirmed."""
    if cf.form_id not in CRIME or not cf.change_flags & CHANGE_FACTION_CRIME_COUNTS:
        return None
    r = Reader(cf.data)
    try:
        if cf.change_flags & CHANGE_FACTION_REACTIONS:
            r.bytes(11 * r.vsval())
        if cf.change_flags & CHANGE_FACTION_FLAGS:
            r.uint32()
        a, b = r.uint32(), r.uint32()
    except ValueError:
        return None
    return {"hold": CRIME[cf.form_id], "faction": hx(cf.form_id), "counter_a": a, "counter_b": b}


# -- the explorer record -----------------------------------------------------------------

def explorer_record(path: str) -> dict:
    save = read_save(path)
    data = decode(save, types={"ACHR", "QUST", "REFR"})
    h = save.header
    resolve = _safe_resolver(save.resolver)
    gd = {int(k): v.get("decoded") for k, v in data["global_data"].items()}

    header = {"version": h.version, "saveNumber": h.save_number, "name": h.player_name, "level": h.player_level,
              "location": h.player_location, "playtime": h.game_date, "race": h.player_race_editor_id,
              "sex": h.player_sex, "xp": h.player_cur_exp, "xpNeeded": h.player_lvl_up_exp,
              "savedUTC": str(h.saved_at.replace(tzinfo=None)), "screenshot_size": [h.shot_width, h.shot_height]}
    out = {"header": header, "plugins": save.plugins, "light": save.light_plugins}

    out["stats"] = {s["name"]: s["value"] for s in gd[0] if s["value"]}
    # UESP Misc Stats: category 0 General, 1 Quest, 2 Combat, 3 Magic, 4 Crafting, 5 Crime, 6 DLC.
    out["stat_categories"] = {s["name"]: s["category"] for s in gd[0] if s["value"]}

    player = data["player"]["data"]
    inf = player["inferred"]
    out["perks"] = [PERKS.get(p["perk"], nm(p["perk"])) + ("" if p["rank"] == 1 else " r%d" % p["rank"])
                    for p in inf["perks"]]
    out["spells"] = sorted({SPELLS.get(s, nm(s)) for s in inf["spells"]})
    av1 = {e["actor_value"]: e["value"] for e in inf["process_head"]["actor_values_1"]}
    av2 = {e["actor_value"]: e["value"] for e in inf["process_head"]["actor_values_2"]}
    base = {e["actor_value"]: e["value"] for e in inf["base_actor_values"]}
    out["skills"] = [dict(zip(SKILLS, (round(av[i]) for i in SKILL_AVS))) for av in (av1, av2)]
    out["attributes"] = {"current": {ATTRIBUTE_AVS[i]: round(av1[i], 2) for i in (24, 25, 26)},
                         "maximum": {ATTRIBUTE_AVS[i]: round(av2[i], 2) for i in (24, 25, 26)},
                         "base": {n: round(base[i], 2) for i, n in ATTRIBUTE_AVS.items() if i in base}}
    out["skills_base"] = dict(zip(SKILLS, (round(base[i]) for i in SKILL_AVS)))

    by_type = {}
    for cf in save.change_forms:
        by_type.setdefault(CHANGE_FORM_TYPES[cf.type_code], []).append(cf)
    player_cf = save.change_form(0x14, 1)
    out["active_effects"] = _active_effects(player_cf.data, resolve)

    gvars = {g["form_id"]: g["value"] for g in gd[3]}
    out["survival_needs_inferred"] = {k: round(gvars[i], 2) for k, i in SURVIVAL_NEEDS if i in gvars}
    out["favourites"] = [SPELLS.get(f, nm(f)) for f in gd[109]["favorited_magics"]]

    made_names = _made_names(gd[4])
    out["inventory"] = _inventory(player.get("inventory", []), made_names)
    followers = {}
    for cf in data["change_forms"]:
        if cf["type"] == "ACHR" and "data" in cf and _contains_form_id(cf["data"].get("extra_data", []), FOLLOWER_QUEST):
            inventory = cf["data"].get("inventory")
            followers[hx(cf["form_id"])] = None if inventory is None else _inventory(inventory, made_names)
    out["follower_quest_actors"] = followers

    made = {}
    for kind, key in (("weaponEnch", "weapon_ench_table"), ("armourEnch", "armour_ench_table"),
                      ("potion", "potion_table"), ("poison", "poison_table")):
        lst = [{"id": hx(e["ref_id"]),
                "effects": ["%s mag %g dur %ds" % (nm(x["effect_id"]), x["info"]["magnitude"], x["info"]["duration"])
                            for x in e["effects"]]} for e in gd[4][key]]
        if lst:
            made[kind] = lst
    out["player_made"] = made

    # screenshot as PNG, alpha forced opaque
    w, hgt = h.shot_width, h.shot_height
    if w and hgt and len(save.screenshot_rgba) == w * hgt * 4:
        rgba = bytearray(save.screenshot_rgba)
        rgba[3::4] = b"\xff" * (w * hgt)
        header["screenshot_png_b64"] = base64.b64encode(_png(bytes(rgba), w, hgt)).decode()

    loc = gd[1]
    ws, cell = loc["world_space1"], loc["world_space2"]
    out["position"] = {"worldspace": hx(ws), "worldspace_name": nm(ws), "cell": hx(cell), "outdoors": cell == ws,
                       "cell_xy": [loc["coor_x"], loc["coor_y"]],
                       "xyz": [round(loc["pos_x"]), round(loc["pos_y"]), round(loc["pos_z"])]}
    if GAME_YEAR in gvars:
        hr = gvars.get(GAME_HOUR, 0)
        mo = int(gvars.get(GAME_MONTH, 0))
        out["game_time"] = {"year": "4E %d" % gvars[GAME_YEAR], "month": MONTHS[mo] if 0 <= mo < 12 else mo,
                            "day": int(gvars.get(GAME_DAY, 0)),
                            "time": "%02d:%02d" % (int(hr), int(round((hr % 1) * 60)) % 60),
                            "days_passed": round(gvars.get(GAME_DAYS_PASSED, 0), 2)}

    out["crime_inferred"] = [c for c in (_crime(cf) for cf in by_type.get("FACT", [])) if c]

    ing = []
    for cf in by_type.get("INGR", []):
        # HEURISTIC: with CHANGE_INGREDIENT_USE the body starts with a uint32 bitmask of
        # known effects (bit 0 = first effect)
        if cf.change_flags & CHANGE_INGREDIENT_USE and len(cf.data) >= 4:
            m = struct.unpack_from("<I", cf.data, 0)[0]
            ing.append({"id": hx(cf.form_id), "name": nm(cf.form_id), "mask": m,
                        "effects": [{"name": "effect %d" % (k + 1), "known": bool(m >> k & 1)}
                                    for k in range(4)]})
    out["ingredients_known"] = sorted(ing, key=lambda x: x["name"])

    out["books_read"] = sorted(({"id": hx(cf.form_id), "name": nm(cf.form_id),
                                 "skill_book": bool(cf.change_flags & CHANGE_BOOK_TEACHES)}
                                for cf in by_type.get("BOOK", []) if cf.change_flags & CHANGE_BOOK_READ),
                               key=lambda x: x["name"])
    cleared = sorted(nm(cf.form_id) for cf in by_type.get("LCTN", []) if cf.change_flags & CHANGE_LOCATION_CLEARED)
    out["locations_cleared"] = cleared
    # The same locations' form IDs, in the same order (by name, then form ID), so a viewer can find each one's map marker.
    out["locations_cleared_ids"] = [hx(cf.form_id) for cf in sorted(
        (cf for cf in by_type.get("LCTN", []) if cf.change_flags & CHANGE_LOCATION_CLEARED),
        key=lambda cf: (nm(cf.form_id), cf.form_id))]
    out["word_walls_inferred"] = [{"location": loc_, "shout": WORDWALLS[loc_]} for loc_ in cleared if loc_ in WORDWALLS]
    # HEURISTIC: WOOP bodies; byte 2 non-zero read as "unlocked"
    out["words_of_power"] = [{"id": hx(cf.form_id), "name": nm(cf.form_id),
                              "unlocked_inferred": len(cf.data) > 2 and cf.data[2] != 0}
                             for cf in by_type.get("WOOP", [])]

    quests = []
    for cf in data["change_forms"]:
        if cf["type"] != "QUST" or not cf["change_flags"] & CHANGE_QUEST_FLAGS or "data" not in cf:
            continue
        q = cf["data"]
        qf = q["quest_flags"]
        stages = q.get("quest_stages", [])
        done = sorted(s["stage"] for s in stages if s["stage_status_bool"] & 1)
        # quest flag bits (CommonLibSSE naming, recalled, not checked): 0x1 enabled,
        # 0x2 completed, 0x40 failed
        state = "completed" if qf & 2 else "failed" if qf & 0x40 else "running" if qf & 1 else "stopped"
        # INFERRED: each stored objective pair is (objective index, state); the index matches the
        # quest's QOBJ numbers and the state takes values 1-4 in the test saves.
        objectives = [{"index": o["unk"], "state": o["unk2"]} for o in q.get("quest_objectives", [])]
        quests.append({"id": hx(cf["form_id"]), "name": nm(cf["form_id"]), "flags": "%04X" % qf, "state": state,
                       "stages_done": done, "stage_max": max(done) if done else None, "stages_known": len(stages),
                       "objectives_inferred": objectives})
    out["quests"] = sorted(quests, key=lambda q: q["name"])

    out["enchantments_known_inferred"] = sorted({nm(cf.form_id) for cf in by_type.get("ENCH", [])})
    out["factions_inferred"] = [{"id": hx(f["faction_id"]), "name": FACTIONS.get(f["faction_id"], nm(f["faction_id"])),
                                 "rank": f["rank"]}
                                for f in (data["player_base"] or {}).get("data", {}).get("factions", [])]

    markers = []
    for cf in data["change_forms"]:
        if cf["type"] != "REFR" or "data" not in cf:
            continue
        mm = [e for e in cf["data"].get("extra_data", []) if e["type"] == EXTRA_MAP_MARKER]
        if not mm:
            continue
        e = {"id": hx(cf["form_id"]), "name": nm(cf["form_id"]), "flag": mm[0]["unk"]}
        init = cf["data"]["initial"]
        if init.get("cell") == TAMRIEL:
            e["pos"] = [round(v) for v in init["pos"]]
        markers.append(e)
    out["map_markers_inferred"] = markers
    st = out["stats"]
    out["dragon_souls_unspent_derived"] = st.get("Dragon Souls Collected", 0) - st.get("Words Of Power Unlocked", 0)
    return out


if __name__ == "__main__":
    print(json.dumps(explorer_record(sys.argv[1]), indent=1))
