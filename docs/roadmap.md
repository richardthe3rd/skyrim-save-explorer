# Roadmap

Rough order. Each item is meant to be one small PR.

1. ~~UI review fixes~~ (done; see [ui.md](ui.md)).
2. **Remaining explorer tabs**, from the HTML explorer (`explorer_template.html` in the project
   folder is the spec):
   - ~~Changes: compare a save with the one before it (stats, perks, skills, quests, inventory).~~ (done)
   - ~~Timeline: values across all of a character's saves.~~ (done)
   - ~~Alchemy: known ingredient effects, player-made potions and poisons.~~ (done)
   - ~~Books: books read, skill books.~~ (done)
   - ~~World: cleared locations, word walls, words of power, map markers, crime.~~ (done; the map
     markers are counted by flag, the map itself is the Map item)
   - ~~Map: positions of saves and markers; the HTML version lets the user load and align a map image.~~ (done)
3. **Game data files**: read `Skyrim.esm` and the DLC/Creation Club plugins (and STRINGS) from the
   game Data folder behind `IFormNames`, to name the hex IDs, quest objectives and marker positions.
   ~~Find the Data folder; read names (EDID/FULL, STRINGS, BSA) for the save's load order.~~ (done)
   ~~Say in the UI which plugins could not be read.~~ (done)
   ~~Quest objectives: state from the save (inferred), text from QUST QOBJ/NNAM.~~ (done)
   ~~Marker positions: map markers the save stores no position for are placed from the worlds'
   persistent references (REFR with XMRK).~~ (done)
   Still to do: check with a real install (time to read Skyrim.esm).
4. ~~**Load-order-aware names**: the built-in tables named DLC, Creation Club and light-plugin IDs by
   Aldric's load order.~~ (done: the tables were removed; names come only from the game's plugins,
   renumbered for each save's load order)
5. **Accessibility**: the first pass is done (ui.md); check with a real screen reader (Narrator) on Windows.
6. **Releases**: first tagged release once Richard has used a PR build.

## Ideas, not scheduled

- **Browser build (WebAssembly).** The same app in a browser via Avalonia's browser target, reading saves
  the user picks or drops. Not started; the code keeps the seams for it (see the decision "Keep the seams
  for a browser build" in [decisions.md](decisions.md)).

## Unknowns in the save format

Not located or not understood yet; see [save-format.md](save-format.md) for the evidence so far.

- Skill XP towards the next level.
- Quest objective state: read as (index, state) with states 1-4 interpreted from the test saves
  (save-format.md, item 8); not confirmed against the game.
- AI package data (extra data 108): layout unknown, so a few actors per save stay raw.
- Why some saves fail the inferred player layout ("process head kind 0", e.g. Elise Fontaine's save).
- The meaning of the second actor value list's lower skill values, and the modifier slots.
- Maximum Magicka 20 above base + worn enchantments in some saves.
