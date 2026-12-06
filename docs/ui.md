# UI

## Screens

One window. The details of one save fill it; a single bar above them picks what is shown:

1. **Character button** (left of the bar): the chosen character's thumbnail, name, level and save
   count. It opens a picker with one row per playthrough, most recently played first. Picking a
   character closes the picker and shows its newest save. The app starts on the most recently
   played character.
2. **Save strip** (the rest of the bar): the character's saves in one horizontal, scrolling row,
   **oldest on the left**, like a timeline (title such as "Save 8" / "Quicksave" / "Autosave 3",
   level and location, local save time; play time in the tooltip). The newest is chosen and
   scrolled into view. ‹ and › (Alt+Left, Alt+Right) step to the older or newer save; arrow keys
   move along the strip when it has focus.
3. **Details** of the chosen save, in sections picked from a navigation pane on the left (icon and name, as in
   Windows Settings; Ctrl+Tab and Ctrl+Shift+Tab step through them): Character, Changes (compared with the character's previous save: level, skills,
   perks and spells, statistics, places and books, quests, ingredient effects, inventory), Timeline
   (chosen values across all the character's saves, one small chart each, plus the saves read), Inventory, Quests, Alchemy (learned ingredient
   effects, player-made potions, poisons and enchantments), Books (books read), World (cleared locations,
   map marker counts, words of power, word walls, crime records, plugins), Map (markers with a stored
   position, this save's position and the trail of the character's saves, over an optional picture the user
   chooses and aligns), Stats (in the game's categories: General, Quests, Combat, Magic, Crafting, Crime, side by side). A save whose
   player state cannot be read shows a red banner and the rest of the save.

No heading repeats them above the details; the save's file path is in the strip's tooltip, and "Show in folder" is on
the save's context menu and in the File menu. A save opened on its own (File → Open save file) leaves the strip empty
and the character button names the save's character. File menu: open a single save file (Ctrl+O,
Cmd+O on macOS), Refresh (F5), choose saves folder, choose game Data folder. Ctrl+F (Cmd+F) puts the caret in the shown
tab's search box. The menu is a native menu: in the system menu bar on macOS, in the window elsewhere.

## Conventions

- Look native: the system UI font (no bundled font; the headless tests draw with Inter only because they have no
  system fonts), Windows 11's base surfaces (`WindowSurfaceBrush`: #F3F3F3 light, #202020 dark) with raised
  surfaces one step lighter, and icons from Fluent UI System Icons (`Icons.axaml`, drawn with `PathIcon`), never
  Unicode arrows or other characters standing in for icons. Icon-only toolbar buttons use `Button.subtle`.

- Both themes: colours come from theme resources (`DynamicResource`), never fixed light-only values.
  Check every screen in Light and Dark (the screenshot test renders both).
- A form ID without a name (8 hex digits) is shown in monospace and muted (outlined in Alchemy's effect chips),
  so unnamed entries are visibly different. So is a record the game's files hold without a name, shown by its editor ID and
  marked "(editor ID)" (for example `Survival_PlayerTalkingQuest (editor ID)`); such quests never count as
  journal quests.
- Say how sure a value is: inferred or heuristic values carry "(inferred)" in their label or a note.
- Times are shown in local time; game values in the game's terms ("13 Hearthfire 4E 201").
- Errors appear where the content would have been, with the file name and the decoder's message.
- Hide a section that has no data rather than showing an empty heading.
- Long explanations go behind an (i) tooltip; counts and short facts stay visible.
- Every control a screen reader reaches has a name (`AutomationProperties.Name`).
- No dialog boxes for errors; the status bar reports folder and settings problems.
- The status bar says where the shown save's names came from (game files, or none without a Data folder); hovering
  or focusing it lists the plugins that could not be read and why.
- **Diagnostics** (button at the right of the status bar) opens a panel above it with a plain-text report and
  "Copy report": app and OS version, the saves and Data folders and how the Data folder was found, the shown
  save's load order with what came of reading each plugin, name counts, every form shown without a name (its
  load-order owner, what the plugin holds for it, where in the save it appears), Timeline saves not read, and
  problems since the app started (unreadable saves, decode failures, missing files, settings). The home folder
  is shown as `~`; player and save file names are left out. Finding unnamed forms is heuristic (8 hex digits
  where a name goes).

## Review backlog (2 Dec 2026)

From a review of the first screens. All done in the PR after #1.

- [x] Named entries before unnamed IDs in perks, spells and inventory; unnamed folded into "+N without a name".
- [x] Sections with no data are hidden when the player state could not be read; the banner says what is missing.
- [x] Save list: save time and play time on separate lines.
- [x] Details header: full path in a tooltip; "Show in folder" button.
- [x] Facts: Save number and Plugins dropped; wider value column.
- [x] Explanations on the Character, Inventory and Quests tabs behind (i) tooltips; counts stay visible.
- [x] "Game data: not found" comes with a "Choose game Data folder…" link.
- [x] Quest columns: "Furthest stage", "Stages done", with tooltips.
- [x] Accessibility: automation names on progress bars, lists, search boxes and pickers; chips and (i) icons take
      keyboard focus; the window title names the character and save.
- [x] Text contrast measured on the screenshots (WCAG ratio, darkest glyph pixel against background):
      muted text 7.2:1 light, 7.5:1 dark; muted text on a selected row was 4.4:1 in Dark, now 6.0:1;
      form IDs 5.4:1 light. All at or above 4.5:1.

## Review backlog (3 Dec 2026)

