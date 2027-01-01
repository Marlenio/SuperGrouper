# Known limitations — SuperGrouper 0.2.4.0

## Desktop integration

- Direct integration (panes placed on the desktop layer, above
  Progman/WorkerW) depends on the behavior of `explorer.exe`: after a shell
  restart, restoration is automatic but may take a few seconds
  (periodic check every 5 s).
- Panes are top-level windows (required for transparency): Win+D temporarily
  hides them. To make them reappear, use "Show all panes" from the
  tray, the "Show/hide all panes" hotkey, or "Bring panes to front".
- With third-party shells or non-standard configurations, the integration
  may not be available: the app falls back to **fallback mode**
  (normal windows, with a "bring to front" command). No DLL
  injection or invasive shell modification is used.
- Some fullscreen applications (games, videos) may temporarily hide
  the panes: this is the expected behavior of "virtual" desktops.

## Directory panes

- Monitoring uses `FileSystemWatcher` without subfolders: changes to
  subfolders do not trigger updates (periodic and manual
  refresh is available).
- Unreachable network directories: the pane reports "unavailable" and
  retries; there is no offline queue of contents.
- Synchronized cloud directories (e.g. OneDrive): "online-only" files may
  need to be downloaded before being listed with their real size.
- A directory pane lists at most **10,000 entries**: beyond that the listing is
  truncated and the pane shows a notice, instead of spending minutes and memory
  on a collection nobody can scroll through.
- Deleting from a directory pane always goes through the **Recycle Bin**. Where
  the Recycle Bin does not exist (network shares, UNC paths, some cloud or
  removable locations) the deletion is **refused** rather than performed
  permanently: copy the item to a local drive first, then delete it there.
- Recursive copy refuses links/reparse points and directory trees deeper than
  64 levels, to avoid copying a folder into itself.

## Interface

- This version does not include: automatic organization rules, multiple
  tabs, dynamic panes, multiple profiles, launching app groups,
  authentication-based protection, synchronization across PCs, auto-update,
  enterprise management, or plugins (however, the architecture is designed to support them).
- Search filters the visible items in the pane; it is not a
  full-text search within file contents.
- Icons use Windows' native associations with caching; per-item custom
  icons (.ico or image files) can be set from the item's context menu.

## Hotkeys

- Global hotkeys are registered at the system level: any conflicts with
  other applications are reported and the combination can be changed
  from the settings, but there is no automatic conflict resolution.

## Platform

- Windows 10/11 x64 only. No ARM support in this version.
- Requires .NET 10 for development; the published executable is self-contained.

## Data and security

- Deleting a pane or a reference never touches the original files;
  this version has **no** internal Recycle Bin and no permanent deletion:
  this is a safety choice, not an omission.
- Configuration backups are limited to the last 5 saves.
- The log (`debug.log`) does not contain any private content of the user's files;
  it only records technical events of the application.