"""Mutation testing: plant errors in essdecode and check that the test suite notices.

Not a gate and not for CI: run it now and then to judge whether the tests enforce the
format, or merely execute the code. Coverage says a line ran; a surviving mutant says a
line could be wrong without any test failing.

    python3 tools/python/mutation.py                  the curated mutants below (a few minutes)
    python3 tools/python/mutation.py --only NAME ...  just those
    python3 tools/python/mutation.py --list           list the curated mutants
    python3 tools/python/mutation.py --mutmut         every mutant mutmut generates (~1,800;
                                               about 10-20 minutes with the real-save tests)
    python3 tools/python/check.py --mutation          the gates, then the curated mutants

Options:
    --jobs N               parallel runs (default: CPU count)
    --without-old-parser   leave out the tests marked old_parser (comparisons with the old
                           heuristic parser). A mutant those alone catch is caught only
                           because the old parser disagrees, not by an independent oracle.
                           This is the stricter, more useful reading.

Curated mutants each break one fact about the save format that UESP states (a field
width, a part's position, a flag value, a signedness, a sentinel). A curated mutant that
SURVIVES means no test enforces that fact; add a test typed from UESP, as in
tests/test_uesp_spec.py. A curated mutant whose text is no longer found in the source is
reported as STALE: update it to the current code.

mutmut mutants are mechanical (operators, constants, strings). Many survivors are
harmless: error-message text, `<` vs `<=` where both are right, a constant that only
appears in a log line. Read them with `mutmut show <name>` in the printed work directory,
and look for survivors in layout tables and decoders first.

Everything runs on a copy in a temporary directory; the project folder is not modified.
Needs: pip install pytest hypothesis (and mutmut for --mutmut).
"""

from __future__ import annotations

import argparse
import os
import queue
import shutil
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import NamedTuple

TOOLS = Path(__file__).resolve().parent
# What a test run needs: the package, the tests (saves via ESS_SAVES), the old parser and
# explorer_data.py (imported by the regression tests).
COPY = [
    "essdecode",
    "tests",
    "pyproject.toml",
    "skyrim_save_parser.py",
    "explorer_data.py",
]
IGNORE = shutil.ignore_patterns("__pycache__", ".hypothesis", ".pytest_cache", "mutants")


class Mutant(NamedTuple):
    """One planted error: replace `old` (which must occur once) with `new` in `file`."""

    name: str
    file: str  # under essdecode/
    old: str
    new: str
    fact: str  # the UESP fact it breaks


