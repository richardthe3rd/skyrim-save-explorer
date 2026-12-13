# Architecture

See also [design.md](design.md): the design as the code implements it, component by component.

## Projects

| Project | Depends on | Role |
| --- | --- | --- |
| `EssExplorer.Core` | nothing outside the BCL | Decoding, explorer data, save catalogue, Steam folder lookup. No UI types. |
| `EssExplorer.App` | Core, Avalonia, CommunityToolkit.Mvvm | Desktop app: views, view models, settings. |
| `EssExplorer.Cli` | Core | `essdecode`: JSON in the Python decoder's form, for diffing the two. |
| `EssExplorer.Core.Tests` | Core | Spec, unit and regression tests. |
| `EssExplorer.App.Tests` | App | Headless UI tests (Avalonia.Headless, Skia rendering). |

## Data flow

```
ISaveSource ───SaveCatalog.Scan──► SaveSummary (header + thumbnail, no body)    [fast, every .ess]
                                     │ grouped by character ID in the file name
                                     ▼
                              CharacterViewModel / SaveViewModel   (picker, save strip)
                                     │ user picks a save
                                     ▼
.ess ──SaveFileReader──► SaveFile ──ExplorerData──► ExplorerRecord (typed)
                                 (SaveDecoder: Record tree)   │
                                                              ▼
                                                SaveDetailsViewModel (tabs)
```

- **`SaveFileReader`** checks the file structure (magic, header, compression, File Location Table,
  section offsets) and leaves change-form bodies as bytes.
- **`SaveDecoder`** decodes global data and the change-form types asked for into a `Record` tree:
  `Record` is an ordered string→object dictionary, lists are `List<object?>`, integers `long`,
  floats `double`, form IDs `FormId`, opaque parts `byte[]`. This mirrors the Python dicts so the
  JSON can be compared byte for byte.
