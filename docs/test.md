# Test — SuperGrouper 0.2.4.0

## Automated tests

Components that can be verified without a graphical interface are covered by
**xunit** automated tests in the `tests/SuperGrouper.Tests` project.

Running them:

```powershell
dotnet test SuperGrouper.slnx
```

Result of the last run: **113 tests passed, 0 failed, 0 skipped**
(count per test case, including `[Theory]` variants).

The tests do not use parallelization (the state of `ConfigService` is shared) and
each test that touches configuration or files uses dedicated temporary folders.

### Coverage by area

| Area | Test class | What it verifies |
|------|------------|------------------|
| Persistence | `ConfigServiceTests` (20) | Settings/layout round-trip; recovery from corrupted files (with and without backup); empty file; backup rotation (max 5); migration (removal of malformed panes, version normalization); export/import with validation (corrupted JSON, newer version, empty folder); atomic save with no leftover temporary files; item overrides, search-bar and single-click options persistence |
| Sorting and filtering | `PaneSorterTests` (10) | Sorting by name/type/date/size/manual, ascending and descending; immutability of the original collection; filtering by name or path, case-insensitive, empty query |
| Hotkeys | `HotkeyParseTests` (17 cases) | Parser for valid combinations (letters, digits, F1–F12, Space, Tab, combined modifiers, upper/lowercase, spaces); invalid combinations (no modifier, unknown key, empty) |
| Pane items | `PaneItemTests` (22 cases) | Readable size formatting (B/KB/MB/GB, system culture); reference existence checks (file, directory, missing) **without ever modifying the original files**; URL recognition; name and extension; icon size per view mode; independence of the configuration copy; custom name/icon/scale (persistence, reset, startup restore) |
| Localization | `LocalizationTests` (7) | Loading IT/EN catalogs; language switching; system language; fallback to English for unknown languages; unknown key → returns the key; key parity between the two catalogs |
| File operations | `FileOperationTests` (16 cases) | Copy leaves the source intact, move removes it, directory trees are copied recursively; refusals: same source/destination, a directory inside itself, an existing destination (both files survive); a failed copy leaves no temporary remnants; a cancelled token touches nothing; links/reparse points are refused; the depth limit stops runaway trees; `IsSubPath` containment (case-insensitive, prefix is not containment) |
| Monitors and DPI | `MonitorDipTests` (6) | Physical pixels → WPF DIP conversion at 125%/150% and at 96 dpi; work area excludes the taskbar (in DIP); fallback to bounds when the work area is missing; clamping keeps a window inside the work area, on scaled monitors and for windows larger than the monitor |
| Colors | `ColorComparisonTests` (8 cases) | Theme-default comparison ignores the alpha channel (`#AARRGGBB` vs `#RRGGBB`), distinguishes different colors, handles empty/null |

### Reference to the specification criteria (§19)

The automatically verifiable criteria covered by these tests:

1. Configuration save/load (round-trip) ✔
2. Recovery from corrupted files ✔
3. Backup and rotation ✔
4. Version migration ✔
5. Export/import with validation ✔
6. Atomic save ✔
7. Sorting (all fields, both directions) ✔
8. Filtering/search ✔
9. Hotkey parser (valid and invalid) ✔
10. Reference existence checks without touching files ✔
11. Size formatting ✔
12. URL recognition ✔
13. View mode → icon size mapping ✔
14. Localization (catalogs, fallback, key parity) ✔
15. Independence of configuration duplication ✔
16. No permanent deletion in the tested paths ✔
17. Copy/move on real files never damages the source, leaves no remnants on
    failure and refuses dangerous destinations ✔
18. Multi-monitor / DPI: pixel↔DIP conversion and clamping inside the work area ✔
    (the physical placement on a scaled display still requires manual checking)
19. Directory panes with thousands of entries: the listing is bounded and
    cancellable (the limit itself is verified by inspection, not by a test)

## Manual tests (not automatable in this environment)

The development environment does not allow full graphical verification (interaction with
the desktop, tray, global hotkeys, multi-monitor). The following points require
manual verification on Windows 10/11 and are accompanied by the procedure:

