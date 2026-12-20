using System.IO;
using System.Threading;
using System.Windows;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;
using SuperGrouper.Views;

namespace SuperGrouper;

/// <summary>
/// Punto di ingresso dell'applicazione.
/// Gestisce l'istanza singola, il logging, il tray icon e il ciclo di vita.
/// </summary>
public partial class App : System.Windows.Application
{
    private static Mutex? _instanceMutex;
    private bool _mutexOwned;
    private TrayService? _tray;
    private MainViewModel? _main;
    private static Logger _log = null!;

    public static Logger Log => _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Directory dati dell'applicazione
        ConfigService.EnsureDataDirectory();
        _log = new Logger(System.IO.Path.Combine(ConfigService.DataDirectory, "debug.log"));
        _log.Info("SuperGrouper " + AppInfo.Version + " avviato");

        // Istanza singola: se un'altra istanza è in esecuzione, la avvisa e esce.
        _instanceMutex = new Mutex(true, @"Global\SuperGrouper.SingoloInstance", out _mutexOwned);
        if (!_mutexOwned)
        {
            _log.Info("Altra istanza in esecuzione: chiusura.");
            SingleInstanceSignal.SignalExistingInstance();
            _log.Info("Chiusura (istanza multipla bloccata).");
            Shutdown();
            return;
        }

        // Gestione centralizzata delle eccezioni non gestite
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Localizzazione
        LocalizationService.Instance.Initialize();

        // Servizio principale (riquadri, host desktop, tray)
        _main = new MainViewModel(_log);
        _main.Start();

        _tray = new TrayService(_main);
        _tray.Initialize();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _tray?.Dispose();
            _main?.Shutdown();
            _log?.Info("SuperGrouper terminato.");
            _log?.Dispose();
            if (_mutexOwned)
            {
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
        }
        catch (Exception ex)
        {
            // Ultima risorsa: non deve impedire la chiusura
            try { File.AppendAllText(System.IO.Path.Combine(ConfigService.DataDirectory, "debug.log"), "Errore in OnExit: " + ex + Environment.NewLine); } catch { }
        }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        _log.Error("Eccezione non gestita (UI thread)", e.Exception);
        e.Handled = true; // l'app continua a funzionare
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _log.Error("Eccezione non gestita (dominio)", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log.Error("Eccezione task non osservata", e.Exception);
        e.SetObserved();
    }

}

/// <summary>Versione e metadati dell'applicazione.</summary>
public static class AppInfo
{
    public const string Version = "0.1.0";
    public const string Name = "SuperGrouper";

    public static string FullVersion
    {
        get
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? $"{Version}.{v.Build}" : Version;
        }
    }
}