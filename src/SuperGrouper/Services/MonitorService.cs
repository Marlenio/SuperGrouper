using System.Runtime.InteropServices;
using System.Windows;

namespace SuperGrouper.Services;

/// <summary>Information about a connected monitor.</summary>
public sealed class MonitorInfo
{
    public required string Id { get; init; }
    public required System.Windows.Rect Bounds { get; init; }

    /// <summary>Monitor area minus the taskbar/docked bars (rcWork).</summary>
    public System.Windows.Rect WorkArea { get; init; } = System.Windows.Rect.Empty;

    public bool IsPrimary { get; init; }
    public double DpiX { get; init; } = 96;
    public double DpiY { get; init; } = 96;

    /// <summary>Complete display signature used to detect DPI/work-area changes.</summary>
    public string Signature => $"{Id}|{WorkArea.X},{WorkArea.Y},{WorkArea.Width},{WorkArea.Height}|{DpiX},{DpiY}";

    public System.Windows.Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);
}

/// <summary>
/// Monitor and DPI detection (multi-monitor support).
/// Uses EnumDisplayMonitors/GetMonitorInfo (documented APIs) and GetDpiForMonitor.
/// </summary>
public sealed class MonitorService
{
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    private const int MDT_EFFECTIVE_DPI = 0;

    // The monitor list is queried very often (every step of a pane drag, for
    // every pane). EnumDisplayMonitors + GetMonitorInfo + GetDpiForMonitor are
    // not free, so the list is cached briefly and explicitly invalidated when a
    // display change is detected.
    private List<MonitorInfo>? _cache;
    private DateTime _cacheStamp;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMilliseconds(250);

    /// <summary>List of the current monitors, ordered by position (cached).</summary>
    public List<MonitorInfo> GetMonitors()
    {
        var now = DateTime.UtcNow;
        if (_cache != null && now - _cacheStamp < CacheTtl) return _cache;
        _cache = ReadMonitors();
        _cacheStamp = now;
        return _cache;
    }

    /// <summary>Drops the cached monitor list (resolution, DPI or work-area change).</summary>
    public void InvalidateCache() => _cache = null;

    private static List<MonitorInfo> ReadMonitors()
    {
        var list = new List<MonitorInfo>();
        try
        {
            ShellInterop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, hdc, ref rect, lParam) =>
            {
                var mi = new ShellInterop.MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<ShellInterop.MONITORINFOEX>() };
                if (ShellInterop.GetMonitorInfoEx(hMon, ref mi))
                {
                    uint dpiX = 96, dpiY = 96;
                    try
                    {
                        int hr = GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out dpiX, out dpiY);
                        if (hr != 0) { dpiX = 96; dpiY = 96; }
                    }
                    catch { dpiX = 96; dpiY = 96; }

                    // The device name is stable across resolution and DPI changes;
                    // an id built from the bounds was not.
                    string id = string.IsNullOrWhiteSpace(mi.szDevice)
                        ? $"{mi.rcMonitor.Left},{mi.rcMonitor.Top},{mi.rcMonitor.Width},{mi.rcMonitor.Height}"
                        : mi.szDevice.ToUpperInvariant();

                    list.Add(new MonitorInfo
                    {
                        Id = id,
                        Bounds = new System.Windows.Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height),
                        WorkArea = new System.Windows.Rect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Width, mi.rcWork.Height),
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
            App.Log?.Warn("EnumDisplayMonitors failed: " + ex.Message);
        }

        // Fallback primary monitor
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

    /// <summary>Primary monitor.</summary>
    public MonitorInfo GetPrimary()
    {
        var monitors = GetMonitors();
        // Exception-free fallback: First(m => m.IsPrimary) would throw if
        // no monitor were flagged as primary (rare configurations).
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>
    /// Finds the monitor containing the given point (physical pixels); if none,
    /// the primary one. Used to restore the monitor associated with a pane.
    /// </summary>
    public MonitorInfo FindMonitorContaining(System.Windows.Point point)
    {
        var monitors = GetMonitors();
        return monitors.FirstOrDefault(m => m.Bounds.Contains(point))
               ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>
    /// Finds the monitor hosting a WPF window: the window geometry is in
    /// device-independent units, the monitor bounds in physical pixels, so the
    /// point is converted before the search.
    /// </summary>
    public MonitorInfo FindMonitorContainingDip(System.Windows.Point dipPoint, double dpiScaleX, double dpiScaleY)
        => FindMonitorContaining(new System.Windows.Point(dipPoint.X * dpiScaleX, dipPoint.Y * dpiScaleY));

    /// <summary>
    /// Finds the monitor associated with a saved ID; if it is no longer present,
    /// tries the saved center, otherwise uses the primary monitor.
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
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>Work area of the monitor in physical pixels (taskbar excluded);
    /// falls back to the full bounds when it is not available.</summary>
    public static System.Windows.Rect WorkAreaPixels(MonitorInfo monitor)
        => monitor.WorkArea.IsEmpty ? monitor.Bounds : monitor.WorkArea;

    /// <summary>Converts a rectangle expressed in physical pixels into WPF
    /// device-independent units for this monitor.</summary>
    public static System.Windows.Rect ToDip(System.Windows.Rect rect, MonitorInfo monitor)
    {
        double sx = monitor.DpiX > 0 ? monitor.DpiX / 96.0 : 1.0;
        double sy = monitor.DpiY > 0 ? monitor.DpiY / 96.0 : 1.0;
        if (Math.Abs(sx - 1.0) < 0.001 && Math.Abs(sy - 1.0) < 0.001) return rect;
        return new System.Windows.Rect(rect.X / sx, rect.Y / sy, rect.Width / sx, rect.Height / sy);
    }

    /// <summary>Work area converted to DIP: the unit WPF window geometry uses.</summary>
    public static System.Windows.Rect WorkAreaDip(MonitorInfo monitor)
        => ToDip(WorkAreaPixels(monitor), monitor);

    /// <summary>Clamps a position so it stays within a monitor's visible area
    /// (the work area: the taskbar is excluded, panes never hide behind it).
    /// The position and the size are WPF DIP, the monitor rectangle is physical
    /// pixels: both are compared in DIP, otherwise on a display scaled to
    /// 125% or 150% the pane is placed outside the visible area.</summary>
    public System.Windows.Point ClampToMonitor(System.Windows.Point point, System.Windows.Size size, MonitorInfo monitor)
    {
        var area = WorkAreaDip(monitor);
        double x = Math.Max(area.Left, Math.Min(point.X, area.Right - size.Width));
        double y = Math.Max(area.Top, Math.Min(point.Y, area.Bottom - size.Height));
        // If the pane is larger than the monitor, center it
        if (size.Width > area.Width) x = area.Left + (area.Width - size.Width) / 2;
        if (size.Height > area.Height) y = area.Top + (area.Height - size.Height) / 2;
        return new System.Windows.Point(x, y);
    }
}