| #   | Feature               | Manual procedure                                                                                                                                                                                                                                         |
| --- | --------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | Desktop integration   | Start the app: panes must live on the desktop, behind windows, absent from taskbar/Alt+Tab; Win+D temporarily hides them and "Show all panes" (tray or hotkey) restores them                                                                           |
| 2   | Integration fallback  | Check the log (`%APPDATA%\SuperGrouper\debug.log`): without a desktop host the app must declare the alternative mode and panes remain normal windows                                                                                                     |
| 3   | Explorer restart      | Restart `explorer.exe`: the integration must restore itself (periodic check)                                                                                                                                                                              |
| 4   | Drag & drop           | Drag files/folders/shortcuts/URLs into a virtual pane; double click: opening with standard behavior                                                                                                                                                        |
| 5   | Directory pane        | Create a pane on a folder; modify the folder from Explorer: the pane updates; test an unreachable UNC path → "unavailable" state without blocking                                                                                                       |
| 6   | Navigation            | Back/Forward/Up/path/"Open in Explorer"                                                                                                                                                                                                                    |
| 7   | View and sorting      | Change view (small/medium/large icons/list) and sorting; selection is exclusive (only one active item at a time); verify filtering search                                                                                                                 |
| 8   | Personalization       | Colors (hex code and clickable palette), transparency with real-time preview, icons, fonts, corners, borders, names; OK saves, Cancel restores; verify persistence after restart                                                                      |
| 9   | Collapsible panes     | Click mode, startup state (open/closed/last recorded), bar returns to its original position                                                                                                                                                            |
| 10  | Multi-monitor         | Move panes between monitors, mixed DPI, disconnect a monitor → relocation; resolution change                                                                                                                                                             |
| 11  | Tray                  | All menu entries; closing the settings window does not terminate the app                                                                                                                                                                                  |
| 12  | Global hotkeys        | Show/hide and bring to front; conflicts → warning and change                                                                                                                                                                                              |
| 13  | Auto-start            | Enable from settings, verify HKCU Run, restart the session                                                                                                                                                                                                |
| 14  | Single instance       | Start a second instance: the existing instance must activate (show/restore signal)                                                                                                                                                                        |
| 15  | Themes                | Light/dark/auto with system theme change                                                                                                                                                                                                                  |
| 16  | Languages             | IT/EN/system; verify that no string is in the code (JSON catalogs)                                                                                                                                                                                        |
| 17  | Internal reordering   | In a virtual pane drag an icon onto another: the position changes and persists after restart (automatic switch to manual sorting); in directory panes reordering is not active                                                                        |
| 18  | Closed chest icon     | The EXE and the tray icon show the closed chest; a closed pane returns to the simple title bar (a click on the bar reopens it, dragging it moves it; after restart the pane size is the saved one)                                                     |
| 19  | Icon deletion         | Right click on an icon → "Delete" (or Del key with icon selected): confirmation required; in the virtual pane only the reference is removed (the file stays on disk); in the directory pane the item goes to the Recycle Bin (recoverable) |

| 20  | Scaled display        | On a monitor at 125% or 150%: panes must stay inside the visible area, never below the taskbar, and a pane near the bottom edge must expand upwards                                                                                                   |
| 21  | Very large directory  | Point a directory pane at a folder with tens of thousands of entries: the pane stays responsive, lists the first items and shows the "very large directory" notice                                                                                      |
| 22  | Modal dialogs         | From a pane on the desktop layer open Rename/Add files/Customize: the dialog must appear above the application windows and the pane must be interactive again after closing it                                                                        |
| 23  | Drop feedback         | Drop files from Explorer onto a directory pane where some names already exist: the summary (processed / skipped / failed) must be shown                                                                                                                 |

> **Honesty note**: for version 0.2.4.0, the Release build and the 113 automated
> tests were run with positive results. The manual tests in the table above were
> **not** all run in an automated environment and remain to be verified on a
> Windows machine with an interactive desktop.