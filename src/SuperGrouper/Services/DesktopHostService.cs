using System.Windows.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Integration with the Windows desktop.
///
/// Main strategy ("integrated"): the pane windows remain
/// top-level windows but are positioned in the z-order immediately
/// above the desktop host window (Progman/WorkerW): above the background,
/// behind application windows, absent from the taskbar
/// and Alt+Tab (WS_EX_TOOLWINDOW style).
///
/// Technical note: the windows are NOT attached to the host with SetParent.
/// WPF windows with AllowsTransparency are "layered" and DWM does not
/// compose them as child windows of Progman/WorkerW (they would remain invisible
/// even though they are "visible" to Win32). Keeping them top-level with managed z-order
/// achieves the same visual result — panes on the desktop,
/// behind windows — while preserving rounded corners and transparency.
///
/// The technique uses only documented APIs (FindWindow/EnumWindows/SetWindowPos)
/// plus message 0x052C sent to Progman to ask Explorer to
/// create the WorkerW: it is the same mechanism used by other wallpaper tools.
/// No DLL injection, no shell modification.
///
/// Alternative mode ("fallback"): if the host window cannot be
/// found (particular Windows configurations), the panes work
/// as normal windows kept at the bottom of the z-order. All other
/// functionality remains available.
///
/// Explorer restart: a timer periodically checks that the host window
/// is still valid; otherwise the windows are
/// automatically repositioned on the new desktop layer.
/// </summary>
public sealed class DesktopHostService : IDisposable
{
    /// <summary>Current host window (WorkerW or Progman). IntPtr.Zero if fallback.</summary>
    public IntPtr HostWindow { get; private set; } = IntPtr.Zero;

    /// <summary>true if direct integration with the desktop is active.</summary>
    public bool IsIntegrated { get; private set; }

    /// <summary>Raised when the host window changes (Explorer restart).</summary>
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

        // Periodic check: detects Explorer restart or loss of the host
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _watchTimer.Tick += (s, e) => CheckHost();
        _watchTimer.Start();
    }

    /// <summary>
    /// Finds the desktop window: first the WorkerW behind the icons,
    /// then Progman as a last resort.
    /// </summary>
    private IntPtr FindDesktopHost()
    {
        try
        {
            IntPtr progman = ShellInterop.FindWindow("Progman", null);
            if (progman == IntPtr.Zero) return IntPtr.Zero;

            // Asks Explorer to create the WorkerW behind the desktop icons
            ShellInterop.SendMessageTimeout(progman, ShellInterop.WM_SPAWN_WORKERW, IntPtr.Zero,
                new IntPtr(ShellInterop.WORKERW_MAGIC), ShellInterop.SMTO_NORMAL, 1000, out _);

            // Finds the WorkerW that shares Progman as its parent
            IntPtr workerw = IntPtr.Zero;
            ShellInterop.EnumWindows((topHandle, _) =>
            {
                IntPtr defView = ShellInterop.FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    // This window contains the icons: the WorkerW we are looking for is
                    // the next sibling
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
                // Checks that it still belongs to explorer.exe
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

    /// <summary>Applies the "not in the taskbar / Alt+Tab" style to a window.</summary>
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
    /// Prepares a window for the desktop layer: "no taskbar/Alt+Tab" style
    /// and positioning in the z-order immediately above the host window.
    /// </summary>
    public void AttachWindow(IntPtr hwnd)
    {
        ApplyDesktopWindowStyle(hwnd);
        PlaceAtDesktopLayer(hwnd);
    }

    /// <summary>
    /// Brings a window back to the desktop layer (after a Show from hidden,
    /// after an Explorer restart, or when the pane is created).
    /// </summary>
    public void PlaceAtDesktopLayer(IntPtr hwnd)
    {
        try
        {
            // Anchoring to the desktop host; in fallback to Progman, finally at the bottom.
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

    /// <summary>Detaches a window from the host (before closing).</summary>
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