using System.Drawing;
using System.Windows.Forms;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Services;

/// <summary>
/// Icona nell'area di notifica di Windows con il menu contestuale
/// (nuovo riquadro virtuale/directory, mostra/nascondi, blocca/sblocca,
/// impostazioni, esporta/importa, informazioni, esci).
/// La chiusura della finestra delle impostazioni non termina l'applicazione
/// (ShutdownMode = OnExplicitShutdown).
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly MainViewModel _main;
    private NotifyIcon? _notifyIcon;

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
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_Settings", (s, e) => _main.Dispatcher.Invoke(_main.OpenSettings));
        AddItem(menu, "Tray_Export", (s, e) => _main.Dispatcher.Invoke(_main.ExportConfiguration));
        AddItem(menu, "Tray_Import", (s, e) => _main.Dispatcher.Invoke(_main.ImportConfiguration));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_About", (s, e) => _main.Dispatcher.Invoke(_main.ShowAbout));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Tray_Exit", (s, e) => _main.Dispatcher.Invoke(_main.ExitApplication));

        _notifyIcon = new NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = "SuperGrouper " + AppInfo.Version,
            Visible = true,
            ContextMenuStrip = menu
        };

        // Doppio clic sul tray: mostra/nascondi i riquadri
        _notifyIcon.DoubleClick += (s, e) => _main.Dispatcher.Invoke(_main.ToggleVisibility);
    }

    private static void AddItem(ContextMenuStrip menu, string key, EventHandler handler)
    {
        var item = new ToolStripMenuItem
        {
            Text = LocalizationService.Instance.Get(key),
            Name = key
        };
        // Le voci del menu tray sono gestori WinForms: un'eccezione qui non
        // passa da DispatcherUnhandledException di WPF, quindi la catturiamo
        // e la registriamo noi per non perdere la causa dell'errore.
        item.Click += (s, e) =>
        {
            try
            {
                handler(s, e);
            }
            catch (Exception ex)
            {
                try { App.Log.Error("Errore voce menu tray '" + key + "'", ex); }
                catch { /* il logger non deve far fallire il menu */ }
            }
        };
        menu.Items.Add(item);
    }

    /// <summary>Icona dell'applicazione: il baule chiuso incorporato come
    /// risorsa WPF; in caso di errore ripiega su un'icona disegnata a runtime.</summary>
    private static Icon CreateAppIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(
                new Uri("/Assets/chest_64.png", UriKind.Relative));
            if (res != null)
            {
                using var chest = new Bitmap(res.Stream);
                return Icon.FromHandle(chest.GetHicon());
            }
        }
        catch
        {
            // Ripiego sull'icona disegnata qui sotto
        }
        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                // Quattro riquadri stilizzati
                using var brush = new SolidBrush(Color.FromArgb(64, 130, 246));
                using var brush2 = new SolidBrush(Color.FromArgb(100, 180, 90));
                g.FillRectangle(brush, 3, 3, 12, 12);
                g.FillRectangle(brush2, 17, 3, 12, 12);
                g.FillRectangle(brush2, 3, 17, 12, 12);
                g.FillRectangle(brush, 17, 17, 12, 12);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    public void Dispose()
    {
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}