- [x] The "N of M stacks" and "N shown of M quests" notes ran off the right edge; the toolbars now wrap.
- [x] Long quest and item names ran into the next column; they now stop 12 px short and trim.
- [x] An owner with no name is shown outlined like other unnamed IDs.
- [x] With the lists hidden, the Character tab's bars stretched to the full width; its columns are capped.
- [x] Followers are named through the game's plugins.
- [x] A save whose header time is out of range says "Save time unreadable" instead of 1 Jan 0001.
- [x] Picking a character is rare, so the character list need not be so prominent (Richard, 3 Dec): the
      two side columns are gone; a character button and a save strip above the details replace them.

## Review backlog (5 Dec 2026): look and feel

From a review of whether the app looks like a modern native app (Richard, 5 Dec).

- [x] Inter was bundled and used everywhere; the system UI font is used instead.
- [x] Unicode ‹ › ▾ as icons; Fluent icons instead. ‹ › no longer stretch the bar's height or keep a grey fill when disabled.
- [x] Pure black Dark and pure white Light; Windows 11 base surfaces.
- [x] File menu inside the window on macOS; a native menu.
- [x] Shortcuts: Ctrl+O and Ctrl+F.
- [x] Health, Magicka and Stamina in the game's red, blue and green (Richard, 5 Dec), each at least 3:1 against its
      track in both themes (Light 3.7, 3.5, 3.8; Dark 3.4, 3.1, 3.9); level progress and skills in grey so blue means only Magicka.
- [x] An app icon: an iron-bound book with an Ingwaz rune, generic Norse motifs and nothing from the game
  (Richard chose it, 6 Dec). Source `src/EssExplorer.App/Assets/icon.svg`; `icon.ico` holds 16 to 256px.
- [x] Grey pill chips for perks, spells, favourites and locations read as a web dashboard; plain text in columns now.
      Alchemy keeps its effect chips, which carry known and unknown state. Perks by skill tree is still open.
- [x] (i) circles beside most headings: a muted Fluent info icon, full strength on hover or focus.
- [x] "(inferred)" written in brackets in many labels; one quiet mark now, a muted "≈" after the label (tooltip and
      screen-reader name "Inferred"), explained once in the status bar (Richard, 6 Dec). Tooltips and help text still
      say "inferred" in words.
- [x] "+N without a name" expanders are heavier than what they hide; a disclosure link with a chevron.
- [x] The status bar said the Data folder was missing three times and showed the full path. Now once, as the link
      "No game Data folder: choose…" whose tooltip says what is missing without it; the saves folder by name, full path
      in its tooltip (Richard, 6 Dec).
- [x] Stats was a grey slab across the window; tables sit on the surface. Stats was then one long column; it is now
      grouped in the game's categories (category numbers from the save, names from UESP's Misc Stats page) and the
      groups wrap side by side (Richard, 5 Dec).
- [x] Tables could not be sorted by a column: the Inventory sorts by Item, Count, Owner or Form ID (click again to reverse,
      a third time for its own order). `SortColumn` is reusable for the other tables.
- [x] Quests and Books sort by column (Richard, 6 Dec), with the Inventory's `SortColumn`. Stats are not sorted: they
      are grouped and ordered as in the game's menu.
- [x] Books had a whole "Skill book" column; a small up arrow before the title now (Richard, 6 Dec), said as ", skill
      book" to screen readers; "Skill books only" still filters.
- [x] The inventory is grouped as the game groups it (Weapons, Apparel, Potions, Scrolls, Food, Ingredients, Books, Keys,
      Misc), with each item's weight and base value from the game's files (Richard, 5 Dec). Column sorts apply within a
      group. Without a Data folder every item is under "Not known" and weight and value are blank; potions whose
      value the game works out are blank, and enchanted items and filled soul gems are worth more in the game.
      Player-made potions and poisons (created forms, listed by the save) are under Potions. Open: a potion record the
      game shows elsewhere, such as Camping Supplies, which UESP lists under Misc; the rule is not known.
- [x] Worn was a whole column; a dot in the accent colour before the name, as the game marks equipped items (Richard,
      5 Dec). The inventory counts items, as the game does, not "stacks".
- [x] Ten text tabs; a left navigation pane with icons (Richard chose this, 5 Dec), and Ctrl+Tab.
- [x] The details heading repeated the character button; gone, with Race in the facts and "Show in folder" in the
      File menu and the save's context menu.
- [x] Empty states sat in the top-left corner of an empty page. Now one centred look (`EmptyStateTemplate`): a title and
      why it is empty, for Changes with nothing to compare, Alchemy, Books, Map, and lists or searches that find nothing.
      The Quests journal is empty without a Data folder (it needs quest names); it says so and offers every quest record
      (Richard, 6 Dec).
- [x] The World tab's cleared locations and map markers were not linked to the Map (Richard, 5 Dec). With the Data
      folder, a cleared location is matched to its map marker through the location record's marker reference (LCTN
      MNAM), or else by the same name (inferred). The World tab shows a map button beside each matched place, which
      opens the Map with that marker ringed; the Map rings every cleared location's marker and can show only those.
      Without the Data folder nothing matches, since the save holds neither marker names nor most positions.

## Screenshots

```
ESS_SAVES=/path/to/Saves ESS_SCREENSHOTS=/tmp/shots dotnet test tests/EssExplorer.App.Tests --filter "FullyQualifiedName~Window_renders"
```

Writes each tab, each character's newest save, the character picker, and the dark theme.
