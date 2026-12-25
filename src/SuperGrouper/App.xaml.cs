using System.IO;
using System.Threading;
using System.Windows;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;
using SuperGrouper.Views;

namespace SuperGrouper;

/// <summary>
/// Application entry point.
/// Handles single instance, logging, the tray icon and the lifecycle.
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

        // Centralized handling of unhandled exceptions: registered BEFORE
        // everything else, so that even a failure during startup is logged
        // (otherwise it would be a silent crash with no trace).
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Application data directory
        ConfigService.EnsureDataDirectory();
        // The maximum number of log files comes from the settings (clamped to
        // a minimum of 1): a change takes effect on the next restart.
        int maxLogFiles = Math.Max(1, ConfigService.LoadSettings().MaxLogFiles);
        _log = new Logger(System.IO.Path.Combine(ConfigService.DataDirectory, "debug.log"), maxFiles: maxLogFiles);
        _log.Info("SuperGrouper " + AppInfo.FullVersion + " started");

        // Single instance: if another instance is running, notify it and exit.
        _instanceMutex = new Mutex(true, @"Global\SuperGrouper.SingoloInstance", out _mutexOwned);
        if (!_mutexOwned)
        {
            _log.Info("Another instance is running: closing.");
            SingleInstanceSignal.SignalExistingInstance();
            _log.Info("Exit (multiple instance blocked).");
            Shutdown();
            return;
        }

        // Localization
        LocalizationService.Instance.Initialize();

        // Main service (panes, desktop host, tray)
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
            _log?.Info("SuperGrouper terminated.");
            _log?.Dispose();
            if (_mutexOwned)
            {
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
        }
        catch (Exception ex)
        {
            // Last resource: must not prevent shutdown
            try { File.AppendAllText(System.IO.Path.Combine(ConfigService.DataDirectory, "debug.log"), "Error in OnExit: " + ex + Environment.NewLine); } catch { }
        }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        _log.Error("Unhandled exception (UI thread)", e.Exception);
        e.Handled = true; // the app keeps running
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _log.Error("Unhandled exception (domain)", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log.Error("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

}

/// <summary>Application version and metadata.</summary>
public static class AppInfo
{
    public const string Version = "0.2.1.1";
    public const string Name = "SuperGrouper";

    public static string FullVersion
    {
        get
        {
            // The assembly version is already the full 4-part version
            // (0.2.1.1): note that Version.Build is the THIRD field, so
            // concatenating Version + Build would produce a wrong number.
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? v.ToString() : Version;
        }
    }
}