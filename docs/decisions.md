# Decisions

One entry per decision that would be easy to undo by accident. Newest last.

**Avalonia, not WPF or WinForms (Dec 2026).** Cross-platform rendering lets the UI tests and
screenshots run headless on Linux CI as well as Windows, and the same code could ship on Linux later.

**The Python decoder is the reference (Dec 2026).** The C# decoder must give byte-identical JSON to
`decode_save.py`, and the explorer record must match `explorer_data.py` value for value, on every
save in `testdata/saves` (`RegressionTests`). A change to decoding goes into the Python first, then
`tools/regenerate-reference.sh` refreshes `testdata/reference`, then the C# follows. The Python
lives in `tools/python/` (moved from the project's shared folder on 2 Dec 2026, so anyone with the
repository can follow this rule); CI runs its tests and fails if `testdata/reference` is stale. The
reference output has no names (see "No game data in the repository"). Known
divergence kept for parity: the in-game minute can show `:00` of the previous hour at xx:59.5; fix
it in both together. This holds until the Python decoder is retired; when it is, say so here.

**Tests do not copy the decoder's constants (Nov 2026 test review).** Spec tests type expected
values from UESP (`UespSpecTests`). A test that imports the decoder's own table moves with a wrong
constant instead of catching it. Tests of inferred layouts are self-consistent by design and say so;
the real check for those is the regression against real saves.

**Real saves in the repository (Dec 2026).** Two real saves (`testdata/saves`) are committed for
the regression tests, and were kept when the repository went public: they hold only in-game data.
Add new test saves made for the purpose rather than more real ones.

**Character = character ID in the file name (Dec 2026).** Saves are grouped by the 8-hex-digit ID
Skyrim puts in the file name (stable across in-game renames); files without one fall back to the
player name. The list reads headers only; a save is decoded fully only when picked.

**Self-contained single-file exe (Dec 2026).** `SkyrimSaveExplorer.exe` (win-x64) carries the .NET runtime,
so no install is needed. The publish trims the framework to what the app uses and precompiles it
(ReadyToRun; `EssExplorer.App.csproj`, Dec 2026): on linux-x64 the exe went from 49 to 37 MB and the
window appeared in 0.5 s, not 1.1 s. Trimming without ReadyToRun starts more slowly than neither, so the
two go together. Trimming needs code it can follow: compiled bindings, no reflection on app types; the
trim analyser runs on every build. Built on every PR as a workflow artifact; a `v*` tag publishes a release.
The exe carries Windows version info (company, product, copyright, repository URL in Comments) from
`Directory.Build.props`. It is not code-signed, so Windows still reports "Unknown publisher".

**Warnings are errors (Dec 2026).** .NET analysers at `latest-all` (raised from
`latest-recommended` on 3 Dec 2026), the code-quality IDE rules and a chosen set of style rules as
warnings, nullable reference types, and `dotnet format --verify-no-changes` in CI. Every rule
switched off is listed in `.editorconfig` with the reason (ConfigureAwait in a UI app, internal
types in an exe, `List<object?>` in the record tree, byte[] bodies). Extra analyser packs
(Roslynator, Sonar) were considered and not added.

**The explorer decodes only what it reads (Dec 2026).** `ExplorerData` decodes every QUST, but a
REFR or ACHR only if its change flags say it carries extra data (UESP's lists, as
`ChangeForms.RefrExtraFlags` / `AchrExtraFlags`), because extra data is all it reads from them. The
explorer record is the same; `RegressionTests` checks it. If the explorer starts reading another
part of those forms, widen the filter.

**Trial decoding does not throw (Dec 2026).** `Actor.Locate` tries every position of the player's
tail; the trial decoders use `TryVsVal` / `TryRefId` and length checks instead of catching
`DecodeException`s, which were most of a load's work. They must accept exactly what the throwing
reads accept (`UnitTests` checks `TryVsVal` against `VsVal` for every first byte).

**Saved settings, not the registry (Dec 2026).** User choices live in a JSON file in `%APPDATA%`;
the registry is only read, to find Steam.

**Keep the seams for a browser build (Dec 2026).** A WebAssembly build (Avalonia's browser target) may
come later; it is not being built now. Avalonia 12 has a browser target (.NET 8 or later, Skia on WebGL);
threads in the browser need SharedArrayBuffer and cross-origin isolation headers, so the app must also run
on one thread. Until then, new code must not close the door:
- Decoding works on bytes or streams: `SaveFileReader.DecodeFile(byte[])` and `SaveSummaryReader.Read(Stream)`
  are the real entry points; the `string path` overloads are desktop conveniences on top.
- Core stays free of UI and platform calls (no registry, no Steam lookup, no direct folder scans in new
  code); view models stay in the App's shared code, not in the desktop head.
- Files and folders come through an abstraction: Avalonia's `StorageProvider` / pickers in the UI, and
  `ISaveSource` (Core) for save files (`FolderSaves` on desktop, picked or dropped files in a browser)
  rather than `Directory.GetFiles` in new code.
- Background work must have a single-threaded fallback: no blocking waits on the UI thread, no code that
  needs a second thread to make progress (`Task.Run` is fine; `.Result`, `.Wait()` and locks held across
  awaits are not).
- Settings storage is pluggable (a JSON file on desktop, browser storage later).

Known places that still assume the desktop, to change when the browser build starts: `GameLocator`
(registry and drives; the search itself is in Core behind `IFolderProbe`), `AppSettings` (file in
`%APPDATA%`), the Map picture (`Bitmap(path)`), and "Show in folder". The saves list, the record cache
and the Timeline's value cache go through `ISaveSource` (Dec 2026); a browser build needs its own source.

**A character button and a save strip, not side columns (Dec 2026).** The window is for looking at one
character. Switching characters is rare, so it sits behind one button; the saves are a horizontal strip,
oldest first, for moving through that character's history. The two side columns (and the setting that
hid them) were removed on 3 Dec 2026 to give the details the window. The Timeline tab stays: the strip
picks which save is shown, the Timeline charts values across all of them.

**No game data in the repository (Dec 2026).** An earlier, private version shipped built-in name
tables; they were removed before the code was published. The largest was a copy of a third-party community spreadsheet
of Skyrim.esm's form IDs and names, with no licence; the ingredient effects came from UESP. Names, item
groups, values and weights, and ingredient effects (INGR EFID fields, named by their MGEF records) now
come only from the player's own Data folder. Without one, forms show as their IDs and effects as
"effect 1" to "effect 4". The Python reference has no plugin reader, so its output has no names, and
the regression compares records without names. Do not add tables copied from the game's files back;
a short list the app needs to label its own output (`ExplorerTables`) is the limit.
