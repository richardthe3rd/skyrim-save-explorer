# essdecode: reference decoder for Skyrim SE/AE saves

Decodes the structure of an `.ess` save into plain data. It does not translate IDs into
names: every form reference comes out as a full 32-bit form ID (8 hex digits in JSON).
Names come from the game's plugin files, which only the C# app reads.
Resolving the save's 3-byte RefIDs to form IDs is done here, since it needs only the
save's own form-ID array.

Pure Python 3.10+, standard library only. Save files are untrusted input: keep them in
their own directory and run with `-I`.

```
python3 -I tools/python/decode_save.py SAVE.ess > SAVE.json                 # header, global data, player
python3 -I tools/python/decode_save.py SAVE.ess --type QUST,BOOK            # plus all QUST and BOOK change forms
python3 -I tools/python/decode_save.py SAVE.ess --type all --compact        # every change form (~20 MB JSON)
```

```python
from essdecode import read_save, decode
save = read_save("SAVE.ess")          # file structure; change-form bodies still bytes
data = decode(save, types={"ACHR"})   # decoded dicts; FormId values are ints, raw parts are bytes
```

In the decoded data, undecoded or opaque parts (Havok blocks, ACBS, `unparsed`, `raw`) are
`bytes`; `jsonout` writes them as hex. Every failure to decode, at any level, raises
`DecodeError` (or its subclass `LocateError`) with the offset.

## Modules (one per part of the format)

| Module | Covers | Source |
|---|---|---|
| `reader.py` | uint8 … float32, wstring, vsval, RefID; bounds-checked | UESP File Format Conventions |
| `refid.py` | RefID → form ID | UESP Save File Format#RefID |
| `lz4block.py` | LZ4 block decompression (compressionType 2) | LZ4 block format |
| `savefile.py` | magic, header, screenshot, body, plugin lists, File Location Table, global data tables 1-3, change-form records, formIDArray, visitedWorldspaceArray, unknown3Table | UESP Save File Format |
| `globaldata.py` | Misc Stats, Player Location, Global Variables, Created Objects, Effects, Magic Favorites, Ingredient Shared | UESP subpages of the same names |
| `flags.py` | change-form types, all UESP change flags | UESP Save File Format#Change Form, ChangeFlags |
| `changeforms.py` | initial data, REFR, QUST, FLST, inventory, documented part of ACHR | UESP ChangeFlags, REFR/ACHR/QUST/FLST change form pages |
| `npc.py` | NPC_ body (also embedded in extra data 45, LeveledCreature) | UESP NPC ChangeForm |
| `extradata.py` | 76 extra-data types | UESP Extra data, checked against ReSaver |
| `actor.py` | ACHR: documented part, then the inferred player state | UESP ACHR change form; rest inferred |
| `spec.py` | the small layout language the tables above are written in | |
| `decode.py`, `jsonout.py` | change-form dispatch by type, whole-save decoding, JSON output | |

Names follow UESP. Fields are UESP's names in snake_case (`formIDArray` → `form_id_array`,
`playerLvlUpExp` → `player_lvl_up_exp`); change-flag constants (`CHANGE_REFR_MOVE`) and
extra-data type names (`Ownership`, `AliasInstanceArray`) are UESP's exactly.
UESP's `unk`, `unk2` names are kept rather than invented.

## How it checks itself

- Every read is bounds-checked; a misread raises `DecodeError` with the offset.
- Each section's position after sequential reading must equal the File Location Table's
  offset for the next section.
- `headerSize`, `pluginInfoSize`, LZ4 and zlib lengths are all checked. Decompression never
  produces more than the declared length, so a crafted save cannot exhaust memory.
- Change-form type codes (0-48) and every RefID (change-form headers included) are checked.
- Change-form bodies with a documented layout must be consumed exactly. In 5 saves
  (8 Nov to 27 Nov), every REFR (about 21,000 per save), NPC_ and FLST change form decodes to its last
  byte, and every ACHR's documented part decodes except those carrying PackageData (below).
- REFR Explosion parts (UESP: initial type 5 with an EXPL base object, which a save cannot
  identify) are recognised by exact fit: the leftover bytes of a type-5 REFR must decode as
  an Explosion and end with the record. The 1 July 2024 archer save has 2; Aldric's have none.
