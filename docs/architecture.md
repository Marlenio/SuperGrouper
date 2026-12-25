# Architecture — SuperGrouper 0.2.1.1

## Overview

SuperGrouper is a WPF application for Windows 10/11 (x64) that creates persistent
panes on the desktop. The architecture follows the **MVVM** (Model–View–ViewModel)
pattern and relies on Win32 APIs for desktop integration, global hotkeys
and system tray icons.

- **Language/runtime**: C# on .NET 10 (LTS), `net10.0-windows`.
- **UI**: WPF; WinForms is used only for `NotifyIcon` (tray icon).
- **Persistence**: versioned JSON files in `%APPDATA%\SuperGrouper\`.
- **Distribution**: self-contained win-x64 executable, with no runtime
  required and no administrator privileges.

## Layers

```
┌─────────────────────────────────────────────────────────────┐
│ Views (WPF XAML)                                            │
│   PaneWindow, PaneSettingsDialog, SettingsWindow, About...  │
├─────────────────────────────────────────────────────────────┤
│ ViewModels                                                  │
│   MainViewModel, PaneViewModelBase,                         │
│   VirtualPaneViewModel, DirectoryPaneViewModel,             │
│   PaneItemViewModel                                         │
├─────────────────────────────────────────────────────────────┤
│ Services                                                    │
│   ConfigService, Logger, LocalizationService,               │
│   DesktopHostService, MonitorService, IconCacheService,     │
│   DirectoryMonitorService, HotkeyService, TrayService,      │
│   AutoStartService, ThemeService, SingleInstanceSignal,     │
│   ShellInterop (P/Invoke)                                   │
├─────────────────────────────────────────────────────────────┤
│ Models                                                      │
│   PaneConfig, LayoutConfig, SettingsConfig, enum            │
└─────────────────────────────────────────────────────────────┘
```

## Desktop integration

`DesktopHostService` implements attaching panes to the desktop:

1. It retrieves the `Progman` window (Explorer's desktop).
2. It sends the special message `0x052C` with magic `0x052C0525` to make
   Explorer create the `WorkerW` window (the desktop's "background" layer).
3. It locates the `SHELLDLL_DefView` / `WorkerW` window to use as the host.
4. Each pane window is made `WS_EX_TOOLWINDOW` (absent from the taskbar and
   Alt+Tab) and positioned in the z-order immediately above the host
   (`SetWindowPos` with Progman/WorkerW as the reference): above the background,
   behind application windows.

> **Why not `SetParent`**: WPF windows with `AllowsTransparency` are
> "layered" and DWM does not compose them as child windows of Progman/WorkerW
> (they would remain invisible even though Win32 considers them "visible"). The
> managed top-level z-order achieves the same visual result while preserving
> rounded corners and transparency.

A watchdog timer (5 s) checks that the host is still valid (for example after
an Explorer restart) and, if needed, re-enables the integration. If direct
integration is not available, panes remain normal windows (fallback mode) and the
"bring to front" command temporarily puts them on top.

> **Note**: no DLL injection and no invasive shell modification is used;
> only standard Windows messages and windows are used.

## Multi-monitor and DPI

`MonitorService` lists monitors via `EnumDisplayMonitors` + `GetMonitorInfo`
and reads the DPI per monitor with `GetDpiForMonitor`. Each pane saves its own
`MonitorId`; on restore the position is reconciled with the current monitor
and, if the monitor is no longer present, the pane is relocated to the primary
monitor (off-screen protection).

## Persistence and migrations

`ConfigService` manages `settings.json` and `layout.json`:

- **Versioned JSON**: every file has a `Version` field; migrations
  (`MigrateSettings`, `MigrateLayout`) normalize data from previous versions
  and discard malformed entries.
- **Atomic saving**: writes to a temporary file and replaces the final one
  (`File.Replace`), so a crash does not leave corrupted files.
- **Backup**: before every replacement a backup is created in `backup/`, with
  rotation (at most 5 copies).
- **Recovery**: if the main file is corrupted, the latest backup is restored;
  if no backup exists, the default values are used.
- **Export/Import**: manual copy of the configuration files with version
  validation (a file from a newer version is rejected).

## Localization

`LocalizationService` loads the catalogs `Resources/Strings/{it,en}.json` (no
strings in the source code) and exposes an observable facade (`Loc`) used in
XAML bindings. The language can be "it", "en" or "system"; missing keys
fall back to English and, ultimately, to the key itself.

## Icons

`IconCacheService` obtains icons from Windows' native associations
(`SHGetFileInfo`) with an LRU cache (512 entries) and asynchronous loading (max 4
concurrent operations), off the UI thread.

## Monitored directories

`DirectoryMonitorService` uses `FileSystemWatcher` (with debounce) plus a
periodic timer to update directory panes. Errors (for example an unreachable
network) are handled without blocking the interface: the pane reports the
"unavailable" state and retries.

## Global hotkeys

`HotkeyService` registers hotkeys with `RegisterHotKey` and intercepts them via
`WM_HOTKEY`. The parser (`TryParseCombo`) validates combinations and reports
conflicts, allowing them to be changed from the settings.

## Performance

- Directory scanning and icon loading off the UI thread.
- Asynchronous updates; no high-frequency polling.
- Icon cache; handle and watcher management with `Dispose`.
- Logging with automatic rotation; centralized exception handling.

## Extensibility (plugins)

The service-based architecture with interfaces and the centralized localization
system are designed to allow, in future versions, the addition of plugins and new
pane types, without invasive changes to the existing layers.