- **`ExplorerData`** decodes what it needs through `SaveDecoder` and builds a typed `ExplorerRecord`:
  header, stats, inventory, quests, perks and so on, with names via `IFormNames`. It uses the lenient
  player decode, so a save whose inferred player layout fails still gives a record with
  `PlayerStateError` set. `ExplorerRecord.ToRecord()` gives the same keys and values as
  `explorer_data.py`; it is there for `RegressionTests` (and the diagnostics report's walk for names), not
  for the view models.
- **View models** read the typed `ExplorerRecord`, which is the contract between Core and App. They do
  not use the `Record` tree. `SaveLoader` (ViewModels) is the one place in the view-model layer that
  calls the decoder (`SaveFileReader`, `ExplorerData`); it stays there because it hands out each
  character's `TimelineViewModel`.

Decoding runs on a worker thread (`Task.Run`); only the latest selection's result is shown
(`loadVersion` in `MainWindowViewModel`). After a save is shown, the character's previous save is
read for the Changes tab, which shows `ExplorerDiff.Compare` (Core) of the two explorer records. `RecordCache` keeps the last eight explorer records (checked against the
save's `SaveStamp`: size and write time), so stepping back through saves decodes each file once.
The Timeline tab reads every save of the
character when first shown (oldest first, in the background) and keeps one small set of values per
save, in a second `RecordCache` checked the same way.

## How sure each part is

Every value comes from one of three kinds of source, and the code and UI label which:

- **Documented**: a UESP layout (header, global data, REFR/NPC_/QUST/FLST bodies, extra data,
  the documented part of ACHR). Bodies with a documented layout must be consumed to the last byte.
- **Inferred**: layouts worked out from the saves themselves (the player's actor values, spells and
  perks in `Actor.cs`). A structure is accepted only if exactly one position in the bytes fits it.
- **Heuristic**: patterns `ExplorerData` reads from bodies the decoder keeps raw (active effects,
  crime counters, known ingredient effects, words of power). Names ending `_inferred` or `_derived`
  in the explorer record mark these.

Details, including where UESP and ReSaver are wrong, are in [save-format.md](save-format.md).

## Names and the game's data files

`IFormNames` (`src/EssExplorer.Core/Explorer/Names.cs`) is the only way code gets a display name.
The repository ships no name tables (decisions.md, "No game data in the repository"); without the
game's files `NoGameData` answers, and a form shows as its ID.
`src/EssExplorer.Core/GameData` reads the game's own files, following the UESP pages (Mod File
Format, String Table File Format, File Format Conventions):

- `PluginFile` reads a plugin front to back from a stream: the TES4 header (masters, localised and
  light flags), each record's EDID and FULL, and a QUST record's objectives (QOBJ index, NNAM
  text). In a WRLD group it reads only the worlds' persistent references (group types 1, 6 and 8),
  keeping map markers (REFR with an XMRK field) with their name and DATA position; exterior cell
  blocks and temporary children are skipped. Zlib-compressed records and XXXX fields are handled;
  the CELL, DIAL, NAVI and LAND top groups are skipped.
- `StringTable` reads .STRINGS / .DLSTRINGS / .ILSTRINGS; text is UTF-8, falling back to Windows-1252.
- `PluginFormNames` (an `IFormNames`) reads the plugins of one load order (a save's plugin lists)
  and renumbers each form ID by its owner's place in that order, so it needs no built-in load order.
  It is also the `IQuestObjectives` and `IMapMarkers` for those plugins. Localised objective text is looked up in
  .STRINGS, then .DLSTRINGS, since which file holds it is not confirmed.
- Files come through `IDataFiles`. On the desktop that is the App's `FolderDataFiles`, which matches names
  without regard to case and does not open a path that would leave the Data folder (plugin names come from the save).

- `BsaArchive` reads v104/v105 archives (UESP, Archive File Format): the directory on opening,
  files on demand; zlib (v104) or LZ4 frames (v105, `Lz4Frame` on top of the save decoder's
  `Lz4Block`). `GameDataFiles.WithArchives` layers loose files, each plugin's `<plugin>.bsa`, then
  `Skyrim - Patch.bsa` and `Skyrim - Interface.bsa`, where Skyrim SE keeps its STRINGS.

In the app, `GameNames` (Services) reads each plugin once per Data folder (`PluginCache`, on the worker
thread that builds the record) and renumbers it for each save's load order, so saves from before and after
a plugin was added share one read of Skyrim.esm; it keeps the last four load orders' names. It puts `PluginFormNames.EditorIds` behind them in
`LayeredFormNames`: a record the plugins hold without a name
(no FULL) is shown by its editor ID, marked "(editor ID)". Without a Data folder nothing is named. The same plugins give ingredient effects (`IIngredientEffects`). The Quests tab gets the same
plugins' objective text; without it an objective is shown by its number. The Map tab places the
markers the save holds no position for where the plugins put them, in Tamriel only, and says so (`MapPlacement`, Core, which also matches cleared locations to markers). Choosing another Data folder
clears it and the record caches.

The Data folder is found as follows:

- A folder chosen by the user (settings) always wins.
- Otherwise `GameFolders.FindDataFolder` (Core) takes the first candidate whose `Data` holds
  `Skyrim.esm`: game folders the registry records (Bethesda's "Installed Path", Steam's uninstall
  entry for app 489830, GOG product 1711230643), each Steam library from `libraryfolders.vdf` (install
  folder from the app manifest), then the usual folder names under every fixed drive (Steam libraries,
  GOG, Game Pass's `XboxGames`; heuristic).
- `GameLocator` (App) reads the registry values, the fixed drives and the OS's home and Documents
  folders, and is the disk behind `IFolderProbe`. Which registry values, which Steam folders to try on
  Linux (native, Flatpak and Snap clients) and which saves folder to open first are in `GameFolders` (Core).

## Diagnostics

`DiagnosticLog` (App) keeps the problems met since start (unreadable saves, decode failures and
inferred-layout fallbacks, a Data folder not found, settings not read or written).
`DiagnosticsReport` turns that, the folders (`GameFolders.Search` says which kind of place the Data
folder was found in), `PluginFormNames.Plugins` (what came of reading each plugin) and
`UnresolvedForms` (Core; the hex IDs an explorer record shows where a name goes, heuristic) into the
text the status bar's Diagnostics panel shows and copies through Avalonia's clipboard.
`PluginFormNames.Unnamed` keeps the records a plugin holds without a name, so the report can say why.

## Settings

`%APPDATA%\SkyrimSaveExplorer\settings.json`: saves folder, game Data folder, theme, and the
Map tab's picture (path, scale, shift, opacity).
A missing or unreadable file gives defaults; a failed write is reported in the status bar.
