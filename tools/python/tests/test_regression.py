"""Regression checks: essdecode against the older heuristic parser (skyrim_save_parser.py).

The saves come from testdata/saves/ (see savefiles.py), or from ESS_SAVES if it is set:
    ESS_SAVES=/path/to/saves python3 -I -m pytest tools/tests
If no save is found, test_real_saves_are_present fails: these are the only tests that
check the decoder against bytes the game wrote, so they must not be skipped quietly.

Where the two disagree, the new decoder's structural reading should win; a failure here
means one of them is wrong and needs looking at, not that the old output is the truth.
Once a difference has been looked at and the new reading confirmed, record it in
KNOWN_DIFFERENCES (test name -> reason) so the test is marked xfail with that reason
instead of being edited to agree.

The comparison tests can only catch errors the two parsers do not share. The tests at
the end check the new decoder against the files themselves instead: every documented
change form body must be consumed exactly, and corrupted bodies must fail with
DecodeError only.
"""

import contextlib
import random
from pathlib import Path
from typing import Any, TypeAlias

import pytest
from savefiles import SAVES, SAVES_DIR

import skyrim_save_parser as old
from essdecode import DecodeError, decode, decode_change_form, read_save
from essdecode.flags import (
    CHANGE_FORM_FLAGS,
    CHANGE_FORM_TYPES,
    CHANGE_QUEST_SCRIPT_DELAY,
)
from essdecode.savefile import ChangeForm, SaveFile
from essdecode.spec import Context

# (old parser's dict, new decoder's output). The old parser is untyped; the new output is
# walked as plain JSON-like data here, so it is typed loosely too.
Pair: TypeAlias = tuple[Any, dict[str, Any]]


SKILL_AVS = range(6, 24)

# test function name -> why the old parser is wrong there (see the module docstring).
KNOWN_DIFFERENCES: dict[str, str] = {}


def test_real_saves_are_present() -> None:
    assert SAVES, f"no .ess files in {SAVES_DIR}: put one there or set ESS_SAVES"


@pytest.fixture(autouse=True)
def _known_difference(request: pytest.FixtureRequest) -> None:
    reason = KNOWN_DIFFERENCES.get(request.function.__name__)
    if reason:
        request.applymarker(pytest.mark.xfail(reason=reason, strict=True))


@pytest.fixture(scope="module", params=SAVES, ids=lambda p: Path(p).name)
def save(request: pytest.FixtureRequest) -> SaveFile:
    return read_save(request.param)


@pytest.fixture(scope="module", params=SAVES, ids=lambda p: Path(p).name)
def pair(request: pytest.FixtureRequest) -> Pair:
    return old.parse(request.param), decode(read_save(request.param), types={"ACHR", "QUST"})


def by_av(entries: Any) -> dict[int, float]:
    return {e["actor_value"]: e["value"] for e in entries}


def test_header(pair: Pair) -> None:
    o, n = pair
    h = n["header"]
    assert (h["player_name"], h["player_level"], h["player_location"], h["game_date"]) == (
        o["header"]["name"],
        o["header"]["level"],
        o["header"]["location"],
        o["header"]["playtime"],
    )
    assert (h["player_cur_exp"], h["player_lvl_up_exp"]) == (
        o["header"]["xp"],
        o["header"]["xpNeeded"],
    )


def test_misc_stats(pair: Pair) -> None:
    o, n = pair
    assert {s["name"]: s["value"] for s in n["global_data"]["0"]["decoded"] if s["value"]} == o[
        "stats"
    ]


def test_perks_in_order(pair: Pair) -> None:
    o, n = pair
    if "perks" not in o:
        pytest.skip("old parser found no perk list (its search needs the Mage Stone perk)")
    perks = n["player"]["data"]["inferred"]["perks"]
    assert [
        old.PERKS.get(p["perk"], "{:08X}".format(p["perk"]))
        + ("" if p["rank"] == 1 else f" r{p['rank']}")
        for p in perks
    ] == o["perks"]


def test_added_spells(pair: Pair) -> None:
    o, n = pair
    if "spells" not in o:
        pytest.skip("old parser found no spell list (its search needs Sparks and the Mage Stone)")
    spells = n["player"]["data"]["inferred"]["spells"]
    assert sorted({old.SPELLS.get(s, f"{s:08X}") for s in spells}) == o["spells"]


def test_skills_and_attributes(pair: Pair) -> None:
    o, n = pair
    inf = n["player"]["data"]["inferred"]
    av1 = by_av(inf["process_head"]["actor_values_1"])
    av2 = by_av(inf["process_head"]["actor_values_2"])
    base = by_av(inf["base_actor_values"])
    assert [round(av1[i]) for i in SKILL_AVS] == list(o["skills"][0].values())
    assert [round(av2[i]) for i in SKILL_AVS] == list(o["skills"][1].values())
    assert [round(base[i]) for i in SKILL_AVS] == list(o["skills_base"].values())
    names = {24: "Health", 25: "Magicka", 26: "Stamina"}
    assert {names[i]: round(av1[i], 2) for i in names} == o["attributes"]["current"]
    assert {names[i]: round(av2[i], 2) for i in names} == o["attributes"]["maximum"]
    base_names = {
        24: "Health",
        25: "Magicka",
        26: "Stamina",
        27: "HealRate",
        28: "MagickaRate",
        29: "StaminaRate",
        32: "CarryWeight",
    }
    assert {name: round(base[i], 2) for i, name in base_names.items() if i in base} == o[
        "attributes"
    ]["base"]


