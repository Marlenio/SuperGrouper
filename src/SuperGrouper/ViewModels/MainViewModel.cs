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
/// ViewModel principale: possiede impostazioni, layout, servizi e riquadri.
/// Fa da tramite tra il tray icon, le finestre dei riquadri e la persistenza.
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

    public MainViewModel(Logger log)
    {
        _log = log;
        Dispatcher = Dispatcher.CurrentDispatcher;
    }

    // ---------- Avvio ----------

    public void Start()
    {
        Settings = ConfigService.LoadSettings();
        Layout = ConfigService.LoadLayout();

        LocalizationService.Instance.ApplyLanguage(Settings.Language);

        DesktopHost.Initialize();
        DesktopHost.HostChanged += OnDesktopHostChanged;

        // Timer di salvataggio ritardato (debounce): evita scritture excessive
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveLayoutNow(); };

        // Rilevamento modifiche alla configurazione dei monitor
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _displayTimer.Tick += (s, e) => CheckDisplayChanges();
        _displayTimer.Start();
        _lastMonitorIds = Monitors.GetMonitors().Select(m => m.Id).ToList();

        // Crea i riquadri persistiti
        foreach (var config in Layout.Panes)
        {
            try { CreatePane(config); }
            catch (Exception ex) { _log.Error("Creazione riquadro fallita", ex); }
        }

        // Scorciatoie globali
        RegisterHotkeys();

        // Segnale da un secondo tentativo di avvio: porta i riquadri in primo piano
        SingleInstanceSignal.WaitForSignal(BringPanesToFront);
    }

    private void RegisterHotkeys()
    {
        _hotkeys?.Dispose();
        _hotkeys = new HotkeyService();
        _hotkeys.TogglePressed += ToggleVisibility;
        _hotkeys.FrontPressed += BringPanesToFront;
        _hotkeys.RegistrationFailed += combo =>
            _log.Warn($"Hotkey '{combo}' non registrata (conflitto?). Modificarla dalle impostazioni.");
        _hotkeys.Register(Settings.HotkeyToggleVisibility, Settings.HotkeyBringToFront);
    }

    // ---------- Creazione/gestione riquadri ----------

    public void CreateVirtualPane()
    {
        var config = NewPaneConfig(PaneKind.Virtual);
        CreatePane(config);
        SaveLayoutNow();
    }

    public void CreateDirectoryPane()
    {
        var config = NewPaneConfig(PaneKind.Directory);
        CreatePane(config);
        SaveLayoutNow();
    }

    private PaneConfig NewPaneConfig(PaneKind kind)
    {
        bool dark = ThemeService.IsDarkEffective(Settings.Theme);
        var config = new PaneConfig
        {
            Name = LocalizationService.Instance.Get(kind == PaneKind.Virtual ? "Tray_NewVirtualPane" : "Tray_NewDirectoryPane"),
            Kind = kind,
            BackgroundColor = dark ? "#F0202326" : "#FFF5F5F5",
            TitleColor = dark ? "#FFFFFFFF" : "#FF202020",
            BorderColor = dark ? "#FF3F434A" : "#FFC8C8C8",
            X = 120 + Panes.Count * 30,
            Y = 120 + Panes.Count * 30,
            Open = true
        };
        if (kind == PaneKind.Directory)
        {
            config.DirectoryPath = null; // l'utente sceglie la directory
        }
        return config;
    }

    private void CreatePane(PaneConfig config)
    {
        PaneViewModelBase vm = config.Kind == PaneKind.Directory
            ? new DirectoryPaneViewModel(this, config)
            : new VirtualPaneViewModel(this, config);

        vm.ConfigChanged += ScheduleSave;
        vm.ItemsChanged += ScheduleSave;
        Panes.Add(vm);

        var window = new PaneWindow(vm, this);
        _windows[config.Id] = window;
        window.Closed += (s, e) =>
        {
            // Durante la chiusura dell'applicazione WPF chiude tutte le finestre:
            // in quel caso NON rimuovere il riquadro da Panes e NON salvare,
            // altrimenti il salvataggio finale sovrascriverebbe il layout con
            // una versione vuota (i riquadri non sono stati eliminati dall'utente).
            if (_shuttingDown) return;
            _windows.Remove(config.Id);
            if (vm is DirectoryPaneViewModel dvm) dvm.Dispose();
            Panes.Remove(vm);
            ScheduleSave();
        };

        // Posiziona il riquadro sul monitor corretto e aggancialo al desktop
        var monitor = Monitors.ResolveMonitor(config.MonitorId,
            new Point(config.X + config.Width / 2.0, config.Y + config.Height / 2.0));
        var clamped = Monitors.ClampToMonitor(new Point(config.X, config.Y),
            new Size(config.Width, config.Height), monitor);
        window.Left = clamped.X;
        window.Top = clamped.Y;
        window.Width = config.Width;
        window.Height = config.Height;
        window.Show();

        if (!Layout.Panes.Contains(config)) Layout.Panes.Add(config);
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
        clone.Name = vm.Title + " (copia)";
        clone.X += 30;
        clone.Y += 30;
        try
        {
            CreatePane(clone);
            SaveLayoutNow();
        }
        catch (Exception ex)
        {
            _log.Error("Duplicazione riquadro fallita", ex);
            ShowError(ex.Message);
        }
    }

    public void DeletePane(PaneViewModelBase vm)
    {
        string key = vm.Kind == PaneKind.Virtual ? "Pane_DeleteConfirmVirtual" : "Pane_DeleteConfirmDirectory";
        string message = string.Format(LocalizationService.Instance.Get(key), vm.Title);
        if (!Confirm(LocalizationService.Instance.Get("Pane_Delete"), message)) return;

        // Eliminazione SOLO del riquadro e dei suoi riferimenti:
        // i file originali e la directory associata NON vengono toccati.
        if (_windows.TryGetValue(vm.Id, out var window))
        {
            window.Close();
        }
        Layout.Panes.RemoveAll(p => p.Id == vm.Id);
        SaveLayoutNow();
    }

    // ---------- Azioni del tray ----------

    public void ShowAllPanes()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.Show();
            // Show porta la finestra in primo piano: la riportiamo sul layer
            // del desktop (dietro le finestre delle applicazioni).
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
    /// Porta temporaneamente i riquadri in primo piano.
    /// In modalità fallback (finestre normali) li mette in topmost per qualche secondo;
    /// in modalità integrata i riquadri vivono dietro le finestre delle applicazioni
    /// (è il comportamento atteso: si vedono mostrando il desktop).
    /// </summary>
    public void BringPanesToFront()
    {
        if (DesktopHost.IsIntegrated)
        {
            _log.Info("BringToFront: modalità integrata, i riquadri sono parte del desktop (usare Win+D per vederli).");
            return;
        }
        foreach (var window in _windows.Values.ToList())
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) continue;
            ShellInterop.SetWindowPos(handle, ShellInterop.HWND_TOPMOST, 0, 0, 0, 0,
                ShellInterop.SWP_NOMOVE | ShellInterop.SWP_NOSIZE | ShellInterop.SWP_SHOWWINDOW);
        }
        // Ripristina dopo 5 secondi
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
            string result = ConfigService.Import(dialog.FolderName);
            ShowInfo(result);
            // Ricarica tutto: impostazioni e layout
            ReloadAll();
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
        // Segna la chiusura PRIMA di invocare Application.Shutdown: WPF chiuderà
        // le finestre dei riquadri e i relativi gestori Closed devono sapere che
        // l'app sta per terminare, così non svuotano la collezione Panes e il
        // salvataggio finale non sovrascrive il layout con una versione vuota.
        _shuttingDown = true;
        Application.Current.Shutdown();
    }

    // ---------- Persistenza ----------

    private void ScheduleSave()
    {
        if (_shuttingDown) return;
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    public void SaveLayoutNow()
    {
        // Rete di sicurezza: durante la chiusura, se la collezione Panes risultasse
        // vuota (ad es. perche i gestori Closed delle finestre sono stati eseguiti
        // prima che _shuttingDown venisse impostato), NON sovrascrivere il layout
        // salvato su disco con una versione vuota. I riquadri non sono stati
        // eliminati dall'utente, quindi il file esistente va preservato.
        if (_shuttingDown && Panes.Count == 0) return;

        try
        {
            // Sincronizza le posizioni correnti dalle finestre
            foreach (var vm in Panes.ToList())
            {
                if (_windows.TryGetValue(vm.Id, out var window) && window.IsLoaded)
                {
                    var monitor = Monitors.FindMonitorContaining(new Point(window.Left + window.Width / 2, window.Top + window.Height / 2));
                    // Da chiuso la finestra è la barra (34 px): aggiorna la posizione
                    // ma non sovrascrivere le dimensioni salvate del riquadro.
                    // notify:false per non ri-innescare un altro salvataggio.
                    if (vm.IsOpen)
                        vm.SyncPosition((int)window.Left, (int)window.Top, (int)window.Width, (int)window.Height, monitor.Id, notify: false);
                    else
                        vm.SyncPosition((int)window.Left, (int)window.Top, vm.Config.Width, vm.Config.Height, monitor.Id, notify: false);
                }
            }
            Layout.Panes.Clear();
            foreach (var vm in Panes) Layout.Panes.Add(vm.Config);
            ConfigService.SaveLayout(Layout);
        }
        catch (Exception ex)
        {
            _log.Error("Salvataggio layout fallito", ex);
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
            _log.Error("Salvataggio impostazioni fallito", ex);
        }
    }

    public void UpdateSettings(SettingsConfig newSettings)
    {
        Settings = newSettings;
        SaveSettingsNow();
        LocalizationService.Instance.ApplyLanguage(Settings.Language);
        RegisterHotkeys();
        foreach (var vm in Panes.OfType<DirectoryPaneViewModel>())
            vm.UpdateRefreshInterval(Settings.DirectoryRefreshSeconds);
    }

    private void ReloadAll()
    {
        // Chiude tutte le finestre dei riquadri e ricarica da file
        foreach (var window in _windows.Values.ToList()) window.Close();
        _windows.Clear();
        Panes.Clear();

        Settings = ConfigService.LoadSettings();
        Layout = ConfigService.LoadLayout();
        LocalizationService.Instance.ApplyLanguage(Settings.Language);
        foreach (var config in Layout.Panes)
        {
            try { CreatePane(config); }
            catch (Exception ex) { _log.Error("Ricarica riquadro fallita", ex); }
        }
    }

    // ---------- Monitor / multi-monitor ----------

    private void CheckDisplayChanges()
    {
        try
        {
            var current = Monitors.GetMonitors().Select(m => m.Id).ToList();
            if (current.SequenceEqual(_lastMonitorIds)) return;
            _lastMonitorIds = current;
            _log.Info("Configurazione monitor modificata: ricollocazione riquadri.");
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
            var monitor = Monitors.ResolveMonitor(vm.Config.MonitorId,
                new Point(vm.Config.X + vm.Config.Width / 2.0, vm.Config.Y + vm.Config.Height / 2.0));
            var clamped = Monitors.ClampToMonitor(new Point(vm.Config.X, vm.Config.Y),
                new Size(vm.Config.Width, vm.Config.Height), monitor);
            window.Left = clamped.X;
            window.Top = clamped.Y;
        }
    }

    private void OnDesktopHostChanged(IntPtr newHost)
    {
        // Riaggancio delle finestre dopo il riavvio di Explorer
        foreach (var window in _windows.Values.ToList())
        {
            try
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle != IntPtr.Zero) DesktopHost.AttachWindow(handle);
            }
            catch (Exception ex)
            {
                _log.Warn("Riaggancio finestra fallito: " + ex.Message);
            }
        }
    }

    // ---------- Dialoghi ----------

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

    // ---------- Chiusura ----------

    public void Shutdown()
    {
        _shuttingDown = true;
        SaveLayoutNow();
        _displayTimer?.Stop();
        _saveTimer?.Stop();
        _hotkeys?.Dispose();
        DesktopHost.Dispose();
        IconCache.Dispose();
        foreach (var vm in Panes.OfType<DirectoryPaneViewModel>()) vm.Dispose();
    }
}