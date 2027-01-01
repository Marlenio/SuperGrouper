# SuperGrouper

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
![AI Assisted](https://img.shields.io/badge/Development-AI_Assisted-purple)

**Version 0.2.4.0** — A pane-based desktop organizer for Windows.

SuperGrouper lets you organize the desktop into persistent panes that live
on the desktop itself (behind windows, above the wallpaper), containing
references to files, folders, shortcuts and URLs, or the real content of a
directory (local, network, UNC or synced cloud).

---

## Features (0.2.4.0)

- **Two types of pane**
  - *Virtual*: contains only references to content; the original files are
    never duplicated, moved or deleted. The same resource can appear
    in multiple panes.
  - *Directory pane*: shows the real content of a local, network, UNC or cloud
    directory, with automatic updates (FileSystemWatcher +
    periodic updates + manual). It does not hang if the network is unreachable.
    Enormous directories are listed up to a bounded number of entries, with a
    notice, so the interface always stays responsive.
- **Desktop integration**: panes live on the desktop layer (just above the
  Progman/WorkerW host window), absent from the taskbar and Alt+Tab, and usable
  with Win+D. Alternative fallback mode if direct integration is not available.
- **Pane management**: create, rename, delete, duplicate, move, resize,
  lock; title bar, context menu, scrollbar, optional snap.
- **Drag & drop**: files, folders, shortcuts, URLs. Double-click opens with the
  standard Windows behavior.
- **Internal reordering**: dragging an icon onto another moves it to the new
  position (virtual panes switch to manual ordering).
- **Item customization (virtual panes)**: rename the label (the original file
  is never touched), custom icon (.ico or image) and icon scale from 50% to
  300%, with one-click restore of the default icon.
- **Navigation** in directory panes: Back/Forward/Up, path,
  "Open in Explorer".
- **View**: small/medium/large icons/list; sort by name, type, date,
  size or manual (ascending/descending); filtering search.
- **Per-pane customization**: colors, transparency, icon and
  font size, rounded corners, show/hide names and borders. Light/dark/auto theme.
- **Collapsible panes**: compact mode (title bar only), expansion on
  click, configurable startup state (open, closed, or last recorded).
  A pane near the taskbar expands upward when it does not fit below; the bar
  returns to its original position when compacting (flush with the taskbar
  if the pane was resting on it).
- **Quick search**: optional bottom search bar per pane (filter by name);
  it can be disabled from the Customize dialog.
- **Single-click launch**: optional per-pane mode (Customize dialog) that
  opens items with one mouse click instead of a double click.
- **Multi-monitor**: detection, per-monitor DPI, associated monitor saved,
  relocation if the monitor is disconnected, off-screen protection.
- **System tray icon** with a full menu.
- **Customizable global hotkeys** (show/hide all; bring to front).
- **Persistence** in `%APPDATA%\SuperGrouper\` with versioned JSON, migrations,
  atomic saving, automatic backups and export/import.
- **Auto-start** (HKCU Run, without administrator privileges) and
  **single instance** per user.
- **Interface in Italian and English**, selectable from the settings.
- **No telemetry**, no automatic connections, no unauthorized
  downloads. Deleting a pane or a reference never touches the
  original files; this version does not include any permanent deletion.

## Requirements

- Windows 10 or Windows 11 (x64).
- No administrator privileges required.

Two distribution variants are available:

| Variant | Archive | Runtime |
|---------|---------|---------|
| Self-contained | `SuperGrouper_0.2.4.0_Windows_x64.zip` (~67 MB) | None: the .NET 10 runtime is included |
| Without runtime | `SuperGrouper_0.2.4.0_Windows_x64_no_runtime.zip` (~0.2 MB) | Requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) |

## Installation

1. Extract the zip of the desired variant into a folder of your choice.
2. Run `SuperGrouper.exe`.

With the *without runtime* variant, if the .NET 10 Desktop Runtime is not installed,
Windows shows a message with the link to download it.

## Running from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Build
dotnet build SuperGrouper.slnx -c Release

# Automated tests
dotnet test SuperGrouper.slnx

# Publishing: self-contained zip, no-runtime zip and source zip
.\publish.ps1
```

## Project structure

```
SuperGrouper/
├── SuperGrouper.slnx            # Solution (.slnx format, .NET 10)
├── publish.ps1                  # win-x64 publishing script (self-contained, no runtime, sources)
├── src/SuperGrouper/            # WPF application (MVVM)
│   ├── Models/                  # Configuration models and enums
│   ├── Services/                # Desktop integration, config, icons, hotkeys, etc.
│   ├── ViewModels/              # ViewModels (MVVM)
│   ├── Views/                   # WPF windows
│   └── Resources/Strings/       # IT/EN localization catalogs (JSON)
├── tests/SuperGrouper.Tests/    # Automated tests (xunit)
└── docs/                        # Architecture, manual, tests, limitations
```

## Application data

Data is stored in `%APPDATA%\SuperGrouper\`:

| File | Content |
|------|---------|
| `settings.json` | General settings (versioned) |
| `layout.json` | Pane list and state (versioned) |
| `debug.log` | Log with automatic rotation |
| `backup/` | Automatic backups of the last 5 saves |

## Documentation

- [Architecture](docs/architecture.md)
- [User manual](docs/user-manual.md)
- [Tests](docs/test.md)
- [Known limitations](docs/limitations.md)
- [Changelog](CHANGELOG.md)

## Third-party assets

- The "closed toolbox" icon (EXE and system tray icon) is derived from
  [Twemoji](https://github.com/twitter/twemoji) (🧰 toolbox, U+1F9F0), © Twitter,
  Inc. and contributors, distributed under the
  [CC-BY 4.0](https://creativecommons.org/licenses/by/4.0/) license.

## AI-Assisted Development

SuperGrouper was developed with the assistance of Artificial Intelligence (AI).

AI tools were used to support software design, source code generation, debugging, and documentation.

## License

Apache License 2.0 — see [LICENSE](LICENSE).