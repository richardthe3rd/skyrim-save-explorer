# Skyrim Save Explorer

Desktop app (C# / .NET 10, Avalonia 12) that reads Skyrim SE/AE saves. Read `docs/architecture.md`
first, and `docs/decisions.md` before changing anything it lists.

## Commands

```
dotnet build EssExplorer.slnx                  # warnings are errors
dotnet test EssExplorer.slnx                   # Core tests + headless UI tests, without Category=Slow
dotnet test EssExplorer.slnx -p:SlowTests=true # as CI: the slow tests too
dotnet format EssExplorer.slnx --verify-no-changes
dotnet run --project src/EssExplorer.App
dotnet run --project src/EssExplorer.Cli -- SAVE.ess --type all   # decoder JSON
```

Screenshots on any saves folder: see `docs/ui.md`.

Python reference decoder (`tools/python/`, see its TESTING.md):

```
cd tools/python && python3 -m pytest -m "not old_parser"
tools/regenerate-reference.sh        # after changing the Python; commit testdata/reference
```

## Rules

- The C# decoder must stay byte-identical to the Python reference on `testdata/saves`
  (`RegressionTests`). Change the Python in `tools/python` first, regenerate with
  `tools/regenerate-reference.sh`, then port.
- No game data in the repository: names, item data and ingredient effects come from the player's own
  Data folder at run time. Tests that need them build a small plugin (`TestGame` in the UI tests).
- Expected values in spec tests come from UESP, never from the decoder's own constants.
- Save files are untrusted input: every decode failure must be a `DecodeException`, and the
  corrupted-input tests enforce it.
- Label anything inferred or heuristic as such, in code comments and in the UI.
- Names only through `IFormNames`.
- Check UI changes in both Light and Dark themes.
- Keep the seams for a possible browser (WebAssembly) build: decode from bytes or streams, files and
  folders through an abstraction, no work that needs a second thread, pluggable settings storage. See
  `docs/decisions.md` ("Keep the seams for a browser build"). Do not build the browser head yet.
- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org):
  `type(scope): description`, with type one of `feat`, `fix`, `perf`, `refactor`, `docs`, `test`,
  `build`, `ci`, `chore`, `style`, `revert`, and `!` or a `BREAKING CHANGE:` footer for breaking changes.
  Release notes are generated from them (`cliff.toml`); `chore` and `style` are left out.
  CI checks every non-merge commit in a PR.
- Commits and PRs carry no claude.ai session links: leave out `Claude-Session:` trailers and
  claude.ai URLs in commit messages, PR descriptions and comments.
- Keep PRs small, one area each. CI must be green on Linux and Windows.