# fmt: off
MUTANTS: list[Mutant] = [
    # -- NPC_ change form
    Mutant("npc_swap_aidata_fullname", "npc.py",
           '    (CHANGE_ACTOR_BASE_AIDATA, [("aidt", Bytes(20))]),\n'
           '    (CHANGE_ACTOR_BASE_FULLNAME, [("name", "wstring")]),\n',
           '    (CHANGE_ACTOR_BASE_FULLNAME, [("name", "wstring")]),\n'
           '    (CHANGE_ACTOR_BASE_AIDATA, [("aidt", Bytes(20))]),\n',
           "NPC_ part order: AIDT before actor name"),
    Mutant("npc_acbs_24_to_20", "npc.py", "Bytes(24)", "Bytes(20)", "ACBS is 24 bytes"),
    Mutant("npc_dnam_52_to_48", "npc.py", "Bytes(52)", "Bytes(48)", "DNAM is 52 bytes"),
    Mutant("npc_gender_u8_to_u16", "npc.py", '("gender", "uint8")', '("gender", "uint16")',
           "gender is uint8"),
    Mutant("npc_race_drop_old_race", "npc.py", '[("race", "refid"), ("old_race", "refid")]',
           '[("race", "refid")]', "race part is two refIDs"),
    Mutant("npc_faction_rank_i8_to_u8", "npc.py", '("rank", "int8")', '("rank", "uint8")',
           "faction rank is sint8"),
    Mutant("npc_flag_value_skills", "flags.py",
           "CHANGE_NPC_SKILLS = 0x00000200", "CHANGE_NPC_SKILLS = 0x00000100",
           "CHANGE_NPC_SKILLS is 0x200"),
    Mutant("npc_face_skin_tone_3", "npc.py", 'face["skin_tone"] = r.bytes(4)',
           'face["skin_tone"] = r.bytes(3)', "skin tone is uint8[4]"),
    Mutant("npc_face_presets_uint32", "npc.py", "[r.int32() for _ in range(n)]",
           "[r.uint32() for _ in range(n)]", "face part presets are sint32"),
    # -- QUST change form
    Mutant("qust_drop_script_delay", "changeforms.py",
           '    (CHANGE_QUEST_SCRIPT_DELAY, [("script_delay", "float32")]),\n', "",
           "script delay float is present with CHANGE_QUEST_SCRIPT_DELAY"),
    Mutant("qust_objectives_u16", "changeforms.py",
           '[("unk", "uint32"), ("unk2", "uint32")]', '[("unk", "uint32"), ("unk2", "uint16")]',
           "quest objective is two uint32"),
    Mutant("qust_stage_int16_to_uint16", "changeforms.py", '("stage", "int16")',
           '("stage", "uint16")', "quest stage is sint16"),
    Mutant("qust_stages_flag_value", "flags.py", "CHANGE_QUEST_STAGES = 0x80000000",
           "CHANGE_QUEST_STAGES = 0x01000000", "CHANGE_QUEST_STAGES is 0x80000000"),
    Mutant("qust_already_run_u8_to_u16", "changeforms.py",
           '(CHANGE_QUEST_ALREADY_RUN, [("unk", "uint8")])',
           '(CHANGE_QUEST_ALREADY_RUN, [("unk", "uint16")])', "already-run part is uint8"),
    Mutant("qust_rundata_item_refs_5_to_4", "changeforms.py", "range(1 if flag == 0 else 5)",
           "range(1 if flag == 0 else 4)", "QuestRunDataItem has 5 refIDs when flag != 0"),
    # -- REFR / ACHR and initial data
    Mutant("initial_type_drop_cell_changed", "changeforms.py",
           "(CHANGE_REFR_PROMOTED | CHANGE_REFR_CELL_CHANGED)", "CHANGE_REFR_PROMOTED",
           "CELL_CHANGED gives initial type 6"),
    Mutant("initial4_swap_cell_pos", "changeforms.py",
           'INITIAL_TYPE_MOVED: [("cell", "refid"), ("pos", Float32s(3)), ("rot", Float32s(3))]',
           'INITIAL_TYPE_MOVED: [("pos", Float32s(3)), ("cell", "refid"), ("rot", Float32s(3))]',
           "initial type 4 starts with the cell refID"),
    Mutant("refr_swap_scale_baseobject", "changeforms.py",
           '        (CHANGE_REFR_BASEOBJECT, [("base_object", "refid")]),\n'
           '        (CHANGE_REFR_SCALE, [("scale", "float32")]),\n',
           '        (CHANGE_REFR_SCALE, [("scale", "float32")]),\n'
           '        (CHANGE_REFR_BASEOBJECT, [("base_object", "refid")]),\n',
           "REFR part order: base object before scale"),
    Mutant("refr_extra_drop_game_only", "changeforms.py",
           "    | CHANGE_REFR_EXTRA_GAME_ONLY\n    | CHANGE_OBJECT_EXTRA_AMMO",
           "    | CHANGE_OBJECT_EXTRA_AMMO", "EXTRA_GAME_ONLY brings REFR extra data"),
    Mutant("achr_extra_drop_leveled", "changeforms.py",
           "    | CHANGE_REFR_EXTRA_GAME_ONLY\n    | CHANGE_ACTOR_LEVELED_ACTOR\n",
           "    | CHANGE_REFR_EXTRA_GAME_ONLY\n",
           "LEVELED_ACTOR brings ACHR extra data (ReSaver; confirmed on real saves)"),
    Mutant("achr_unknown_data_4_to_3", "changeforms.py", 'out["unknown_data"] = r.bytes(4)',
           'out["unknown_data"] = r.bytes(3)', "ACHR unknownData is uint8[4]"),
    Mutant("inventory_count_unsigned", "changeforms.py", "count = r.int32()",
           "count = r.uint32()", "inventory item count is sint32"),
    Mutant("havok_after_other_parts", "changeforms.py",
           "REFR_PARTS: FlaggedParts = _HAVOK + _reference_parts(REFR_EXTRA_FLAGS)",
           "REFR_PARTS: FlaggedParts = _reference_parts(REFR_EXTRA_FLAGS) + _HAVOK",
           "REFR Havok data comes right after the initial data"),
    Mutant("explosion_refs_3", "changeforms.py", '("refs", Array(4, "refid")),\n    ("unk6"',
           '("refs", Array(3, "refid")),\n    ("unk6"', "Explosion has refID[4]"),
    # -- file structure
    Mutant("cf_length_widths_swapped", "savefile.py", "(r.uint8, r.uint16, r.uint32, None)",
           "(r.uint16, r.uint8, r.uint32, None)", "length width codes 0 = uint8, 1 = uint16"),
    Mutant("cf_type_mask_5_bits", "savefile.py", "_TYPE_CODE_MASK = 0x3F",
           "_TYPE_CODE_MASK = 0x1F", "change form type is the lower 6 bits"),
    Mutant("types_swap_book_cont", "flags.py", '    "BOOK",\n    "CONT",\n',
           '    "CONT",\n    "BOOK",\n', "type 13 is BOOK, 14 is CONT"),
    Mutant("header_swap_exp_fields", "savefile.py",
           "player_cur_exp=r.float32(),\n        player_lvl_up_exp=r.float32(),",
           "player_lvl_up_exp=r.float32(),\n        player_cur_exp=r.float32(),",
           "header: playerCurExp before playerLvlUpExp"),
    Mutant("header_swap_location_gamedate", "savefile.py",
           "player_location=r.wstring(),\n        game_date=r.wstring(),",
           "game_date=r.wstring(),\n        player_location=r.wstring(),",
           "header: playerLocation before gameDate"),
    Mutant("light_plugin_threshold_79", "savefile.py", "FORM_VERSION_LIGHT_PLUGINS = 78",
           "FORM_VERSION_LIGHT_PLUGINS = 79", "light plugin info from formVersion 78"),
    Mutant("light_plugin_count_u8", "savefile.py", "[b.wstring() for _ in range(b.uint16())]",
           "[b.wstring() for _ in range(b.uint8())]", "light plugin count is uint16"),
    Mutant("table3_no_plus_one", "savefile.py", "flt.global_data_table3_count + 1,",
           "flt.global_data_table3_count,", "globalDataTable3 count is one short"),
    Mutant("visited_array_skipped", "savefile.py",
           'visited = [b.uint32() for _ in range(b.count(b.uint32(), 4, '
           '"visitedWorldspaceArray"))]',
           "visited = []", "visitedWorldspaceArray follows formIDArray"),
    Mutant("zlib_drop_length_check", "savefile.py", "if len(out) != expected_size:",
           "if False:", "inflated change form must be exactly length2 bytes"),
    # -- primitives
    Mutant("refid_created_base_fe", "refid.py", "CREATED_FORM_ID_BASE = 0xFF000000",
           "CREATED_FORM_ID_BASE = 0xFE000000", "created refID -> FF000000 | value"),
    Mutant("refid_array_index_off_by_one", "refid.py", "return self.form_id_array[value - 1]",
           "return self.form_id_array[min(value, len(self.form_id_array) - 1)]",
           "type 0 refID value n -> formIDArray[n - 1]"),
    Mutant("vsval_3byte_drops_top_byte", "reader.py",
           "return (b0 | b1 << 8 | self.uint8() << 16) >> 2",
           "return (b0 | b1 << 8) >> 2 if self.uint8() is not None else 0",
           "3-byte vsval uses all 3 bytes"),
    Mutant("wstring_utf8", "reader.py", '.decode("cp1252", "replace")',
           '.decode("utf-8", "replace")', "wstring is Windows-1252"),
    # -- extra data
    Mutant("extra24_pos_2_floats", "extradata.py",
           '24: ("PackageStartLocation", [("unk", R), ("pos", Float32s(3)), ("unk1", F)])',
           '24: ("PackageStartLocation", [("unk", R), ("pos", Float32s(2)), ("unk1", F)])',
           "PackageStartLocation pos is float[3]"),
    Mutant("extra42_lock_unks_3", "extradata.py", '("unks", Bytes(2)), ("unk_id", R)',
           '("unks", Bytes(3)), ("unk_id", R)', "Lock starts with uint8[2]"),
    Mutant("extra36_count_u32", "extradata.py", '36: ("Count", [("count", U16)])',
           '36: ("Count", [("count", U32)])', "Count is uint16"),
    Mutant("extra33_ownership_u32", "extradata.py", '33: ("Ownership", [("owner", R)])',
           '33: ("Ownership", [("owner", U32)])', "Ownership is a refID"),
    Mutant("extra153_drop_null_ref_check", "extradata.py",
           "if unk == _TEXT_DISPLAY_HAS_TEXT and not ref1 and not ref2:",
           "if unk == _TEXT_DISPLAY_HAS_TEXT:", "TextDisplayData text needs null refs"),
    Mutant("extra152_sentinel", "extradata.py", "_NO_ARROW_DATA = 0xFFFF",
           "_NO_ARROW_DATA = 0xFFFE", "AttachedArrows3D stops after 0xFFFF"),
    Mutant("extra108_sentinel", "extradata.py", "_PACKAGE_DATA_NONE = 0xFF",
           "_PACKAGE_DATA_NONE = 0x00", "PackageData -1 means no data"),
    # -- global data
    Mutant("gd5_drop_unknown2", "globaldata.py",
           '    ("unknown1", "float32"),\n    ("unknown2", "float32"),\n',
           '    ("unknown1", "float32"),\n', "Effects ends with two floats"),
    Mutant("gd4_swap_duration_area", "globaldata.py",
           '("duration", "uint32"), ("area", "uint32")',
           '("area", "uint32"), ("duration", "uint32")', "enchantment info: duration, area"),
    Mutant("gd3_value_u32", "globaldata.py", '{"form_id": ctx.refid(r), "value": r.float32()}',
           '{"form_id": ctx.refid(r), "value": r.uint32()}', "global variable value is float"),
    Mutant("gd0_value_unsigned", "globaldata.py", '"value": r.int32()}', '"value": r.uint32()}',
           "misc stat value is int32"),
]
# fmt: on


