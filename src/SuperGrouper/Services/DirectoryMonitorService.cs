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
    private DispatcherTimer? _rearmTimer;
    private TimeSpan _rearmDelay = TimeSpan.FromSeconds(5);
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
        // The fallback must be the application dispatcher: Dispatcher.CurrentDispatcher
        // on a worker thread would create a dispatcher that never runs, and every
        // queued callback would be silently lost.
        _dispatcher = dispatcher ?? System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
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
                    // The default (and the previous 4 KB) overflows on busy
                    // directories - extractions, sync clients, builds - and the
                    // watcher then stops delivering events.
                    InternalBufferSize = 65536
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
                        _rearmDelay = TimeSpan.FromSeconds(5);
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
        // A buffer overflow or a disconnected share kills the watcher: it has to
        // be re-armed on its own, because the periodic refresh does not exist
        // when it is disabled (DirectoryRefreshSeconds = 0).
        ScheduleRearm();
    }

    /// <summary>Re-arms the watcher after a growing delay (5 s up to 60 s),
    /// independently of the periodic refresh.</summary>
    private void ScheduleRearm()
    {
        void Create()
        {
            if (_disposed) return;
            _rearmTimer?.Stop();
            _rearmTimer = new DispatcherTimer { Interval = _rearmDelay };
            _rearmDelay = TimeSpan.FromSeconds(Math.Min(60, _rearmDelay.TotalSeconds * 2));
            _rearmTimer.Tick += (s, e) =>
            {
                _rearmTimer?.Stop();
                _rearmTimer = null;
                if (_disposed) return;
                StartWatcher();
            };
            _rearmTimer.Start();
        }

        if (_dispatcher.CheckAccess()) Create();
        else { try { _dispatcher.BeginInvoke(Create); } catch { } }
    }

    private void MarkUnavailable()
    {
        bool changed;
        lock (_sync)
        {
            changed = !_unavailable && !_disposed;
            if (changed) _unavailable = true;
        }
        if (changed)
        {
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
            _rearmTimer?.Stop();
            _rearmTimer = null;
        }
        if (_dispatcher.CheckAccess()) StopTimers();
        else
        {
            try { _dispatcher.BeginInvoke(StopTimers); } catch { }
        }
    }
}
