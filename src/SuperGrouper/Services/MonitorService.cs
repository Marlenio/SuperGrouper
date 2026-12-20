using System.Runtime.InteropServices;
using System.Windows;

namespace SuperGrouper.Services;

/// <summary>Informazioni su un monitor connesso.</summary>
public sealed class MonitorInfo
{
    public required string Id { get; init; }
    public required System.Windows.Rect Bounds { get; init; }
    public bool IsPrimary { get; init; }
    public double DpiX { get; init; } = 96;
    public double DpiY { get; init; } = 96;

    public System.Windows.Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);
}

/// <summary>
/// Rilevamento monitor e DPI (supporto multi-monitor).
/// Usa EnumDisplayMonitors/GetMonitorInfo (API documentate) e GetDpiForMonitor.
/// </summary>
public sealed class MonitorService
{
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out double dpiX, out double dpiY);

    private const int MDT_EFFECTIVE_DPI = 0;

    /// <summary>Elenco dei monitor correnti, ordinati per posizione.</summary>
    public List<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        try
        {
            ShellInterop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, hdc, ref rect, lParam) =>
            {
                var mi = new ShellInterop.MONITORINFO { cbSize = (uint)Marshal.SizeOf<ShellInterop.MONITORINFO>() };
                if (ShellInterop.GetMonitorInfo(hMon, ref mi))
                {
                    double dpiX = 96, dpiY = 96;
                    try { GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out dpiX, out dpiY); } catch { }

                    list.Add(new MonitorInfo
                    {
                        Id = $"{mi.rcMonitor.Left},{mi.rcMonitor.Top},{mi.rcMonitor.Width},{mi.rcMonitor.Height}",
                        Bounds = new System.Windows.Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height),
                        IsPrimary = (mi.dwFlags & 1) != 0,
                        DpiX = dpiX,
                        DpiY = dpiY
                    });
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("EnumDisplayMonitors fallito: " + ex.Message);
        }

        // Monitor primario di riserva
        if (list.Count == 0)
        {
            list.Add(new MonitorInfo
            {
                Id = "primary",
                Bounds = new System.Windows.Rect(0, 0,
                    SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight),
                IsPrimary = true
            });
        }
        return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    /// <summary>Monitor principale.</summary>
    public MonitorInfo GetPrimary() => GetMonitors().FirstOrDefault(m => m.IsPrimary) ?? GetMonitors().First();

    /// <summary>
    /// Trova il monitor che contiene il punto indicato; se nessuno, il principale.
    /// Usato per ripristinare il monitor associato a un riquadro.
    /// </summary>
    public MonitorInfo FindMonitorContaining(System.Windows.Point point)
    {
        var monitors = GetMonitors();
        return monitors.FirstOrDefault(m => m.Bounds.Contains(point)) ?? monitors.First(m => m.IsPrimary);
    }

    /// <summary>
    /// Trova il monitor associato a un ID salvato; se non più presente,
    /// prova con il centro salvato, altrimenti usa il monitor principale.
    /// </summary>
    public MonitorInfo ResolveMonitor(string? monitorId, System.Windows.Point? fallbackCenter)
    {
        var monitors = GetMonitors();
        if (!string.IsNullOrEmpty(monitorId))
        {
            var exact = monitors.FirstOrDefault(m => m.Id == monitorId);
            if (exact != null) return exact;
        }
        if (fallbackCenter.HasValue)
        {
            var containing = monitors.FirstOrDefault(m => m.Bounds.Contains(fallbackCenter.Value));
            if (containing != null) return containing;
        }
        return monitors.First(m => m.IsPrimary);
    }

    /// <summary>Clampa una posizione perché resti nell'area visibile di un monitor.</summary>
    public System.Windows.Point ClampToMonitor(System.Windows.Point point, System.Windows.Size size, MonitorInfo monitor)
    {
        double x = Math.Max(monitor.Bounds.Left, Math.Min(point.X, monitor.Bounds.Right - size.Width));
        double y = Math.Max(monitor.Bounds.Top, Math.Min(point.Y, monitor.Bounds.Bottom - size.Height));
        // Se il riquadro è più grande del monitor, lo centra
        if (size.Width > monitor.Bounds.Width) x = monitor.Bounds.Left + (monitor.Bounds.Width - size.Width) / 2;
        if (size.Height > monitor.Bounds.Height) y = monitor.Bounds.Top + (monitor.Bounds.Height - size.Height) / 2;
        return new System.Windows.Point(x, y);
    }
}