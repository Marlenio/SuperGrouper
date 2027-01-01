using System.Drawing;
using System.Windows.Forms;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Services;

/// <summary>
/// Icon in the Windows notification area with the context menu
/// (new virtual pane/directory, show/hide, lock/unlock,
/// settings, export/import, about, exit).
/// Closing the settings window does not terminate the application
/// (ShutdownMode = OnExplicitShutdown).
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly MainViewModel _main;
    private NotifyIcon? _notifyIcon;
    private ContextMenuStrip? _menu;

    public TrayService(MainViewModel main)
    {
        _main = main;
    }

    public void Initialize()
    {
        var menu = new ContextMenuStrip();

        AddItem(menu, "Tray_NewVirtualPane", (s, e) => _main.Dispatcher.Invoke(_main.CreateVirtualPane));
        AddItem(menu, "Tray_NewDirectoryPane", (s, e) => _main.Dispatcher.Invoke(_main.CreateDirectoryPane));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_ShowAll", (s, e) => _main.Dispatcher.Invoke(_main.ShowAllPanes));
        AddItem(menu, "Tray_HideAll", (s, e) => _main.Dispatcher.Invoke(_main.HideAllPanes));
        AddItem(menu, "Tray_LockAll", (s, e) => _main.Dispatcher.Invoke(_main.LockAllPanes));
        AddItem(menu, "Tray_UnlockAll", (s, e) => _main.Dispatcher.Invoke(_main.UnlockAllPanes));
        AddItem(menu, "Tray_BringToFront", (s, e) => _main.Dispatcher.Invoke(_main.BringPanesToFront));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_Settings", (s, e) => _main.Dispatcher.Invoke(_main.OpenSettings));
        AddItem(menu, "Tray_Export", (s, e) => _main.Dispatcher.Invoke(_main.ExportConfiguration));
        AddItem(menu, "Tray_Import", (s, e) => _main.Dispatcher.Invoke(_main.ImportConfiguration));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_About", (s, e) => _main.Dispatcher.Invoke(_main.ShowAbout));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_Exit", (s, e) => _main.Dispatcher.Invoke(_main.ExitApplication));

        _menu = menu;
        // The menu follows the language change: without this the tray items
        // would stay in the language active at startup until a restart.
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        _notifyIcon = new NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = "SuperGrouper " + AppInfo.FullVersion,
            Visible = true,
            ContextMenuStrip = menu
        };

        // Double-click on the tray: show/hide the panes
        _notifyIcon.DoubleClick += (s, e) => _main.Dispatcher.Invoke(_main.ToggleVisibility);
    }

    private static void AddItem(ContextMenuStrip menu, string key, EventHandler handler)
    {
        var item = new ToolStripMenuItem
        {
            Text = LocalizationService.Instance.Get(key),
            Name = key
        };
        // The tray menu items are WinForms handlers: an exception here does not
        // go through WPF's DispatcherUnhandledException, so we catch it
        // and log it ourselves so the error cause is not lost.
        item.Click += (s, e) =>
        {
            try
            {
                handler(s, e);
            }
            catch (Exception ex)
            {
                try { App.Log.Error("Tray menu item error '" + key + "'", ex); }
                catch { /* the logger must not make the menu fail */ }
            }
        };
        menu.Items.Add(item);
    }

    /// <summary>Refreshes the menu item texts after a language change
    /// (the Name of each item is its localization key, see AddItem).</summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_menu == null) return;
        try
        {
            foreach (ToolStripItem item in _menu.Items)
            {
                if (!string.IsNullOrEmpty(item.Name))
                    item.Text = LocalizationService.Instance.Get(item.Name);
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Tray menu language update: " + ex.Message);
        }
    }

    /// <summary>Application icon: the closed chest embedded as a
    /// WPF resource; on error it falls back to an icon drawn at runtime.</summary>
    private static Icon CreateAppIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(
                new Uri("/Assets/chest_64.png", UriKind.Relative));
            if (res != null)
            {
                using var chest = new Bitmap(res.Stream);
                return CreateIconFromBitmap(chest);
            }
        }
        catch
        {
            // Fallback to the icon drawn below
        }
        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                // Four stylized panes
                using var brush = new SolidBrush(Color.FromArgb(64, 130, 246));
                using var brush2 = new SolidBrush(Color.FromArgb(100, 180, 90));
                g.FillRectangle(brush, 3, 3, 12, 12);
                g.FillRectangle(brush2, 17, 3, 12, 12);
                g.FillRectangle(brush2, 3, 17, 12, 12);
                g.FillRectangle(brush, 17, 17, 12, 12);
            }
            return CreateIconFromBitmap(bmp);
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    private static Icon CreateIconFromBitmap(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHicon();
        try
        {
            // Icon.FromHandle does not take ownership of the GDI handle.
            // Clone the icon and destroy the original handle explicitly.
            using var icon = Icon.FromHandle(handle);
            return (Icon)icon.Clone();
        }
        finally
        {
            ShellInterop.DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _menu?.Dispose();
        _menu = null;
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}