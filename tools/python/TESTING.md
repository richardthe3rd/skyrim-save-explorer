# Testing the essdecode decoder

## Everyday check

    python3 tools/python/check.py

This runs Ruff, the formatter check, mypy --strict, vulture and pytest with branch coverage. The real-save tests run as part of it, using the save kept in `testdata/saves/`. Set `ESS_SAVES=/some/dir` to use other saves. If no save is found, `test_real_saves_are_present` fails. It does not skip.

## What each test file checks, and against what

A test is only as good as what it compares against. Each file below is listed with its oracle, meaning the thing it compares the decoder's output to.

| File | Oracle | What a failure means |
|---|---|---|
| `test_uesp_spec.py` | UESP, typed in by hand: flag values, type indices and whole NPC_/QUST/REFR bodies, byte by byte | The decoder disagrees with UESP |
| `test_regression.py::test_documented_bodies_are_consumed_exactly` | The game: every documented body in a real save must decode to its last byte | A layout is wrong somewhere in that save |
| `test_units.py` | Hand-built bytes and UESP's own examples, but flag constants are imported from `flags.py` | The decoder changed its reading of a layout |
| `test_units.py`, player tail tests | The decoder's own inferred layout (built by `essbuild.player_tail`) | The inference changed. These tests can't show that the inference is right |
| `test_fuzz.py`, "raises only DecodeError" | None needed: any exception other than DecodeError is a bug | Bounds checking is missing somewhere |
| `test_fuzz.py`, "layout interpreter" | essdecode's own layout tables | The layout mini-language (`spec.py`) is broken. These tests can't catch a wrong table entry |
| Tests marked `old_parser` (`test_regression.py` comparisons, `test_explorer_data.py`) | The old heuristic parser | The two parsers disagree. Either one may be wrong. Record a confirmed difference in `KNOWN_DIFFERENCES` |

The old parser only understands Aldric's saves: on the Prisoner save in `testdata/saves` it finds no factions, so the `old_parser` tests fail there. CI runs `-m "not old_parser"`; run the full suite with `ESS_SAVES` pointing at Aldric's saves.

To see what the independent tests catch without the old parser:

    python3 -m pytest tools/python/tests -m "not old_parser"

## Is the suite any good? Mutation testing

Coverage shows which lines ran. Mutation testing shows whether a wrong line would be noticed: it plants an error in the decoder, runs the tests and records whether any test failed. This is a quality report, run now and then. It is not a gate and not for CI.

    python3 tools/python/mutation.py                       49 curated mutants, about 1 minute on 8 cores
    python3 tools/python/mutation.py --without-old-parser  the same, with the old-parser comparisons left out
    python3 tools/python/mutation.py --mutmut              every mutant mutmut generates (about 1,800)
    python3 tools/python/check.py --mutation               gates, then the curated mutants

Everything runs on a temporary copy, so the project folder is never modified. `--mutmut` needs `pip install mutmut`.

**Curated mutants** (the table in `mutation.py`). Each one breaks one fact UESP states: a field width, a part's position, a flag value, a signedness or a sentinel. The output names the first test that caught each mutant.
- `SURVIVED` means no test enforces that fact. Add a test typed from UESP to `test_uesp_spec.py`.
- `STALE` means the code has changed and the mutant's text is no longer found. Update the mutant.
- Prefer `--without-old-parser`. A mutant that only the old-parser comparison catches is caught because two parsers disagree, which isn't independent evidence.

**mutmut** makes mechanical changes (operators, numbers, strings) across the whole package. Expect many harmless survivors: error-message text, `<` against `<=` where either is right, and the inferred player-tail code (`actor.py`), which has a single real example. The run prints a work directory and a `survivors.txt`. Inspect a survivor with

    cd <work dir> && python3 -m mutmut show <mutant name>

Look first at survivors in the layout tables and decoders (`npc.py`, `changeforms.py`, `extradata.py`, `globaldata.py`, `savefile.py`). Delete the work directory afterwards.

## Results, 28 Nov 2026

| Curated mutants caught | Before the test changes | After |
|---|---|---|
| Default `check.py` run (no saves were used then) | 22 of 49 | 49 of 49 |
| Without the old-parser comparisons | (not measured) | 49 of 49 |
| Without any real-save test | 22 of 49 | 45 of 49 |

The 4 caught only by the real save are 3 extra data layouts (types 24, 36, 42) and ACHR's `LEVELED_ACTOR` extra-data flag, which comes from ReSaver and not from UESP. Adding literal-byte tests for the extra data types would close that gap.
