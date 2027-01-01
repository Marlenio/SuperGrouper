# User Manual — SuperGrouper 0.2.4.0

## Introduction

SuperGrouper organizes the desktop into persistent **panes**. Panes live on the
desktop (behind windows, above the wallpaper) and do not appear in the taskbar.
Win+D temporarily hides them: to bring them back, use "Show all panes" from the
tray or the dedicated global hotkey.

There are two types of pane:

- **Virtual pane**: contains *references* to files, folders, shortcuts and
  URLs. The original files are never duplicated, moved or deleted; the same
  resource can appear in multiple panes.
- **Directory pane**: shows the *actual content* of a directory
  (local, network, UNC or cloud). It updates automatically when the files
  change.

> **Important**: deleting a pane or a reference never deletes the original
> files. This version does not include any permanent deletion.

## Create a pane

1. Right-click the SuperGrouper icon in the system tray
   (near the clock).
2. Choose **New virtual pane** or **New pane from directory**.
3. For a directory pane, select the desired folder.

The new pane appears on the desktop.

## Manage panes

- **Move**: drag the title bar.
- **Resize**: drag the bottom-right corner.
- **Rename / Duplicate / Delete / Lock**: context menu (right-click on the
  title bar).
- **Lock**: prevents accidental moving and resizing.

## Add content to a virtual pane

- Drag files, folders, shortcuts or URLs from the desktop (or from Explorer)
  into the pane.
- **Reorder** the icons inside it: drag an icon and drop it on
  another to move it to that position; the virtual pane then switches
  to manual ordering (the choice is saved).
- Double-click an item: it opens with the standard Windows behavior.

## Customize an icon (virtual panes)

Right-click an icon in a virtual pane:

- **Rename**: changes only the label shown in the pane; the original file
  or URL is never touched (leave the name empty to restore the original).
- **Change icon…**: choose a `.ico` or image file (PNG, JPG…) to display
  instead of the system icon.
- **Icon size**: scale the icon from 50% to 300% relative to the pane's
  icon size; **Restore default icon** removes custom icon and scale.

## Quick search

The bottom bar of a pane filters its icons by name as you type. It can be
hidden per pane from **Customize** ("Show search bar"); hiding it clears
any active filter.

## Single-click or double-click

By default items open with a **double click**. From **Customize** you can
enable **"Open items with one click"** per pane: a single click launches
the item. Dragging icons (reordering) is unaffected, and a double click
never launches the same item twice.

## Collapsible panes and the taskbar

A pane reduced to its title bar expands downward; if it would not fit
above the taskbar, it expands **upward** instead, and the bar returns to
its original position when compacting again.

## Delete icons inside a pane

Right-click an icon and choose **Delete** (or select the icon and
press the **Del** key). In both cases a confirmation is requested:

- in **virtual panes** only the reference is removed from the pane: the
  original file is never touched;
- in **directory panes** the item is moved to the
  **Recycle Bin** (so it can be recovered): SuperGrouper does not perform
  permanent file deletions. On locations without a Recycle Bin (network shares,
  UNC paths, some cloud or removable drives) the deletion is **refused** with a
  message: copy the item to a local drive first, then delete it there.

## Directory panes

- The navigation bar lets you go back, forward, to the parent folder
  and open the folder in Explorer.
- The content updates by itself; a manual refresh is also available
  from the context menu.
- If the directory is on an unreachable network, the pane reports that it is
  unavailable and retries without freezing.
- Very large directories are listed up to a limit (10,000 entries) and the pane
  shows a notice: this keeps the interface responsive. Use Explorer for a full
  browse of a folder that big.
- Dropping files from Explorer asks once whether to **copy** (Yes) or **move**
  (No). Items whose name already exists in the folder are never overwritten:
  after the operation a summary reports how many were processed, skipped and
  failed.

## View and sorting

From the pane's context menu you can:

- change the **view**: small, medium or large icons, or list. The selection is
  exclusive: only one size is active at a time;
- **sort** by name, type, date, size or manually, in ascending
  or descending order;
- use **search** to filter the visible items.

## Customize a pane

From the context menu → **Customize**:

- background, title and border colors: in addition to the hex code, under each
  field a **palette** of clickable swatches is available to pick the shade
  with the mouse;
- background transparency, with **real-time preview** on the pane while
  you move the slider;
- icon and font sizes;
- rounded corners, borders, show/hide file names.

Changes are previewed on the pane while you work in the dialog; **OK**
confirms and saves them, **Cancel** (or Esc) discards them and restores the
previous values.

## Collapsible panes

A pane can be collapsed and expanded again with a **click** on the title
bar (compact mode "Title bar click") or with the **▸ button** on the bar
(compact mode "Manual").

When collapsed, the pane returns to the **simple bar** showing the title
(pane name and ▸ button): a click on the bar reopens it, and dragging
the bar moves it.

From **Customize** you can also choose the **startup state** of the pane:
always open, always closed, or the last recorded state (default).

## General settings

From the system tray icon menu → **Settings**:

- **Language**: Italian, English or system language.
- **Theme**: light, dark or auto.
- **Snap**: snapping between panes while moving.
- **Hotkey**: global shortcuts for show/hide and bring to front.
- **Auto-start**: launches SuperGrouper at Windows sign-in.
- **Directory refresh**: interval of the periodic refresh.
- **Export / Import configuration**: save or restore the configuration.

## Global hotkeys

- **Show/hide all panes** (default `Ctrl+Alt+G`).
- **Bring to front** (default `Ctrl+Alt+F`).

The key combinations are customizable from the settings; if a combination is
invalid or conflicting, the app warns you and lets you change it.

## System tray icon

The system tray icon menu contains: create pane (virtual/directory),
show/hide all, lock/unlock all, settings, export/import
configuration, about and exit. Closing the settings window does not
quit the application.

## Where data is stored

`%APPDATA%\SuperGrouper\`:

- `settings.json` — general settings;
- `layout.json` — list and state of the panes;
- `debug.log` — log (with rotation);
- `backup\` — automatic backups of the last 5 saves.

## Troubleshooting

- **The panes are no longer on the desktop**: restart SuperGrouper from the
  system tray icon; the desktop integration is restored when Explorer restarts.
- **A directory pane shows as "unavailable"**: the directory (possibly on a
  network) is unreachable; the pane retries automatically.
- **Configuration to restore**: use **Import configuration** from the
  system tray icon menu, selecting a previous export folder.