- Every QUST change form (733 in Save 7, 732 in Autosave1 of 27 Nov) also decodes to its
  last byte, using UESP's full QUST layout plus one inferred case (note 7 below).
- 4,000 randomly corrupted change forms and 300 corrupted file headers (Save 7) raise only
  `DecodeError`; `tests/test_regression.py` repeats a 500-form version on every save.

## Where the references are wrong or disagree

Found while writing this; each is noted at the place in the code.

1. `pluginInfoSize` covers both the plugin list and the light plugin list (ReSaver agrees).
   UESP describes it as the size of pluginInfo only.
2. Inventory items: UESP is right that an item has a vsval count of Extra data *lists*
   (one per stack). ReSaver reads a single list, so it sees the next count byte as an
   extra-data "type" and invents types 0/4/8/12 ("ExtraExtraData1-3"). Those are not real types.
3. Extra data 135 (FollowerSwimBreadcrumbs): UESP's layout is right; with it all 185
   actors carrying it in Save 7 decode to the end. ReSaver's four-refID reading is wrong.
4. Extra data 26 (TresPassPackage) and 108 (PackageData) are only partly documented in
   UESP: a null refID (26) or unk = 0xFF (108) ends the entry, and those cases decode.
   Otherwise the layout is unknown and decoding stops with an error. 4-7 actors per save
   carry PackageData (55 in the 1 July 2024 archer save), all starting 0x12; ReSaver has no
   decoder for 108 either. The data is a serialised AI package procedure tree (node names
   such as "Sequence", "Sandbox", "Follow", "Patrol" appear as wstrings); its length cannot
   be found by fit, since several lengths let the rest of the record decode; `decode()` keeps those forms as raw bytes and
   counts them in `decode_errors`. The player is not affected.
5. globalDataTable3's stored count is one short (UESP notes this); 6 entries are read.
6. ACHR extra data: UESP's flag list omits `CHANGE_ACTOR_LEVELED_ACTOR`; ReSaver
   (ChangeFormACHR.java) includes it. 2,265 actors in Save 7 have extra data only because
   of it, and their documented parts decode only with it included.
   ReSaver also reads a "PROMOTION" RefID list after the inventory of a promoted REFR. UESP
   has no such part, and 7,592 promoted REFRs in Save 7 decode exactly without it, so UESP
   is followed. (ReSaver checked at mdfairch/FallrimTools, default branch, 27 Nov 2026.)
7. QUST QuestRunDataItem3Data: UESP lists types 1, 2, 4 (RefId) and 3 (uint32). Type 0
   also occurs (about 50 quests per save); reading it as a RefId is INFERRED, and is the
   one of the three readings tried (RefId, uint32, no data) under which every QUST form
   decodes exactly. Values seen include
   00000000 and 00000014 (the player).

## Inferred (actor.py): not from any published layout

UESP and ReSaver both stop after the ACHR animation block. The player's remaining
~29,800 bytes hold actor values, AI process data, magic and perks. What is decoded there:

| Part | How found | Evidence |
|---|---|---|
| process head: float32, uint32, uint8 (=1), 48 unknown bytes | sequential | same shape on the player and 26 other actors |
| actor value list 1: uint32 count; {uint32 av; float32 value; uint8 ?} | sequential | player: Health 87.19 (current); matches the old parser's "current" |
| actor value list 2: same layout | sequential | player: Health 180 (base + worn); skills here read 1 lower for some skills, meaning unknown |
| base actor values: vsval count; {uint32 av; float32}, indices rising | located | matches the old parser's base values and level-up totals |
| actor value modifiers: vsval count; {int32 av (signed byte); float32[3]} | follows the above | Survival's -75 Carry Weight in slot 0; slot meanings unverified |
| spell list: uint32 count; RefID[count] | follows the above | 55 entries, 49 unique, matches the old parser's spells |
| perks: vsval count; {RefID; uint8 rank}; then vsval count; RefID[count] | located | matches the old parser's perks in order |

"Located" means the start is found by trying every position in the undecoded bytes and
accepting it only if the whole structure decodes and passes strict checks (rising
indices, resolvable RefIDs, ranks 1-5, second perk list a subset of the first). Exactly
one position must qualify, otherwise `LocateError` is raised. The byte spans that stay
undecoded between these parts are reported under `inferred.spans`.

