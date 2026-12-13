# Design as built

How the code works today (written from the code on main at 6e6780d, 4 Dec 2026, with the review
fixes in PRs 37 to 43 and the refactors in PRs 44 to 46 and 48). Where the code and
this page disagree, the code wins: fix this page. [architecture.md](architecture.md) has the overview,
and [decisions.md](decisions.md) records why.

There are three layers. Core decodes bytes into a `Record` tree, then into an explorer record. The App's
view models read only the explorer record. The game's plugins supply names through `IFormNames`; the
repository ships no name tables.

## Projects

| Project | Holds | Depends on |
| --- | --- | --- |
| Core | Decoder, explorer record, game-data readers, save catalogue, Data-folder search | BCL only |
| App | Avalonia views, view models, settings, `FolderDataFiles`, `GameLocator`, diagnostics | Core |
| Cli | `essdecode` JSON for diffing against the Python | Core |

## Save pipeline (Core)

1. `SaveSummaryReader.Read(Stream)` reads the magic, header and screenshot only. `SaveCatalog.Scan`
   does this for every save an `ISaveSource` lists, in parallel (PLINQ); on the desktop the source is
   `FolderSaves`, the `.ess` files in the saves folder. It groups saves by the 8-hex character ID in the
   file name, or by player name for renamed files, with each character's saves newest first by header
   filetime.
2. `SaveFileReader.DecodeFile(byte[])` checks the structure: header size, zlib or LZ4 body, plugin
   info, the File Location Table (each offset is checked against the position reached), global data
   tables 1 to 3, change-form headers, `formIDArray` and the unknown table. Change-form bodies stay as
   bytes, inflated if needed, up to `MaxInflatedChangeForms` (256 MiB) in total for the save.
3. `SaveDecoder.Decode` decodes global data and the change-form types asked for. The player's ACHR is
   decoded strictly. With `lenientPlayerTail`, a failure in the inferred tail is stored as
   `inferred_error`.
4. `ExplorerData.Read` reads QUST, plus the REFR and ACHR forms whose flags say they carry extra data.
   It builds the explorer record, a typed `ExplorerRecord`: header, stats, perks, spells and skills (inferred), inventory,
   followers, player-made items, position, game time, crime, ingredients, books, locations, words of
   power, quests, factions and map markers. `ExplorerRecord.ToRecord()` gives the Python's shape
   (`ExplorerData.Build` returns that), which must match `explorer_data.py` value for value; the CLI and
   `RegressionTests` use that form, and the App reads the typed record.

Safety rules: `Reader` checks bounds on every read and throws `DecodeException`. `Count` rejects counts
that cannot fit in the bytes left. Decompression refuses declared sizes the input cannot reach (zlib
1032:1, LZ4 255:1), and change-form inflation stops at the 256 MiB total so that many small
compressed forms cannot add up to a zip bomb. `ExplorerData` throws `DecodeException` when a global
data table it needs is missing. Trial decoding uses `Try*` methods, not exceptions.

## Game data (Core, read through `IDataFiles`)

- `PluginFile.ReadNames` streams a plugin. For item records (WEAP, ARMO, AMMO, MISC, SLGM, KEYM, INGR, SCRL, BOOK,
  ALCH, carryable LIGH) it also reads the inventory group, base value and weight (`ItemData`, layouts from UESP).
  INGR records also give their effects (EFID fields, in order). Without a Data folder there are no groups,
  values, weights or effect names (`NoGameData`).
  `PluginFile.ReadNames` streams a plugin. It skips the CELL, DIAL, NAVI and LAND groups and reads only
  worlds' persistent children. It keeps EDID and FULL, QUST objectives and map-marker REFRs.
