# Changelog

All notable changes to this project are documented in this file.

## [0.2.4.0] - 2027-01-01

A hardening release: the whole source base was reviewed line by line and every
finding was fixed. It also absorbs the work that was briefly numbered **2.3.0**
— a wrong version number, and that release was never published. What changes is
not how the application looks, but what happens on a scaled display, a huge
directory, a network share or a crash.

### Fixed

- **Configuration safety**: saves are serialized on the UI thread and written on a
  background worker with per-file locking, `Flush(flushToDisk)`, timestamped
  backups, a last-known-good snapshot and per-file recovery; a file written by a
  newer version is never overwritten, orphan `.tmp` files are cleaned up, imports
  are validated before anything is written, shutdown waits for the last write, and
  a reload that would empty the desktop is confirmed first.
- **Scaled displays (DPI)**: monitor rectangles (physical pixels) are converted to
  WPF units before being compared, so on a display at 125% or 150% panes stay
  inside the visible area and the upward expansion triggers correctly.
- **Drag & drop**: `DoDragDrop` is guarded against COM failures, reordering is
  offered only between items of the same pane, external drops respect the pane
  lock, and a drop that skips existing files now reports how many items were
  processed, skipped or failed.
- **Modal dialogs**: the pane is raised above the application windows while a
  dialog is open (otherwise the interface looked frozen behind other windows) and
  restored afterwards; the rename dialog now really focuses the text box.
- **Directory panes**: enormous directories are listed up to a limit with a
  visible notice instead of hanging, enumeration is cancellable, directory
  loading is generation-based so a navigation during a load is never lost, and
  copy/move operations are asynchronous, honour cancellation and refuse runaway
  directory trees and links.
- **Settings**: numeric fields are validated and reported instead of being
  silently replaced with defaults; auto-start is applied only after the settings
  are really accepted; a rejected shortcut no longer leaves the application
  without any hotkey; theme defaults keep their alpha channel so customized
  panes keep following theme changes.
- **Pane behavior**: positioning and off-screen protection, context-menu
  behavior, exclusive selection in the menus (only one entry checked at a time),
  the customization dialog restoring the original values on Cancel/Esc, and
  icon scaling updates.
- **Integration and resources**: the desktop-layer placement verifies its own
  success and retries against Progman, the window frame is refreshed after the
  style change, `explorer` process handles are released, the file watcher uses a
  64 KB buffer and rearms itself with backoff after an error, the instance guard
  uses the session namespace (no privilege required) and survives a failing
  callback, the icon cache uses correct keys, caches failures too and loads
  custom images from a stream so paths containing `#` or `%` work, and the logger
  reports inner exceptions and recovers from a failed rotation.

### Added

- Long path support (`longPathAware`) in the application manifest.
- Regression tests for configuration validation, asynchronous flushing and WPF
  window creation, plus 31 new tests covering copy/move safety, reparse points,
  DPI conversion, monitor clamping and color comparison: the Release suite now
  contains **113 passing tests**.

## [0.2.2.0] - 2027-01-01

### Added

- Per-pane **startup state** option in the Customize dialog: the pane can
  start open, closed, or in the last recorded state (default).

### Changed

- Removed the **"Mouse hover" compact mode** and its related options
  (auto-collapse on mouse leave, expand/collapse delays). Panes saved with
  the legacy hover mode in older layouts are normalized to the click mode
  on load.

## [0.2.1.1] - 2026-12-25

### Added

- Per-pane option **"Open items with one click"** in the Customize dialog:
  items launch with a single mouse click instead of a double click
  (drag-to-reorder is unaffected; a double click never launches the same
  item twice).

## [0.2.1.0] - 2026-12-25

Reliability, taskbar-aware collapsible panes and per-item customization.

### Added

- Item customization in virtual panes (context menu on the icon):
  **Rename** (label only, the original file is never touched),
  **Change icon…** (.ico or image file), **Icon size** from 50% to 300%
  relative to the pane's icon size, and one-click **Restore default icon**.
  Customizations are stored in `layout.json` (`ItemOverrides`), backward
  compatible with older files, and survive restarts, pane duplication
  and export/import.
- Per-pane option **"Show search bar"** in the Customize dialog; hiding
  the bar clears any active filter so items never disappear silently.
- Icons are centered in the pane content area.
- Thin scrollbars (8 px, no arrows) in panes and dialogs.
- Work-area awareness: panes never rest below the taskbar; a pane close
  to the taskbar expands **upward** when it does not fit below, and the
  compact bar returns to its original position (flush with the taskbar,
  0 px, when the pane was resting on it).

