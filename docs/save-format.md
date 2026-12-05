# Save format notes

The Python reference decoder's README (`tools/python/essdecode/README.md`), from "How it checks
itself" on. The C# port follows it field for field. Python modules map to
C# files in `src/EssExplorer.Core/Decoding/`: `reader.py` → `Reader.cs`, `refid.py` → `RefIds.cs`,
`lz4block.py` → `Lz4Block.cs`, `savefile.py` → `SaveFile.cs`, `globaldata.py` → `GlobalData.cs`,
`flags.py` → `ChangeFlags.cs`, `changeforms.py` → `ChangeForms.cs`, `npc.py` → `Npc.cs`,
`extradata.py` → `ExtraData.cs`, `actor.py` → `Actor.cs`, `spec.py` → `Layout.cs`,
`decode.py` → `SaveDecoder.cs`, `jsonout.py` → `JsonOut.cs`. The test counts quoted below are
the Python suite's; the C# equivalents are in `tests/EssExplorer.Core.Tests`.

---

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
8. QUST quest objectives: UESP names the pair's fields only `unk` and `unk2`. Reading them as
   (objective index, state) is INFERRED. In Save 7 every `unk` matches a QOBJ/stage number of its
   quest, and `unk2` is 1 (43 times, nearly all on running quests' newest objective), 2 (17),
   3 (95, on finished objectives) or 4 (19, only on stopped quests). The app shows 1 as current,
   2 as done and hidden, 3 as done and 4 as failed; this fits CommonLibSSE's objective states as
   recalled, not checked. The explorer record calls the list `objectives_inferred`.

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