def test_favourites(pair: Pair) -> None:
    o, n = pair
    fav = n["global_data"]["109"]["decoded"]["favorited_magics"]
    assert [old.SPELLS.get(f, f"{f:08X}") for f in fav] == o["favourites"]


def test_player_inventory(pair: Pair) -> None:
    o, n = pair
    inv = n["player"]["data"]["inventory"]
    assert [("{:08X}".format(i["item"]), i["item_count"]) for i in inv] == [
        (r["id"], r["count"]) for r in o["inventory"]
    ]
    worn = [
        "{:08X}".format(i["item"])
        for i in inv
        if any(e["type"] in (22, 23) for stack in i["extra_datas"] for e in stack)
    ]
    assert worn == [r["id"] for r in o["inventory"] if r.get("worn")]


def test_follower_inventories(pair: Pair) -> None:
    o, n = pair
    actors = {
        "{:08X}".format(cf["form_id"]): cf for cf in n["change_forms"] if cf["type"] == "ACHR"
    }
    for ref, old_inv in o["follower_quest_actors"].items():
        if old_inv is None:
            continue
        inv = actors[ref]["data"]["inventory"]
        assert [("{:08X}".format(i["item"]), i["item_count"]) for i in inv] == [
            (r["id"], r["count"]) for r in old_inv
        ]


def test_player_location(pair: Pair) -> None:
    o, n = pair
    loc = n["global_data"]["1"]["decoded"]
    assert "{:08X}".format(loc["world_space1"]) == o["position"]["worldspace"]
    assert [loc["coor_x"], loc["coor_y"]] == o["position"]["cell_xy"]
    assert [round(loc["pos_x"]), round(loc["pos_y"]), round(loc["pos_z"])] == o["position"]["xyz"]


def test_player_factions(pair: Pair) -> None:
    o, n = pair
    facs = n["player_base"]["data"]["factions"]
    assert [("{:08X}".format(f["faction_id"]), f["rank"]) for f in facs] == [
        (f["id"], f["rank"]) for f in o["factions_inferred"]
    ]


def test_player_made_potions(pair: Pair) -> None:
    o, n = pair
    made = n["global_data"]["4"]["decoded"]
    for new_key, old_key in (("potion_table", "potion"), ("poison_table", "poison")):
        assert ["{:08X}".format(e["ref_id"]) for e in made[new_key]] == [
            e["id"] for e in o["player_made"].get(old_key, [])
        ]


def test_quest_stages(pair: Pair) -> None:
    """Quest flags and completed stages match the old parser, where it could read them.

    The old parser reads a QUST body as uint16 flags, vsval count, (uint16, uint8)[count],
    i.e. it assumes no CHANGE_FORM_FLAGS or CHANGE_QUEST_SCRIPT_DELAY part. Compare only
    the quests where that assumption holds.
    """
    o, n = pair
    old_q = {q["id"]: q for q in o["quests"]}
    compared = 0
    for cf in n["change_forms"]:
        d = cf.get("data", {})
        if (
            cf["type"] != "QUST"
            or "quest_stages" not in d
            or "{:08X}".format(cf["form_id"]) not in old_q
        ):
            continue
        if cf["change_flags"] & (CHANGE_FORM_FLAGS | CHANGE_QUEST_SCRIPT_DELAY):
            continue
        q = old_q["{:08X}".format(cf["form_id"])]
        assert q["flags"] == "{:04X}".format(d["quest_flags"])
        assert q["stages_done"] == sorted(
            s["stage"] for s in d["quest_stages"] if s["stage_status_bool"] & 1
        )
        compared += 1
    assert compared > 50


# -- checks against the file itself ---------------------------------------------------

STRICT_TYPES = ("REFR", "NPC_", "FLST", "QUST")


def test_documented_bodies_are_consumed_exactly(save: SaveFile) -> None:
    """Every documented body decodes to its last byte.

    Every REFR, NPC_, FLST and QUST body decodes strictly, and every ACHR's documented
    part decodes, except the actors carrying undocumented PackageData.
    """
    ctx = Context(save.resolver)
    failures = []
    for cf in save.change_forms:
        sig = CHANGE_FORM_TYPES[cf.type_code]
        if sig not in (*STRICT_TYPES, "ACHR"):
            continue
        try:
            decode_change_form(cf, ctx, strict=True)
        except DecodeError as e:
            if not (sig == "ACHR" and "PackageData" in str(e)):
                failures.append(f"{sig} {cf.form_id:08X}: {e}")
    assert failures == []


def test_corrupted_bodies_raise_only_decode_error(save: SaveFile) -> None:
    """Corrupted real change forms fail with DecodeError and nothing else.

    Flip bytes and change flags in 500 real change forms; anything but DecodeError
    (IndexError, ValueError, struct.error, ...) is a bug in the bounds checking.
    """
    ctx = Context(save.resolver)
    rnd = random.Random(1)
    forms = [
        cf for cf in save.change_forms if CHANGE_FORM_TYPES[cf.type_code] in (*STRICT_TYPES, "ACHR")
    ]
    for _ in range(500):
        cf = rnd.choice(forms)
        data = bytearray(cf.data)
        for _ in range(rnd.randint(1, 4)):
            if data:
                data[rnd.randrange(len(data))] = rnd.randrange(256)
        flags = (
            cf.change_flags ^ (1 << rnd.randrange(32)) if rnd.random() < 0.3 else cf.change_flags
        )
        bad = ChangeForm(
            cf.form_id, cf.ref_id, flags, cf.type_code, cf.version, bytes(data), compressed=False
        )
        with contextlib.suppress(DecodeError):
            decode_change_form(bad, ctx)