def _copy_tools(dest: Path) -> None:
    for name in COPY:
        src = TOOLS / name
        if src.is_dir():
            shutil.copytree(src, dest / name, ignore=IGNORE)
        else:
            shutil.copy2(src, dest / name)


def _pytest_env() -> dict[str, str]:
    # The copied tests cannot find the repository's testdata/saves by relative path.
    saves = os.environ.get("ESS_SAVES", str(TOOLS.parents[1] / "testdata" / "saves"))
    return {**os.environ, "PYTHONDONTWRITEBYTECODE": "1", "ESS_SAVES": saves}


def _first_failure(stdout: str) -> str:
    for line in stdout.splitlines():
        if line.startswith(("FAILED ", "ERROR ")):
            test = line.split(" ", 1)[1].split(" - ", 1)[0]
            return test.split("[", 1)[0].removeprefix("tests/")
    return "(failed; see pytest output)"


def run_mutant(
    m: Mutant, work: Path, env: dict[str, str], pytest_args: list[str]
) -> tuple[str, str]:
    """Apply `m` in the copy at `work`, run the tests, restore the file; return (status, by)."""
    path = (work / "essdecode" / m.file).resolve()
    original = path.read_text(encoding="utf-8")
    if original.count(m.old) != 1:
        return "STALE", f"pattern found {original.count(m.old)} times in {m.file}"
    path.write_text(original.replace(m.old, m.new), encoding="utf-8")
    try:
        cmd = [sys.executable, "-m", "pytest", "-x", "-q", "-p", "no:cacheprovider"]
        cmd += ["-o", "addopts=", *pytest_args, "tests"]
        res = subprocess.run(cmd, cwd=work, env=env, capture_output=True, text=True, check=False)
    finally:
        path.write_text(original, encoding="utf-8")
    if res.returncode == 0:
        return "SURVIVED", ""
    return "KILLED", _first_failure(res.stdout)


