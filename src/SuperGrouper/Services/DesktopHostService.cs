using System.Windows.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Integrazione con il desktop di Windows.
///
/// Strategia principale ("integrata"): le finestre dei riquadri restano
/// finestre top-level ma vengono posizionate nella z-order immediatamente
/// sopra la finestra host del desktop (Progman/WorkerW): sopra lo sfondo,
/// dietro le finestre delle applicazioni, assenti da barra delle
/// applicazioni e Alt+Tab (stile WS_EX_TOOLWINDOW).
///
/// Nota tecnica: le finestre NON vengono agganciate con SetParent alla host.
/// Le finestre WPF con AllowsTransparency sono "layered" e DWM non le
/// compone come finestre figlie di Progman/WorkerW (resterebbero invisibili
/// pur essendo "visibili" per Win32). Tenendole top-level con la z-order
/// gestita si ottiene lo stesso risultato visivo — riquadri sul desktop,
/// dietro le finestre — preservando angoli arrotondati e trasparenza.
///
/// La tecnica usa solo API documentate (FindWindow/EnumWindows/SetWindowPos)
/// più il messaggio 0x052C inviato a Progman per chiedere a Explorer di
/// creare la WorkerW: è lo stesso meccanismo usato da altri tool di
/// wallpaper. Nessun DLL injection, nessuna modifica alla shell.
///
/// Modalità alternativa ("fallback"): se la finestra host non può essere
/// trovata (configurazioni particolari di Windows), i riquadri funzionano
/// come finestre normali tenute in fondo alla z-order. Tutte le altre
/// funzionalità restano disponibili.
///
/// Riavvio di Explorer: un timer verifica periodicamente che la finestra
/// host sia ancora valida; in caso contrario le finestre vengono
/// riposizionate automaticamente sul nuovo layer del desktop.
/// </summary>
public sealed class DesktopHostService : IDisposable
{
    /// <summary>Finestra host corrente (WorkerW o Progman). IntPtr.Zero se fallback.</summary>
    public IntPtr HostWindow { get; private set; } = IntPtr.Zero;

    /// <summary>true se l'integrazione diretta con il desktop è attiva.</summary>
    public bool IsIntegrated { get; private set; }

    /// <summary>Avviato quando la finestra host cambia (riavvio di Explorer).</summary>
    public event Action<IntPtr>? HostChanged;

    private readonly MonitorService _monitors = new();
    private DispatcherTimer? _watchTimer;
    private uint _explorerPid;

    public void Initialize()
    {
        _explorerPid = GetExplorerPid();
        HostWindow = FindDesktopHost();
        IsIntegrated = HostWindow != IntPtr.Zero;

        if (!IsIntegrated)
        {
            App.Log?.Warn("Integrazione desktop diretta non disponibile: modalità alternativa (finestre in fondo alla z-order).");
        }
        else
        {
            App.Log?.Info("Integrazione desktop attiva (finestra host 0x" + HostWindow.ToString("X") + ").");
        }

        // Verifica periodica: rileva riavvio di Explorer o perdita della host
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _watchTimer.Tick += (s, e) => CheckHost();
        _watchTimer.Start();
    }

