using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Monitoring of a directory for the associated panes.
/// - FileSystemWatcher for real-time updates (with debounce).
/// - Periodic fallback refresh (configurable), in case the watcher
///   does not work correctly (e.g. some network resources).
/// - Manual refresh available.
/// - Unreachable network resources never block the application:
///   watcher initialization happens on a background thread.
/// </summary>
public sealed class DirectoryMonitorService : IDisposable
{
    private readonly string _path;
    private readonly Action _onChanged;
    private readonly Dispatcher _dispatcher;
    private readonly object _sync = new();

    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _periodicTimer;
    private DispatcherTimer? _debounceTimer;
    private int _watcherGeneration;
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
        FileSystemWatcher? old;
        int generation;
        lock (_sync)
        {
            if (_disposed) return;
            generation = ++_watcherGeneration;
            old = _watcher;
            _watcher = null;
        }

        try
        {
            if (old != null)
            {
                old.EnableRaisingEvents = false;
                old.Dispose();
            }
        }
        catch { }

        Task.Run(() =>
        {
            FileSystemWatcher? watcher = null;
            try
            {
                // Directory.Exists and FileSystemWatcher construction can both
                // access a network share; keep them off the UI thread.
                if (!Directory.Exists(_path))
                {
                    NotifyUnavailable(generation);
                    return;
                }

                watcher = new FileSystemWatcher(_path)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite |
                                   NotifyFilters.DirectoryName | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                    InternalBufferSize = 4096
                };
                watcher.Created += OnFileSystemEvent;
                watcher.Deleted += OnFileSystemEvent;
                watcher.Renamed += OnFileSystemEvent;
                watcher.Changed += OnFileSystemEvent;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;

                _dispatcher.BeginInvoke(() =>
                {
                    lock (_sync)
                    {
                        if (_disposed || generation != _watcherGeneration)
                        {
                            watcher.Dispose();
                            return;
                        }
                        _watcher = watcher;
                        _unavailable = false;
                    }
                });
            }
            catch (Exception ex)
            {
                watcher?.Dispose();
                App.Log?.Warn($"Watcher not active for {_path}: {ex.Message}");
                NotifyUnavailable(generation);
            }
        });
    }

    private void NotifyUnavailable(int generation)
    {
        _dispatcher.BeginInvoke(() =>
        {
            lock (_sync)
            {
                if (_disposed || generation != _watcherGeneration) return;
            }
            MarkUnavailable();
        });
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        // Debounce: groups the events into a single refresh (500 ms).
        try
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                // The timer is created once with ONE handler: attaching the
                // handler on every event would accumulate it endlessly.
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
        App.Log?.Warn($"Watcher error for {_path}: {e.GetException().Message}");
        MarkUnavailable();
        // Retry reactivating the watcher at the next periodic refresh.
    }

    private void MarkUnavailable()
    {
        if (!_unavailable)
        {
            _unavailable = true;
            App.Log?.Warn($"Directory unreachable: {_path}");
            _dispatcher.BeginInvoke(RaiseChanged);
        }
    }

    private void RaiseChanged()
    {
        if (_disposed) return;
        try { _onChanged(); }
        catch (Exception ex) { App.Log?.Error("Pane refresh failed", ex); }
    }

    /// <summary>Sets the periodic refresh interval (seconds; 0 = disabled).</summary>
    public void SetRefreshInterval(int seconds)
    {
        void CreateTimer()
        {
            _periodicTimer?.Stop();
            _periodicTimer = null;
            if (seconds <= 0 || _disposed) return;
            _periodicTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            _periodicTimer.Tick += (s, e) =>
            {
                if (_unavailable) StartWatcher();
                RaiseChanged();
            };
            _periodicTimer.Start();
        }

        if (_dispatcher.CheckAccess()) CreateTimer();
        else _dispatcher.BeginInvoke(CreateTimer);
    }

    /// <summary>Immediate manual refresh.</summary>
    public void RefreshNow()
    {
        if (_unavailable) StartWatcher();
        RaiseChanged();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            ++_watcherGeneration;
            if (_watcher != null)
            {
                try
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnFileSystemEvent;
                    _watcher.Deleted -= OnFileSystemEvent;
                    _watcher.Renamed -= OnFileSystemEvent;
                    _watcher.Changed -= OnFileSystemEvent;
                    _watcher.Error -= OnWatcherError;
                    _watcher.Dispose();
                }
                catch { }
                _watcher = null;
            }
        }

        void StopTimers()
        {
            _periodicTimer?.Stop();
            _debounceTimer?.Stop();
        }
        if (_dispatcher.CheckAccess()) StopTimers();
        else
        {
            try { _dispatcher.BeginInvoke(StopTimers); } catch { }
        }
    }
}