def run_curated(mutants: list[Mutant], jobs: int, *, without_old_parser: bool) -> int:
    """Run `mutants` on `jobs` private copies; print a table; return the exit status."""
    pytest_args = ["-m", "not old_parser"] if without_old_parser else []
    with tempfile.TemporaryDirectory(prefix="essdecode-mutation-") as tmp:
        root = Path(tmp)
        env = _pytest_env()
        copies: queue.Queue[Path] = queue.Queue()
        for i in range(max(1, min(jobs, len(mutants)))):
            work = root / f"w{i}"
            work.mkdir()
            _copy_tools(work)
            copies.put(work)

        def job(m: Mutant) -> tuple[Mutant, str, str]:
            work = copies.get()
            try:
                return (m, *run_mutant(m, work, env, pytest_args))
            finally:
                copies.put(work)

        with ThreadPoolExecutor(max_workers=copies.qsize()) as pool:
            results = list(pool.map(job, mutants))

    width = max(len(m.name) for m in mutants)
    for m, status, by in results:
        detail = by if status != "SURVIVED" else m.fact
        print(f"{m.name:<{width}}  {status:<8}  {detail}")
    counts = {s: sum(1 for _, st, _ in results if st == s) for s in ("KILLED", "SURVIVED", "STALE")}
    print(
        f"\n{counts['KILLED']} killed, {counts['SURVIVED']} survived, "
        f"{counts['STALE']} stale, of {len(results)} curated mutants."
    )
    if counts["SURVIVED"]:
        print("A survivor is a stated fact that no test enforces (see the module docstring).")
    return 2 if counts["STALE"] else 0