- `PluginFormNames.Load` reads one load order. It renumbers form IDs by the owner's slot (full or FE
  light), looks up localised names in `.STRINGS` and objective text in `.STRINGS` then `.DLSTRINGS`,
  and keeps a status per plugin (Read, NoStrings, Missing, Failed) plus `Problems` notes. A `.STRINGS`
  file that is missing or cannot be read gives NoStrings with the reason, not Failed. Given a
  `PluginCache`, it takes each plugin from there as already read (names and objective text looked up,
  form IDs as written) and only renumbers it; a plugin that Failed is not kept, so it is tried again.
- `GameDataFiles.WithArchives` layers loose files, each plugin's `.bsa` (later plugins first), then the
  Patch and Interface BSAs. The first source that has a readable copy of a file serves it: a damaged
  or unreadable copy is passed over for the next source, and the first error is rethrown only when no
  source can serve the file. `BsaArchive` reads v104 and
  v105 with zlib or an LZ4 frame.
- In the App, `FolderDataFiles` matches names case-insensitively and refuses any path part that could
  leave the Data folder.

## App

- `MainWindowViewModel` owns selection, status, settings and diagnostics. `RefreshAsync` scans the saves folder and searches for the
  Data folder (the setting wins, otherwise `GameFolders.Search`). It then rebuilds the character list
  and reselects the previous character. The save that was shown stays shown if it still exists;
  otherwise the character's newest save is shown. Changing the Data folder reloads the save being
  shown, or the one still loading, so its names come from the new folder.
- Selecting a save runs `LoadAsync`, which asks `SaveLoader`. On a worker it builds the record through
  `RecordCache` (8 entries, checked against the source's `SaveStamp`: size and write time) and reads that load order's names,
  objectives and markers through `GameNames` (one `PluginCache` per Data folder; the last four load
  orders' names). The UI thread builds `SaveDetailsViewModel`, then reads the previous
  save for Changes. `loadVersion` drops stale results.
- Timeline: one `TimelineViewModel` per character, kept until the next refresh. It reads every save in
  sequence on a worker with `ExplorerSections.None` and no names (no quests, map markers,
  followers or plugin names: three to four times faster than a full read), caches points by path, size
  and write time, and sorts them by hours played. `AfterGap` breaks lines at unreadable saves
  (inferred). Showing another character pauses its read after the save in progress; it starts again
  when shown, with the saves already read coming from the cache.
- Map: `MapViewModel` holds the markers (from the save, or placed from the plugins in Tamriel), this
  save's position and the trail from the Timeline. `MapView` fits all of them into the control. The
  picture is placed in world units: its scale and shift are percentages of a fixed 120 × 100 cell
  area around the world origin (heuristic size), so an alignment holds for every save.
- `SaveLoader` owns every cache that depends on the Data folder. `ForgetNames` clears names and records
  when the Data folder changes, from settings or from a refresh; Timeline points use no plugin names and
  are kept. `ForgetSaves` pauses and drops the Timelines on every refresh.

## Diagnostics and settings

- `DiagnosticLog` keeps 200 events and folds consecutive repeats. `DiagnosticsReport.Build` shows
  folders, the shown save, plugin results, unnamed forms and events. It scrubs save paths, cuts SE save
  file names short, and shows the home folder as `~`.
- The default saves folder is `Documents/My Games/Skyrim Special Edition/Saves`. On Linux,
  `GameFolders.ProtonSavesFolder` first looks for that folder inside the game's Proton prefix
  (`steamapps/compatdata/489830/pfx/.../steamuser/Documents`) in each Steam library (heuristic).
- `AppSettings` is JSON in `%APPDATA%`. Map slider writes wait 500 ms on a `DispatcherTimer`, and any
  pending write is flushed when the window closes.

## Invariants the code relies on

1. Every failure from save or plugin bytes is a `DecodeException`. The App also catches all exceptions
   around a load.
2. Names come only through `IFormNames`. An unnamed form shows as 8 hex digits, or as
   `EDID (editor ID)`, and the UI outlines both.
3. Inferred and heuristic values are labelled in the record keys (`_inferred`, `_derived`) and in the UI.
4. Work runs on `Task.Run` and the UI thread only, with no blocking waits (browser-build seam).
