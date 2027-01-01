using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.Views;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Main ViewModel: owns settings, layout, services and panes.
/// Acts as an intermediary between the tray icon, the pane windows and persistence.
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    public SettingsConfig Settings { get; private set; } = new();
    public LayoutConfig Layout { get; private set; } = new();

    public ObservableCollection<PaneViewModelBase> Panes { get; } = new();

    public DesktopHostService DesktopHost { get; } = new();
    public MonitorService Monitors { get; } = new();
    public IconCacheService IconCache { get; } = new();
    public Dispatcher Dispatcher { get; }

    private readonly Logger _log;
    private HotkeyService? _hotkeys;
    private DispatcherTimer? _saveTimer;
    private DispatcherTimer? _displayTimer;
    private List<string> _lastMonitorIds = new();
    private readonly Dictionary<string, PaneWindow> _windows = new();
    private SettingsWindow? _settingsWindow;
    private AboutWindow? _aboutWindow;
    private bool _shuttingDown;
    private bool _reloading;
    private bool _lastThemeDark;
    private readonly HashSet<string> _deletingPanes = new(StringComparer.OrdinalIgnoreCase);

    public MainViewModel(Logger log)
    {
        _log = log;
        Dispatcher = Dispatcher.CurrentDispatcher;
    }

    // ---------- Startup ----------

    public void Start()
    {
        Settings = ConfigService.LoadSettings();
        Layout = ConfigService.LoadLayout();
        _lastThemeDark = ThemeService.IsDarkEffective(Settings.Theme);

        LocalizationService.Instance.ApplyLanguage(Settings.Language);

        DesktopHost.Initialize();
        DesktopHost.HostChanged += OnDesktopHostChanged;

        // Delayed save timer (debounce): avoids excessive writes
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveLayoutNow(); };

        // Detection of changes to the monitor configuration
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _displayTimer.Tick += (s, e) => CheckDisplayChanges();
        _displayTimer.Start();
        _lastMonitorIds = Monitors.GetMonitors().Select(m => m.Signature).ToList();

        // Create the persisted panes
        foreach (var config in Layout.Panes)
        {
            try { CreatePane(config); }
            catch (Exception ex) { _log.Error("Pane creation failed", ex); }
        }

        // A configuration written by a newer version is left untouched and
        // cannot be overwritten: the user must know the panes they expect were
        // not loaded, instead of silently starting from an empty desktop.
        if (ConfigService.ConfigurationVersionBlocked)
            ShowError(LocalizationService.Instance.Get("Config_NewerVersionBlocked"));

        // Global hotkeys
        RegisterHotkeys();

        // Signal from a second launch attempt: brings the panes to the front
        SingleInstanceSignal.WaitForSignal(BringPanesToFront);
    }

    private bool RegisterHotkeys(SettingsConfig? settings = null)
    {
        var config = settings ?? Settings;

        // The new service is registered BEFORE the old one is released: disposing
        // first would leave the application without any shortcut when the new
        // combination is rejected (already taken by another application).
        var service = new HotkeyService();
        string? failed = null;
        service.TogglePressed += ToggleVisibility;
        service.FrontPressed += BringPanesToFront;
        service.RegistrationFailed += combo =>
        {
            failed = combo;
            _log.Warn($"Hotkey '{combo}' not registered (conflict?). Change it from the settings.");
        };
        bool ok = service.Register(config.HotkeyToggleVisibility, config.HotkeyBringToFront);
        if (!ok)
        {
            service.Dispose();
            // The previous registration is still active: the user keeps working
            // shortcuts and is told once, by this method, how to fix the conflict.
            if (failed != null)
                ShowError(string.Format(LocalizationService.Instance.Get("Settings_HotkeyConflict"), failed));
            return false;
        }

        var previous = _hotkeys;
        _hotkeys = service;
        previous?.Dispose();
        return true;
    }

    // ---------- Pane creation/management ----------

    public void CreateVirtualPane()
    {
        var config = NewPaneConfig(PaneKind.Virtual);
        CreatePane(config);
        SaveLayoutNow();
    }

    public void CreateDirectoryPane()
    {
        var config = NewPaneConfig(PaneKind.Directory);
        var vm = (DirectoryPaneViewModel)CreatePane(config);
        SaveLayoutNow();
        // Ask the directory right away: a pane without one is confusing
        // (disabled navigation buttons, drag asks for a directory).
        // If the user cancels, the pane stays empty.
        RequestSetDirectory(vm);
    }

    private PaneConfig NewPaneConfig(PaneKind kind)
    {
        // Default look for new panes: follows the effective theme (light gray
        // in light theme, dark in dark theme). The bars (title, navigation,
        // search) get a darker shade of this background automatically
        // (see PaneWindow).
        bool dark = ThemeService.IsDarkEffective(Settings.Theme);
        var config = new PaneConfig
        {
            Name = LocalizationService.Instance.Get(kind == PaneKind.Virtual ? "Tray_NewVirtualPane" : "Tray_NewDirectoryPane"),
            Kind = kind,
            BackgroundColor = dark ? "#FF202326" : "#FFC8C8C8",
            TitleColor = "#FFFFFFFF",
            BorderColor = dark ? "#FF3F434A" : "#FFC8C8C8",
            BackgroundOpacity = 0.80, // 80%: the desktop shows through slightly
            X = 120 + Panes.Count * 30,
            Y = 120 + Panes.Count * 30,
            Open = true
        };
        if (kind == PaneKind.Directory)
        {
            config.DirectoryPath = null; // the user chooses the directory
        }
        return config;
    }

    private PaneViewModelBase CreatePane(PaneConfig config)
    {
        // Startup state: force open/closed when configured. The default
        // (Last) keeps the state saved in the layout, so new panes and
        // duplicates are unaffected.
        switch (config.StartupState)
        {
            case PaneStartupState.Open: config.Open = true; break;
            case PaneStartupState.Closed: config.Open = false; break;
        }

        PaneViewModelBase vm = config.Kind == PaneKind.Directory
            ? new DirectoryPaneViewModel(this, config)
            : new VirtualPaneViewModel(this, config);

        vm.ConfigChanged += ScheduleSave;
        vm.ItemsChanged += ScheduleSave;
        Panes.Add(vm);

        var window = new PaneWindow(vm, this);
        _windows[config.Id] = window;
        window.Closing += (s, e) =>
        {
            // Alt+F4 or another external close must not silently delete a
            // pane. Hide it instead; only an explicit deletion or reload may
            // close the window permanently.
            if (!_shuttingDown && !_reloading && !_deletingPanes.Contains(config.Id))
            {
                e.Cancel = true;
                window.Hide();
            }
        };
        window.Closed += (s, e) =>
        {
            // During application shutdown/reload WPF closes all windows:
            // do NOT remove the pane from Panes or save an empty layout.
            if (_shuttingDown || _reloading) return;
            if (!_deletingPanes.Remove(config.Id)) return;
            _windows.Remove(config.Id);
            if (vm is DirectoryPaneViewModel dvm) dvm.Dispose();
            Panes.Remove(vm);
            ScheduleSave();
        };

        // Position the pane on the correct monitor and attach it to the desktop.
        // A closed pane is just the bar (34 px): clamping with the expanded
        // height would drag it far from the screen edge it was resting on.
        double restoreHeight = config.Open ? config.Height : PaneViewModelBase.TitleBarHeight;
        var monitor = Monitors.ResolveMonitor(config.MonitorId,
            new Point(config.X + config.Width / 2.0, config.Y + restoreHeight / 2.0));
        var clamped = Monitors.ClampToMonitor(new Point(config.X, config.Y),
            new Size(config.Width, restoreHeight), monitor);
        window.Left = clamped.X;
        window.Top = clamped.Y;
        window.Width = config.Width;
        window.Height = config.Height;
        window.Show();

        if (!Layout.Panes.Contains(config)) Layout.Panes.Add(config);
        return vm;
    }

    public PaneWindow? GetWindow(PaneViewModelBase vm)
        => _windows.TryGetValue(vm.Id, out var w) ? w : null;

    public void RequestRename(PaneViewModelBase vm)
    {
        var dialog = new InputDialog(LocalizationService.Instance.Get("Dialog_Rename"), vm.Title)
        {
            Owner = _settingsWindow
        };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Result))
        {
            vm.Title = dialog.Result.Trim();
            SaveLayoutNow();
        }
    }

    public void RequestSetDirectory(DirectoryPaneViewModel vm)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance.Get("Pane_SetDirectory"),
            Multiselect = false
        };
        if (dialog.ShowDialog() == true)
        {
            vm.NavigateTo(dialog.FolderName);
            SaveLayoutNow();
        }
    }

    public void DuplicatePane(PaneViewModelBase vm)
    {
        var clone = vm.Config.Clone();
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name = vm.Title + LocalizationService.Instance.Get("Pane_CopySuffix");
        clone.X += 30;
        clone.Y += 30;
        try
        {
            CreatePane(clone);
            SaveLayoutNow();
        }
        catch (Exception ex)
        {
            _log.Error("Pane duplication failed", ex);
            ShowError(ex.Message);
        }
    }

    public void DeletePane(PaneViewModelBase vm)
    {
        string key = vm.Kind == PaneKind.Virtual ? "Pane_DeleteConfirmVirtual" : "Pane_DeleteConfirmDirectory";
        string message = string.Format(LocalizationService.Instance.Get(key), vm.Title);
        if (!Confirm(LocalizationService.Instance.Get("Pane_Delete"), message)) return;

        // Deletion of ONLY the pane and its references:
        // the original files and the associated directory are NOT touched.
        if (_windows.TryGetValue(vm.Id, out var window))
        {
            _deletingPanes.Add(vm.Id);
            window.Close();
        }
        _deletingPanes.Remove(vm.Id);
        Panes.Remove(vm);
        if (vm is DirectoryPaneViewModel dvm) dvm.Dispose();
        _windows.Remove(vm.Id);
        Layout.Panes.RemoveAll(p => p.Id == vm.Id);
        SaveLayoutNow();
    }

    // ---------- Tray actions ----------

    public void ShowAllPanes()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.Show();
            // Show brings the window to the front: put it back on the
            // desktop layer (behind the application windows).
            window.PlaceAtDesktopLayer();
        }
    }

    public void HideAllPanes()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.Hide();
        }
    }

    public void ToggleVisibility()
    {
        bool anyVisible = _windows.Values.Any(w => w.IsVisible);
        if (anyVisible) HideAllPanes(); else ShowAllPanes();
    }

    public void LockAllPanes()
    {
        foreach (var vm in Panes.ToList()) vm.IsLocked = true;
        SaveLayoutNow();
    }

    public void UnlockAllPanes()
    {
        foreach (var vm in Panes.ToList()) vm.IsLocked = false;
        SaveLayoutNow();
    }

    /// <summary>
    /// Brings the panes to the front.
    /// In integrated mode the panes live on the desktop layer (behind the
    /// application windows); this raises them above the app windows so the user
    /// can interact with them. In fallback mode (normal windows) it sets them to
    /// topmost for a few seconds.
    /// </summary>
    public void BringPanesToFront()
    {
        // The signal listener and the hotkeys may run on a secondary
        // thread: WPF window handles and DispatcherTimer require
        // the UI thread, so forward to the dispatcher when needed.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(BringPanesToFront);
            return;
        }

        if (DesktopHost.IsIntegrated)
        {
            // Integrated mode: the panes live on the desktop layer, behind the
            // application windows. Raise them above the app windows so the user
            // can interact with them. They stay on top until the user clicks an
            // app window (which raises it above the panes) or uses "Show all
            // panes" (which re-places them on the desktop layer).
            foreach (var window in _windows.Values.ToList())
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) continue;
                ShellInterop.SetWindowPos(handle, ShellInterop.HWND_TOP, 0, 0, 0, 0,
                    ShellInterop.SWP_NOMOVE | ShellInterop.SWP_NOSIZE | ShellInterop.SWP_NOACTIVATE);
            }
            _log.Info("BringToFront: panes raised above the application windows.");
            return;
        }
        foreach (var window in _windows.Values.ToList())
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) continue;
            ShellInterop.SetWindowPos(handle, ShellInterop.HWND_TOPMOST, 0, 0, 0, 0,
                ShellInterop.SWP_NOMOVE | ShellInterop.SWP_NOSIZE | ShellInterop.SWP_SHOWWINDOW);
        }
        // Restore after 5 seconds
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            foreach (var window in _windows.Values.ToList())
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) continue;
                ShellInterop.SetWindowPos(handle, ShellInterop.HWND_NOTOPMOST, 0, 0, 0, 0,
                    ShellInterop.SWP_NOMOVE | ShellInterop.SWP_NOSIZE | ShellInterop.SWP_NOACTIVATE);
            }
        };
        timer.Start();
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (s, e) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    public void ExportConfiguration()
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance.Get("Tray_Export")
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            // Capture the current state and wait for queued writes before
            // copying the files into the export folder.
            SaveLayoutNow();
            ConfigService.Export(dialog.FolderName);
            ShowInfo(string.Format(LocalizationService.Instance.Get("Dialog_ExportDone"), dialog.FolderName));
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public void ImportConfiguration()
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance.Get("Tray_Import")
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            bool imported = ConfigService.Import(dialog.FolderName, out string result);
            ShowInfo(result);
            // Reload only after a successful import; a cancelled or invalid
            // import must leave the current configuration untouched.
            if (imported) ReloadAll();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public void ShowAbout()
    {
        if (_aboutWindow != null && _aboutWindow.IsLoaded)
        {
            _aboutWindow.Activate();
            return;
        }
        _aboutWindow = new AboutWindow();
        _aboutWindow.Show();
    }

    public void ExitApplication()
    {
        // Mark the shutdown BEFORE calling Application.Shutdown: WPF will close
        // the pane windows and their Closed handlers must know that
        // the app is about to terminate, so they don't empty the Panes collection and the
        // final save doesn't overwrite the layout with an empty version.
        _shuttingDown = true;
        Application.Current.Shutdown();
    }

    // ---------- Persistence ----------

    /// <summary>Blocks the automatic saves while a dialog is editing a pane
    /// configuration: the live preview writes into the same object that gets
    /// serialized, so a tray action (or an exit) during the dialog would
    /// persist values the user never confirmed. Changes requested meanwhile are
    /// not lost: they are saved when the suspension ends.</summary>
    private int _suspendDepth;
    private bool _saveDeferredWhileSuspended;

    public void BeginSuspendedSaves() => _suspendDepth++;

    public void EndSuspendedSaves()
    {
        if (_suspendDepth > 0) _suspendDepth--;
        if (_suspendDepth == 0 && _saveDeferredWhileSuspended)
        {
            _saveDeferredWhileSuspended = false;
            SaveLayoutNow();
        }
    }

    private bool SavesSuspended => _suspendDepth > 0;

    private bool _saveErrorShown;

    private void ScheduleSave()
    {
        if (_shuttingDown) return;
        if (SavesSuspended) { _saveDeferredWhileSuspended = true; return; }
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    /// <summary>Reports a persistence failure once: a save that silently fails
    /// means the user is working without their changes being kept.</summary>
    private void ReportSaveFailure(Exception ex, string what)
    {
        _log.Error(what + " failed", ex);
        if (_saveErrorShown) return;
        _saveErrorShown = true;
        string reason = ex is InvalidDataException
            ? LocalizationService.Instance.Get("Save_ErrorNewerVersion")
            : LocalizationService.Instance.Get("Save_Error");
        ShowError(reason + Environment.NewLine + ex.Message);
    }

    public void SaveLayoutNow()
    {
        // Safety net: during shutdown, if the Panes collection were
        // empty (e.g. because the windows' Closed handlers ran
        // before _shuttingDown was set), do NOT overwrite the layout
        // saved on disk with an empty version. The panes were not
        // deleted by the user, so the existing file must be preserved.
        if (_shuttingDown && Panes.Count == 0) return;
        if (SavesSuspended && !_shuttingDown) { _saveDeferredWhileSuspended = true; return; }

        try
        {
            // Sync the current positions from the windows
            foreach (var vm in Panes.ToList())
            {
                if (_windows.TryGetValue(vm.Id, out var window) && window.IsLoaded)
                {
                    var monitor = Monitors.FindMonitorContaining(new Point(window.Left + window.Width / 2, window.Top + window.Height / 2));
                    // When closed the window is just the bar (34 px): update the position
                    // but don't overwrite the saved pane dimensions.
                    // notify:false to avoid triggering another save.
                    if (vm.IsOpen)
                        vm.SyncPosition((int)window.Left, (int)window.Top, (int)window.Width, (int)window.Height, monitor.Id, notify: false);
                    else
                        vm.SyncPosition((int)window.Left, (int)window.Top, vm.Config.Width, vm.Config.Height, monitor.Id, notify: false);
                }
            }
            Layout.Panes.Clear();
            foreach (var vm in Panes) Layout.Panes.Add(vm.Config);
            // Asynchronous save: serialization happens here (on the UI thread,
            // to capture a consistent state), the file I/O on a background thread,
            // so that the UI never waits for the disk (antivirus, busy disk).
            ConfigService.SaveLayoutAsync(Layout);
        }
        catch (Exception ex)
        {
            ReportSaveFailure(ex, "Layout save");
        }
    }

    public void SaveSettingsNow()
    {
        try
        {
            ConfigService.SaveSettings(Settings);
        }
        catch (Exception ex)
        {
            ReportSaveFailure(ex, "Settings save");
        }
    }

    /// <summary>Commits new settings. Returns false when they could not be
    /// applied (a shortcut already taken by another application): the caller must
    /// not touch anything else, so the registry and settings.json stay consistent.</summary>
    public bool UpdateSettings(SettingsConfig newSettings)
    {
        // Register the candidate shortcuts before committing the settings.
        // If registration fails, the previous hotkeys stay active and nothing is
        // saved: a configuration the application cannot use is never persisted.
        // RegisterHotkeys already reported the conflict to the user.
        if (!RegisterHotkeys(newSettings)) return false;

        Settings = newSettings;
        SaveSettingsNow();
        LocalizationService.Instance.ApplyLanguage(Settings.Language);
        foreach (var vm in Panes.OfType<DirectoryPaneViewModel>())
            vm.UpdateRefreshInterval(Settings.DirectoryRefreshSeconds);

        // Apply a theme change only to panes that still use the previous
        // theme defaults; user-customized colors are never overwritten.
        bool dark = ThemeService.IsDarkEffective(Settings.Theme);
        if (dark != _lastThemeDark)
        {
            string oldDefault = _lastThemeDark ? "#FF202326" : "#FFC8C8C8";
            string newDefault = dark ? "#FF202326" : "#FFC8C8C8";
            foreach (var vm in Panes)
            {
                if (!SameColorIgnoringAlpha(vm.Config.BackgroundColor, oldDefault)) continue;
                vm.Config.BackgroundColor = newDefault;
                vm.Config.BorderColor = newDefault;
                vm.NotifyConfigChanged();
            }
            _lastThemeDark = dark;
        }

        return true;
    }

    /// <summary>Compares two hex colors ignoring the alpha channel: older
    /// configurations store #RRGGBB while the theme defaults are #AARRGGBB, and a
    /// strict comparison would stop those panes from following theme changes.</summary>
    internal static bool SameColorIgnoringAlpha(string? a, string? b)
    {
        static string Normalize(string? c)
        {
            if (string.IsNullOrWhiteSpace(c)) return string.Empty;
            c = c.Trim();
            if (c[0] == '#') c = c[1..];
            return c.Length == 8 ? c[2..] : c;
        }
        string na = Normalize(a), nb = Normalize(b);
        return na.Length == nb.Length && na.Equals(nb, StringComparison.OrdinalIgnoreCase);
    }

    private void ReloadAll()
    {
        SettingsConfig loadedSettings = Settings;
        LayoutConfig loadedLayout = Layout;
        try
        {
            loadedSettings = ConfigService.LoadSettings();
            loadedLayout = ConfigService.LoadLayout();
        }
        catch (Exception ex)
        {
            _log.Error("Reload failed: the current configuration is kept", ex);
            ShowError(LocalizationService.Instance.Get("Config_ReloadFailed"));
            return;
        }

        // A reload that yields no panes while panes are on screen is almost
        // always a read/recovery failure: the user is asked before the desktop
        // is emptied, otherwise the next save would confirm the loss.
        if (loadedLayout.Panes.Count == 0 && Panes.Count > 0)
        {
            bool accept = Confirm(
                LocalizationService.Instance.Get("Config_ReloadTitle"),
                LocalizationService.Instance.Get("Config_ReloadEmpty"));
            if (!accept)
            {
                _log.Warn("Reload discarded: the imported configuration has no panes.");
                return;
            }
        }

        // Closes all pane windows and reloads from file. The flag prevents
        // Closed handlers from treating this reload as user deletion.
        _reloading = true;
        try
        {
            foreach (var window in _windows.Values.ToList()) window.Close();
            foreach (var vm in Panes.OfType<DirectoryPaneViewModel>()) vm.Dispose();
            _windows.Clear();
            Panes.Clear();
        }
        finally
        {
            _reloading = false;
        }

        Settings = loadedSettings;
        Layout = loadedLayout;
        LocalizationService.Instance.ApplyLanguage(Settings.Language);
        // Re-apply the keyboard shortcuts too: after an import they would
        // stay the old ones until the next restart.
        RegisterHotkeys();
        foreach (var config in Layout.Panes)
        {
            try { CreatePane(config); }
            catch (Exception ex) { _log.Error("Pane reload failed", ex); }
        }
    }

    // ---------- Monitor / multi-monitor ----------

    private void CheckDisplayChanges()
    {
        try
        {
            // The monitor list is cached for the drag/snap hot paths: this check
            // must read the real state, otherwise a resolution or monitor change
            // would never be seen.
            Monitors.InvalidateCache();
            var current = Monitors.GetMonitors().Select(m => m.Signature).ToList();
            if (current.SequenceEqual(_lastMonitorIds)) return;
            _lastMonitorIds = current;
            _log.Info("Monitor configuration changed: relocating panes.");
            RepositionAllPanes();
        }
        catch (Exception ex)
        {
            _log.Warn("CheckDisplayChanges: " + ex.Message);
        }
    }

    private void RepositionAllPanes()
    {
        foreach (var vm in Panes.ToList())
        {
            if (!_windows.TryGetValue(vm.Id, out var window)) continue;
            // A collapsed pane occupies only the title bar: clamping it with the
            // height of the expanded area would push the bar away from the edge
            // it is resting on (for example the taskbar).
            double height = vm.IsOpen
                ? Math.Max(vm.Config.Height, window.ActualHeight)
                : PaneViewModelBase.TitleBarHeight;
            var monitor = Monitors.ResolveMonitor(vm.Config.MonitorId,
                new Point(vm.Config.X + vm.Config.Width / 2.0, vm.Config.Y + height / 2.0));
            var clamped = Monitors.ClampToMonitor(new Point(vm.Config.X, vm.Config.Y),
                new Size(Math.Max(vm.Config.Width, window.ActualWidth), height), monitor);
            window.Left = clamped.X;
            window.Top = clamped.Y;
        }
    }

    private void OnDesktopHostChanged(IntPtr newHost)
    {
        // Re-attaching the windows after an Explorer restart
        foreach (var window in _windows.Values.ToList())
        {
            try
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle != IntPtr.Zero) DesktopHost.AttachWindow(handle);
            }
            catch (Exception ex)
            {
                _log.Warn("Window re-attach failed: " + ex.Message);
            }
        }
    }

    // ---------- Dialogs ----------

    public void ShowInfo(string message) =>
        MessageBox.Show(message, LocalizationService.Instance.Get("Dialog_Info"),
            MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string message) =>
        MessageBox.Show(message, LocalizationService.Instance.Get("Dialog_Error"),
            MessageBoxButton.OK, MessageBoxImage.Error);

    public bool Confirm(string title, string message)
    {
        var result = MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return result == MessageBoxResult.Yes;
    }

    // ---------- Shutdown ----------

    public void Shutdown()
    {
        _shuttingDown = true;
        SaveLayoutNow();
        // The save is asynchronous: wait for it to complete before the process
        // exits, otherwise the last layout would be lost.
        if (!ConfigService.FlushWrites())
            _log.Error("Layout save did not complete before shutdown.");
        _displayTimer?.Stop();
        _saveTimer?.Stop();
        _hotkeys?.Dispose();
        DesktopHost.Dispose();
        IconCache.Dispose();
        foreach (var vm in Panes.OfType<DirectoryPaneViewModel>()) vm.Dispose();
    }
}