### Fixed

- Reliability fixes from a full code review (20 items), among them:
  single-instance bring-to-front always runs on the UI thread; the
  directory watcher is released before re-arming (no leaked handles or
  duplicate events); debounce timers get a single handler; import
  validates everything before writing (no partial import); queued async
  writes are flushed before an import replaces the files; unobserved
  task exceptions are logged; the tray menu follows language changes;
  hotkeys are re-registered after an import.
- A pane saved closed near the screen edge no longer restarts far from
  the edge (restore clamps with the bar height, not the expanded height).
- The compact bar no longer stays at the top after expand/collapse when
  the pane had expanded upward.
- Log messages and import result messages are now in English
  (interface strings remain localized through the IT/EN catalogs).

### Security

- Renaming or customizing an item never modifies the original file;
  still no permanent deletion of files in this version.

## [0.1.0] - 2026-06-21

First public release of SuperGrouper.

### Added

- Persistent desktop panes with native integration (Progman/WorkerW) and
  fallback mode; absent from the taskbar and Alt+Tab; working with Win+D.
- **Virtual** panes (references only, never duplicating/moving files) and
  panes **associated with a directory** (real local/network/UNC/cloud
  content with automatic updates via FileSystemWatcher, periodic and manual).
- Create, rename, delete, duplicate, move, resize and lock panes; title
  bar, context menu, scrollbar, optional snap.
- Drag & drop of files, folders, shortcuts and URLs; opening with the
  standard Windows behavior; forward/back/up navigation and "Open in Explorer".
- Deleting icons inside panes (right click or Del key): in virtual panes
  it removes only the reference, in directory panes it moves the item to
  the Recycle Bin. Always with confirmation; no permanent deletion.
- Icon views (small/medium/large) and list; sorting by name, type, date,
  size and manual; filtering search.
- Per-pane customization (colors, transparency, icons, fonts, corners,
  borders, names) and light/dark/auto themes.
- Collapsible (compact) panes with click or hover expansion and
  configurable delays.
- Multi-monitor support with per-monitor DPI, position restore and
  off-screen protection.
- System tray icon with a full menu.
- Application icon (EXE) and tray icon: closed chest
  (Twemoji 🧰 sample, CC-BY 4.0). A closed pane returns to the simple
  title bar: clicking the bar reopens it, dragging it moves it.
- Manual reordering of icons inside the pane via drag & drop
  (dragging an icon onto another switches the virtual pane to manual ordering).
- Two customizable global hotkeys (show/hide; bring to front).
- Versioned JSON persistence with migrations, atomic saving, automatic
  backups and configuration export/import.
- Auto-start (HKCU Run) and single instance per user.
- Italian and English interface with a centralized localization system.
- Automated tests (xunit) for the components verifiable without a GUI.
- Log with automatic rotation; centralized exception handling.

### Fixed

- Panes visible on the desktop: attachment via z-order above the host
  window instead of `SetParent` (transparent windows are not composed as
  children of Progman/WorkerW). Win+D hides them temporarily; restore
  happens via "Show all panes" or the dedicated hotkey.
- "Empty pane" message overlapped in virtual panes (binding to a
  property missing in the view model).
- OK button of the customization window not responding
  (exception in background color parsing with the alpha channel).
- Background opacity now previewed in real time on the pane; cancelling
  the dialog restores the original values.
- Clickable color swatch palette under each color field of the
  customization window.
- Exclusive selection in the view mode and sort field
  (only one active entry at a time in the context menu).
- A pane saved closed now starts correctly as the chest icon: previously
  the content stayed visible inside the icon (the scrollbar arrow
  appeared as a white box) and blocked the clicks for reopening.
- The saved size of a pane is no longer overwritten with the closed-icon
  size (56 px) while saving the layout; the save no longer re-triggers itself.
- The closed-chest icon now really disappears when the pane is open: the
  visibility converter returned a bool for a Visibility property, the
  binding failed and the icon stayed above the content, also blocking
  clicks on the close button.

### Security

- Deleting a pane or a reference never touches the original files.
- No permanent deletion of files in this version.
- No telemetry, no automatic connections, no unauthorized downloads.

### Excluded from this version (planned for future versions)

- Automatic organization rules, multiple tabs, dynamic panes, multiple
  profiles, launching app groups, authentication-based protection,
  synchronization between PCs, auto-update, enterprise management, plugins.
