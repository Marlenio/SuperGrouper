using System.IO;
using System.Windows.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Monitoraggio di una directory per i riquadri associati.
/// - FileSystemWatcher per gli aggiornamenti in tempo reale (con debounce).
/// - Aggiornamento periodico di riserva (configurabile), nel caso il watcher
///   non funzioni correttamente (adhè alcune risorse di rete).
/// - Aggiornamento manuale disponibile.
/// - Le risorse di rete non raggiungibili non bloccano mai l'applicazione:
///   gli errori vengono catturati e segnalati, con nuovo tentativo ai refresh.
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

    /// <summary>true se l'ultima verifica ha rilevato la directory irraggiungibile.</summary>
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
            // Directory di rete irraggiungibile, permessi, ecc.
            App.Log?.Warn($"Watcher non attivo per {_path}: {ex.Message}");
            MarkUnavailable();
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        // Debounce: raggruppa gli eventi in un solo aggiornamento (500 ms)
        try
        {
            _dispatcher.BeginInvoke(() =>
            {
                _debounceTimer?.Stop();
                _debounceTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _debounceTimer.Stop();
                _debounceTimer.Tick += (s, e2) =>
                {
                    _debounceTimer.Stop();
                    RaiseChanged();
                };
                _debounceTimer.Start();
            });
        }
        catch { }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        App.Log?.Warn($"Errore watcher per {_path}: {e.GetException().Message}");
        MarkUnavailable();
        // Riprova a riattivare il watcher al prossimo refresh periodico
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

    /// <summary>Imposta l'intervallo di aggiornamento periodico (secondi; 0 = disattivato).</summary>
    public void SetRefreshInterval(int seconds)
    {
        _periodicTimer?.Stop();
        if (seconds <= 0) return;
        _periodicTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _periodicTimer.Tick += (s, e) =>
        {
            // Se il watcher era in errore, prova a riattivarlo
            if (_unavailable) StartWatcher();
            RaiseChanged();
        };
        _periodicTimer.Start();
    }

    /// <summary>Aggiornamento manuale immediato.</summary>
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