    /// <summary>
    /// Trova la finestra desktop: prima la WorkerW dietro le icone,
    /// poi Progman come ultima spiaggia.
    /// </summary>
    private IntPtr FindDesktopHost()
    {
        try
        {
            IntPtr progman = ShellInterop.FindWindow("Progman", null);
            if (progman == IntPtr.Zero) return IntPtr.Zero;

            // Chiede a Explorer di creare la WorkerW dietro le icone del desktop
            ShellInterop.SendMessageTimeout(progman, ShellInterop.WM_SPAWN_WORKERW, IntPtr.Zero,
                new IntPtr(ShellInterop.WORKERW_MAGIC), ShellInterop.SMTO_NORMAL, 1000, out _);

            // Cerca la WorkerW che condivide la Progman come genitore
            IntPtr workerw = IntPtr.Zero;
            ShellInterop.EnumWindows((topHandle, _) =>
            {
                IntPtr defView = ShellInterop.FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    // Questa finestra contiene le icone: la WorkerW cercata è
                    // la sorella successiva
                    workerw = ShellInterop.FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (workerw != IntPtr.Zero && ShellInterop.IsWindow(workerw))
                return workerw;

            // Some Windows configurations keep the icons directly in Progman
            return progman;
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Ricerca finestra desktop fallita: " + ex.Message);
            return IntPtr.Zero;
        }
    }

    private void CheckHost()
    {
        try
        {
            bool valid = HostWindow != IntPtr.Zero && ShellInterop.IsWindow(HostWindow);
            if (valid)
            {
                // Verifica che appartenga ancora a explorer.exe
                ShellInterop.GetWindowThreadProcessId(HostWindow, out uint pid);
                valid = pid == _explorerPid;
            }

            if (!valid)
            {
                App.Log?.Info("Finestra host desktop non più valida: nuovo aggancio in corso.");
                _explorerPid = GetExplorerPid();
                HostWindow = FindDesktopHost();
                IsIntegrated = HostWindow != IntPtr.Zero;
                HostChanged?.Invoke(HostWindow);
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Verifica finestra host fallita: " + ex.Message);
        }
    }

    /// <summary>Applica lo stile "non nella barra delle applicazioni / Alt+Tab" a una finestra.</summary>
    public static void ApplyDesktopWindowStyle(IntPtr hwnd)
    {
        try
        {
            IntPtr exStyle = ShellInterop.GetWindowLongPtr(hwnd, ShellInterop.GWL_EXSTYLE);
            exStyle = new IntPtr(exStyle.ToInt64() | ShellInterop.WS_EX_TOOLWINDOW);
            ShellInterop.SetWindowLongPtr(hwnd, ShellInterop.GWL_EXSTYLE, exStyle);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Applicazione stile finestra fallita: " + ex.Message);
        }
    }

    /// <summary>
    /// Prepara una finestra per il layer del desktop: stile "niente taskbar/Alt+Tab"
    /// e posizionamento nella z-order immediatamente sopra la finestra host.
    /// </summary>
    public void AttachWindow(IntPtr hwnd)
    {
        ApplyDesktopWindowStyle(hwnd);
        PlaceAtDesktopLayer(hwnd);
    }

    /// <summary>
    /// Riporta una finestra sul layer del desktop (dopo un Show da nascosta,
    /// dopo il riavvio di Explorer o alla creazione del riquadro).
    /// </summary>
    public void PlaceAtDesktopLayer(IntPtr hwnd)
    {
        try
        {
            // Ancoraggio alla host desktop; in fallback a Progman, infine in fondo.
            IntPtr after = HostWindow != IntPtr.Zero
                ? HostWindow
                : ShellInterop.FindWindow("Progman", null);
            if (after == IntPtr.Zero) after = ShellInterop.HWND_BOTTOM;

            ShellInterop.SetWindowPos(hwnd, after, 0, 0, 0, 0,
                ShellInterop.SWP_NOMOVE | ShellInterop.SWP_NOSIZE | ShellInterop.SWP_NOACTIVATE);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Posizionamento sul layer desktop fallito: " + ex.Message);
        }
    }

    /// <summary>Stacca una finestra dalla host (prima della chiusura).</summary>
    public static void DetachWindow(IntPtr hwnd)
    {
        try
        {
            if (ShellInterop.GetParent(hwnd) != IntPtr.Zero)
                ShellInterop.SetParent(hwnd, IntPtr.Zero);
        }
        catch { }
    }

    private static uint GetExplorerPid()
    {
        try
        {
            var process = System.Diagnostics.Process.GetProcessesByName("explorer");
            if (process.Length > 0) return (uint)process[0].Id;
        }
        catch { }
        return 0;
    }

    public void Dispose()
    {
        _watchTimer?.Stop();
        _watchTimer = null;
    }
}