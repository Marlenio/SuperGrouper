using System.IO;
using System.Windows.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Monitoring of a directory for the associated panes.
/// - FileSystemWatcher for real-time updates (with debounce).
/// - Periodic fallback refresh (configurable), in case the watcher
///   does not work correctly (e.g. some network resources).
/// - Manual refresh available.
/// - Unreachable network resources never block the application:
///   errors are caught and reported, with a new attempt on refresh.
/// </summary>
public sealed class DirectoryMonitorService : IDisposable
{
    private readonly string _path;
    private readonly Action _onChanged;
    private readonly Dispatcher _dispatcher;

    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _periodicTimer;
    private DispatcherTimer? _debounceTimer;
    private bool _disposed;
    private bool _unavailable;

    /// <summary>true if the last check found the directory unreachable.</summary>
    public bool IsUnavailable => _unavailable;

    public string Path => _path;

    public DirectoryMonitorService(string path, int refreshIntervalSeconds, Action onChanged, Dispatcher? dispatcher = null)
    {
        _path = path;
        _onChanged = onChanged;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
        SetRefreshInterval(refreshIntervalSeconds);
        StartWatcher();
    }

    private void StartWatcher()
    {
        try
        {
            // Se richiamata dopo un errore (riarmo periodico o RefreshNow),
            // rilascia prima il watcher vecchio: altrimenti handle in fuga
            // ed eventi duplicati.
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }

            if (!Directory.Exists(_path))
            {
                MarkUnavailable();
                return;
            }

            _watcher = new FileSystemWatcher(_path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName | NotifyFilters.Size,
                IncludeSubdirectories = false,
                InternalBufferSize = 4096
            };
            _watcher.Created += OnFileSystemEvent;
            _watcher.Deleted += OnFileSystemEvent;
            _watcher.Renamed += OnFileSystemEvent;
            _watcher.Changed += OnFileSystemEvent;
            _watcher.Error += OnWatcherError;
            _watcher.EnableRaisingEvents = true;
            _unavailable = false;
        }
        catch (Exception ex)
        {
            // Unreachable network directory, permissions, etc.
            App.Log?.Warn($"Watcher non attivo per {_path}: {ex.Message}");
            MarkUnavailable();
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        // Debounce: groups the events into a single refresh (500 ms)
        try
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                // Il timer nasce una volta sola con UN solo handler: agganciare
                // l'handler a ogni evento lo accumulerebbe all'infinito
                // (N aggiornamenti a ogni tick).
                if (_debounceTimer == null)
                {
                    _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    _debounceTimer.Tick += (s, e2) =>
                    {
                        _debounceTimer.Stop();
                        RaiseChanged();
                    };
                }
                _debounceTimer.Stop();
                _debounceTimer.Start();
            });
        }
        catch { }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        App.Log?.Warn($"Errore watcher per {_path}: {e.GetException().Message}");
        MarkUnavailable();
        // Retry reactivating the watcher at the next periodic refresh
    }

    private void MarkUnavailable()
    {
        if (!_unavailable)
        {
            _unavailable = true;
            App.Log?.Warn($"Directory non raggiungibile: {_path}");
            _dispatcher.BeginInvoke(RaiseChanged);
        }
    }

    private void RaiseChanged()
    {
        if (_disposed) return;
        try { _onChanged(); }
        catch (Exception ex) { App.Log?.Error("Aggiornamento riquadro fallito", ex); }
    }

    /// <summary>Sets the periodic refresh interval (seconds; 0 = disabled).</summary>
    public void SetRefreshInterval(int seconds)
    {
        _periodicTimer?.Stop();
        if (seconds <= 0) return;
        _periodicTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _periodicTimer.Tick += (s, e) =>
        {
            // If the watcher was in error, try to reactivate it
            if (_unavailable) StartWatcher();
            RaiseChanged();
        };
        _periodicTimer.Start();
    }

    /// <summary>Immediate manual refresh.</summary>
    public void RefreshNow()
    {
        if (_unavailable) StartWatcher();
        RaiseChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Created -= OnFileSystemEvent;
                _watcher.Deleted -= OnFileSystemEvent;
                _watcher.Renamed -= OnFileSystemEvent;
                _watcher.Changed -= OnFileSystemEvent;
                _watcher.Error -= OnWatcherError;
                _watcher.Dispose();
            }
            _periodicTimer?.Stop();
            _debounceTimer?.Stop();
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Dispose DirectoryMonitorService: " + ex.Message);
        }
    }
}