Other actors' tails are kept as bytes (`undocumented`): most start with AI package data
whose layout is unknown.

## Not decoded yet

- Player: active effects (records are 48 bytes with variable extensions, layout per
  effect class unknown), skill XP, where Health damage is stored, the AI process data.
- Change-form types without a documented body (CELL, INFO, BOOK, INGR, FACT, LCTN, WOOP,
  ENCH, …) are returned as raw bytes. Many of the facts the old parser reads from them
  are carried by documented change flags instead: `CHANGE_BOOK_READ` (0x40),
  `CHANGE_BOOK_TEACHES` (0x20), `CHANGE_LOCATION_CLEARED`, `CHANGE_INGREDIENT_USE`,
  `CHANGE_FACTION_CRIME_COUNTS` (all 0x80000000 on their type).
- Projectile and hazard references (PMIS, PGRE, PBEA, PFLA, PHZD, PBAR, PCON, PARW; about
  280 forms per save) are returned as raw bytes.
- Global data: Papyrus (1001, documented on UESP but large), TES, Weather, Process Lists
  and the rest have no decoder and are reported by length only.

## Relation to skyrim_save_parser.py

No longer run by the sync or the explorer build: `tools/python/explorer_data.py` builds the
explorer's JSON from this decoder (adding names) and writes the same output, which
`tests/test_explorer_data.py` checks. The old parser stays as the comparison in the tests.
Several of its "inferred" outputs turn out to be documented: player factions (NPC_
`CHANGE_ACTOR_BASE_FACTIONS`), books read and skill books (BOOK change flags), cleared
locations, quest stages. A few explorer fields still come from raw change-form bytes and
are marked HEURISTIC in explorer_data.py: active effects, crime counters, known ingredient
effects, words of power.

## Tests and quality gates

```
python3 tools/python/check.py                              # every gate (from the project folder)
ESS_SAVES=/path/to/saves python3 tools/python/check.py     # plus tests on real saves
HYPOTHESIS_PROFILE=thorough python3 tools/python/check.py  # 20,000 fuzz examples per property
python3 -I -m pytest tools/python/tests                    # tests only
```

`tools/python/pyproject.toml` configures the gates, all scoped to `essdecode/`, `tests/`,
`decode_save.py` and `check.py` (the older scripts beside them are not held to them):

- Ruff lint with `select = ["ALL"]`; each ignored rule is listed there with its reason
  (e.g. magic numbers, which a binary format consists of). Ruff format.
- mypy `--strict`. Decoded data is typed as `spec.Value` (a recursive union of int,
  float, str, bytes, sequences and str-keyed mappings); layouts as `spec.Layout`. Tests
  may index decoded data without narrowing (a per-module override says which checks).
- vulture for dead code.
- pytest with branch coverage, failing under 95% (about 98% without real saves).
  Warnings are errors.

Test files:

- `test_units.py`: hand-made bytes for each layout as UESP states it (primitives, LZ4,
  global data, initial types, REFR / NPC_ / QUST / FLST bodies, composite extra data,
  the inferred player tail), and whole synthetic saves built by `essbuild.py` to exercise
  the File Location Table, `pluginInfoSize`, table-3 count, compression, change-form
  header checks and `decode()`. No save or old parser needed.
- `test_fuzz.py` (Hypothesis): arbitrary and corrupted input to every reader, LZ4,
  whole files, all change-form decoders with arbitrary flags, extra data and global data
  must raise only `DecodeError`, and successful decodes must serialise to JSON. Bytes
  generated from the layout tables themselves (every extra-data type with a fixed layout,
  the NPC_ / QUST / FLST part tables) must decode to their last byte.
- `test_regression.py`, on real saves: (a) comparisons with the old parser, which catch only
  errors the two do not share; a confirmed difference goes in `KNOWN_DIFFERENCES` rather
  than being edited away. (b) checks against the file alone: every REFR / NPC_ / FLST body
  and every ACHR documented part (bar PackageData) is consumed exactly, and 500 corrupted
  bodies fail with `DecodeError` only.