def run_mutmut(jobs: int) -> int:
    """Run mutmut on a copy of the tools (config: [tool.mutmut] in pyproject.toml)."""
    if shutil.which("mutmut") is None and not _has_module("mutmut"):
        print("mutmut is not installed: pip install mutmut", file=sys.stderr)
        return 1
    work = Path(tempfile.mkdtemp(prefix="essdecode-mutmut-"))
    _copy_tools(work)
    env = _pytest_env()
    mutmut = [sys.executable, "-m", "mutmut"]
    subprocess.run([*mutmut, "run", "--max-children", str(jobs)], cwd=work, env=env, check=False)
    res = subprocess.run(
        [*mutmut, "results"], cwd=work, env=env, capture_output=True, text=True, check=False
    )
    survivors = [ln.split(":")[0].strip() for ln in res.stdout.splitlines() if "survived" in ln]
    (work / "survivors.txt").write_text("\n".join(survivors) + "\n", encoding="utf-8")
    print(f"\n{len(survivors)} surviving mutmut mutants, listed in {work / 'survivors.txt'}")
    print(f"Inspect one with:  cd {work} && python3 -m mutmut show <name>")
    print(f"Delete {work} when done.")
    return 0


def _has_module(name: str) -> bool:
    import importlib.util  # noqa: PLC0415 - only needed for this check

    return importlib.util.find_spec(name) is not None


def main(argv: list[str]) -> int:
    """Parse arguments and run the curated mutants or mutmut."""
    p = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    p.add_argument("--mutmut", action="store_true", help="run mutmut instead")
    p.add_argument("--only", nargs="+", metavar="NAME", help="run only these curated mutants")
    p.add_argument("--list", action="store_true", help="list the curated mutants")
    p.add_argument("--jobs", type=int, default=os.cpu_count() or 1)
    p.add_argument(
        "--without-old-parser",
        action="store_true",
        help="leave out the comparisons with the old parser",
    )
    args = p.parse_args(argv)
    if args.list:
        for m in MUTANTS:
            print(f"{m.name:<34} {m.file:<16} {m.fact}")
        return 0
    if args.mutmut:
        return run_mutmut(args.jobs)
    mutants = MUTANTS
    if args.only:
        unknown = set(args.only) - {m.name for m in MUTANTS}
        if unknown:
            p.error(f"unknown mutants: {', '.join(sorted(unknown))}")
        mutants = [m for m in MUTANTS if m.name in args.only]
    return run_curated(mutants, args.jobs, without_old_parser=args.without_old_parser)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
