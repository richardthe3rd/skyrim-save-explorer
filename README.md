# Skyrim Save Explorer

[![CI](https://github.com/richardthe3rd/skyrim-save-explorer/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/richardthe3rd/skyrim-save-explorer/actions/workflows/ci.yml)
[![Line coverage](https://github.com/richardthe3rd/skyrim-save-explorer/raw/badges/coverage.svg)](https://github.com/richardthe3rd/skyrim-save-explorer/actions/workflows/ci.yml?query=branch%3Amain)
[![Release](https://github.com/richardthe3rd/skyrim-save-explorer/actions/workflows/release.yml/badge.svg)](https://github.com/richardthe3rd/skyrim-save-explorer/actions/workflows/release.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Avalonia 12](https://img.shields.io/badge/Avalonia-12-8B44AC)
![Platform: Windows x64](https://img.shields.io/badge/platform-Windows%20x64-0078D6)
![Licence: MIT](https://img.shields.io/badge/licence-MIT-green)

A desktop app (C# / .NET 10 with Avalonia) that loads Skyrim Special/Anniversary Edition
save files (`.ess`) and shows what they contain: character, skills, perks, spells,
inventory, quests and statistics.

The app finds the characters in `Documents\My Games\Skyrim Special Edition\Saves`
(headers only, grouped by the character ID in the file name) and shows the most recently played
one, with its saves in a strip along the top, oldest on the left. Picking a save decodes it in full. Other folders and single files are under
the File menu; folder choices are kept in `%APPDATA%\SkyrimSaveExplorer\settings.json`.

## Layout

| Path | What |
| --- | --- |
| `src/EssExplorer.Core` | Save decoder (port of the Python `essdecode`), explorer data, save catalogue and Steam folder lookup |
| `src/EssExplorer.App` | Avalonia desktop app |
| `src/EssExplorer.Cli` | `essdecode` command line: `essdecode SAVE.ess [--type REFR] [--form]`, `essdecode explorer SAVE.ess` |
| `tests/EssExplorer.Core.Tests` | UESP spec tests, unit tests on built bytes, regression against the Python reference output |
| `tests/EssExplorer.App.Tests` | Headless UI tests (Avalonia.Headless) |
| `tools/python` | The Python reference decoder (`essdecode`, `decode_save.py`, `explorer_data.py`) |
| `testdata/saves`, `testdata/reference` | Real saves and the Python decoder's output for them (`tools/regenerate-reference.sh`) |

## Build and test

```
dotnet build EssExplorer.slnx
dotnet test EssExplorer.slnx
dotnet run --project src/EssExplorer.App
```

Analysers run in the build with warnings as errors; CI also runs `dotnet format --verify-no-changes`.

A plain `dotnet test` leaves out the slow tests (`[Trait("Category", "Slow")]`: the corrupted-file fuzz test,
most of the Core suite's time). CI runs them; to run them locally, add `-p:SlowTests=true`.

Mutation testing of Core with [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/), from
`tests/EssExplorer.Core.Tests` (config: `stryker-config.json` there):

```
dotnet tool install -g dotnet-stryker
dotnet stryker --since:main                    # mutate only what changed since main
dotnet stryker --mutate "**/GameData/*.cs"     # or one folder
```

The config picks Stryker's Microsoft Testing Platform runner: with xUnit v3 the default VSTest runner runs no
tests, so every mutant "survives". That runner ignores a `Category` filter without saying so, so the config
leaves tests out by name. It runs the unit tests only, without `RegressionTests`, and runs each mutant
against only the tests that reach it (`coverage-analysis: perTest`). On 13 Dec 2026 that gave 90.2 % for all
of Core in about 1 h 45 min on four cores. With the regression tests too (the filter set to
`FullyQualifiedName!~Corrupted_files_fail_only_with_decode_errors`) it gave 91.5 % in about 3 h; their extra
kills were nearly all in the JSON writer and `ToRecord`, the Python-parity output.

Code coverage, as an indication of what the tests reach (not a target; nothing fails on it). CI puts the
summary on each run's page and the HTML report in the `coverage-report` artifact; the badge is main's line coverage.

```
dotnet test EssExplorer.slnx --collect "Code Coverage;Format=cobertura" --results-directory coverage
dotnet tool restore
dotnet tool run reportgenerator "-reports:coverage/**/*.cobertura.xml" -targetdir:coverage/report -reporttypes:HtmlInline "-assemblyfilters:+EssExplorer;+EssExplorer.Core;+EssExplorer.Cli" "-filefilters:-*.g.cs"
```

Screenshots of the app on any saves folder:

```
ESS_SAVES=/path/to/Saves ESS_SCREENSHOTS=/tmp/shots dotnet test tests/EssExplorer.App.Tests --filter "FullyQualifiedName~Window_renders"
```

## Docs

[Architecture](docs/architecture.md), [decisions](docs/decisions.md), [UI](docs/ui.md), [roadmap](docs/roadmap.md), [save format notes](docs/save-format.md).

## Releases

Pull requests build a self-contained `SkyrimSaveExplorer.exe` (win-x64) as a workflow artifact.
Pushing a tag `vX.Y.Z` publishes it to a GitHub Release.

## Licence

The code is under the [MIT licence](LICENSE). It does not cover the Skyrim saves in `testdata/saves`
or any game data the app reads from your Skyrim installation.

Skyrim Save Explorer is an unofficial fan tool. It is not made, endorsed or supported by Bethesda Softworks
or ZeniMax Media. The Elder Scrolls and Skyrim are trademarks of ZeniMax Media Inc.
