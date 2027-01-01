using System.IO;
using System.Threading;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Automated tests for the real-file operations (copy/move): both the happy
/// path and the refusals that protect the user's data. Every test works inside
/// a dedicated temporary directory.
/// </summary>
public sealed class FileOperationTests : IDisposable
{
    private readonly string _root;

    public FileOperationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "SuperGrouperFileTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string PathIn(string name) => Path.Combine(_root, name);

    // ---------- copy / move ----------

    [Fact]
    public void PerformCopyOrMove_CopyFile_LeavesSourceIntact()
    {
        string src = PathIn("source.txt");
        string dst = PathIn("copy.txt");
        File.WriteAllText(src, "payload");

        DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: false, copy: true);

        Assert.Equal("payload", File.ReadAllText(src));
        Assert.Equal("payload", File.ReadAllText(dst));
    }

    [Fact]
    public void PerformCopyOrMove_MoveFile_RemovesSource()
    {
        string src = PathIn("source.txt");
        string dst = PathIn("moved.txt");
        File.WriteAllText(src, "payload");

        DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: false, copy: false);

        Assert.False(File.Exists(src));
        Assert.Equal("payload", File.ReadAllText(dst));
    }

    [Fact]
    public void PerformCopyOrMove_CopiesDirectoryTree()
    {
        string src = PathIn("tree");
        Directory.CreateDirectory(Path.Combine(src, "sub"));
        File.WriteAllText(Path.Combine(src, "a.txt"), "a");
        File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "b");
        string dst = PathIn("tree-copy");

        DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: true, copy: true);

        Assert.Equal("a", File.ReadAllText(Path.Combine(dst, "a.txt")));
        Assert.Equal("b", File.ReadAllText(Path.Combine(dst, "sub", "b.txt")));
        // A copy must never consume the original tree.
        Assert.Equal("a", File.ReadAllText(Path.Combine(src, "a.txt")));
    }

    // ---------- refusals: the user's data must never be at risk ----------

    [Fact]
    public void PerformCopyOrMove_SameSourceAndDestination_Throws()
    {
        string src = PathIn("same.txt");
        File.WriteAllText(src, "payload");

        Assert.Throws<IOException>(
            () => DirectoryPaneViewModel.PerformCopyOrMove(src, src, isDirectory: false, copy: true));
        Assert.Equal("payload", File.ReadAllText(src));
    }

    [Fact]
    public void PerformCopyOrMove_CopyDirectoryInsideItself_Throws()
    {
        string src = PathIn("self");
        Directory.CreateDirectory(Path.Combine(src, "inner"));
        File.WriteAllText(Path.Combine(src, "inner", "x.txt"), "x");

        Assert.Throws<IOException>(() =>
            DirectoryPaneViewModel.PerformCopyOrMove(src, Path.Combine(src, "inner", "self"), isDirectory: true, copy: true));
    }

    [Fact]
    public void PerformCopyOrMove_ExistingDestination_ThrowsAndKeepsBothFiles()
    {
        string src = PathIn("new.txt");
        string dst = PathIn("existing.txt");
        File.WriteAllText(src, "new");
        File.WriteAllText(dst, "existing");

        Assert.Throws<IOException>(
            () => DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: false, copy: true));

        Assert.Equal("new", File.ReadAllText(src));
        Assert.Equal("existing", File.ReadAllText(dst));
    }

    [Fact]
    public void PerformCopyOrMove_FailedCopy_LeavesNoTemporaryRemnants()
    {
        // A file held open without sharing makes File.Copy fail in the middle of
        // the recursive copy: the temporary destination must be cleaned up.
        string src = PathIn("locked-tree");
        Directory.CreateDirectory(src);
        string locked = Path.Combine(src, "locked.bin");
        File.WriteAllText(locked, "data");
        string dst = PathIn("locked-copy");

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() =>
                DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: true, copy: true));
        }

        Assert.False(Directory.Exists(dst));
        Assert.Empty(Directory.GetFileSystemEntries(_root, "*.tmp"));
    }

    [Fact]
    public void PerformCopyOrMove_CancelledToken_TouchesNothing()
    {
        string src = PathIn("cancel-src.txt");
        string dst = PathIn("cancel-dst.txt");
        File.WriteAllText(src, "payload");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            DirectoryPaneViewModel.PerformCopyOrMove(src, dst, isDirectory: false, copy: true, cts.Token));

        Assert.Equal("payload", File.ReadAllText(src));
        Assert.False(File.Exists(dst));
    }

    [Fact]
    public void CopyDirectoryRecursive_RefusesReparsePoints()
    {
        string src = PathIn("junction-src");
        string target = PathIn("junction-target");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "outside.txt"), "outside");

        try
        {
            Directory.CreateSymbolicLink(Path.Combine(src, "link"), target);
        }
        catch
        {
            return; // symbolic links cannot be created in this environment
        }

        string dst = PathIn("junction-copy");
        Assert.Throws<IOException>(() => DirectoryPaneViewModel.CopyDirectoryRecursive(src, dst));
        Assert.False(File.Exists(Path.Combine(dst, "link", "outside.txt")));
    }

    [Fact]
    public void CopyDirectoryRecursive_StopsAtMaxDepth()
    {
        string src = PathIn("deep");
        string current = src;
        // Short segment names: the tree must stay under the classic MAX_PATH so
        // that the failure comes from the depth limit, not from the path length.
        for (int i = 0; i <= DirectoryPaneViewModel.MaxCopyDepth; i++)
        {
            current = Path.Combine(current, "l");
            Directory.CreateDirectory(current);
        }
        string dst = PathIn("deep-copy");

        Assert.Throws<IOException>(() => DirectoryPaneViewModel.CopyDirectoryRecursive(src, dst));
    }

    // ---------- IsSubPath ----------

    [Theory]
    [InlineData(@"C:\Data", @"C:\Data\Sub\file.txt", true)]
    [InlineData(@"C:\Data", @"C:\Data", false)]           // a directory is not inside itself
    [InlineData(@"C:\Data\", @"C:\Data\Sub", true)]
    [InlineData(@"C:\Data", @"C:\Other\Sub", false)]
    [InlineData(@"C:\Data", @"C:\Data2\file.txt", false)] // a common prefix is not containment
    [InlineData(@"c:\data", @"C:\DATA\Sub", true)]        // case insensitive, like Windows
    public void IsSubPath_DetectsContainment(string parent, string candidate, bool expected)
        => Assert.Equal(expected, DirectoryPaneViewModel.IsSubPath(parent, candidate));
}

/// <summary>Tests for the pixel/DIP conversion used to place the panes: on a
/// display scaled to 125% or 150% the two units differ, and comparing them
/// directly puts the panes outside the visible area.</summary>
public sealed class MonitorDipTests
{
    private static MonitorInfo Monitor(int x, int y, int w, int h, int workH, double dpi) => new()
    {
        Id = @"\\.\DISPLAY1",
        Bounds = new System.Windows.Rect(x, y, w, h),
        WorkArea = new System.Windows.Rect(x, y, w, workH),
        IsPrimary = true,
        DpiX = dpi,
        DpiY = dpi
    };

    [Fact]
    public void ToDip_ScalesPhysicalPixelsByMonitorDpi()
    {
        var monitor = Monitor(0, 0, 2560, 1440, 1392, 120); // 125%
        var dip = MonitorService.ToDip(new System.Windows.Rect(1280, 700, 400, 300), monitor);

        Assert.Equal(1024, dip.X, 3);
        Assert.Equal(560, dip.Y, 3);
        Assert.Equal(320, dip.Width, 3);
        Assert.Equal(240, dip.Height, 3);
    }

    [Fact]
    public void ToDip_LeavesTheRectUnchangedAtNinetySixDpi()
    {
        var monitor = Monitor(0, 0, 1920, 1080, 1040, 96);
        var rect = new System.Windows.Rect(10, 20, 30, 40);
        Assert.Equal(rect, MonitorService.ToDip(rect, monitor));
    }

    [Fact]
    public void WorkAreaDip_ExcludesTheTaskbarInDip()
    {
        var monitor = Monitor(0, 0, 3440, 1440, 1392, 96); // 48 px taskbar
        var area = MonitorService.WorkAreaDip(monitor);

        Assert.Equal(1392, area.Bottom, 3);
        Assert.True(area.Bottom < monitor.Bounds.Bottom);
    }

    [Fact]
    public void WorkAreaPixels_FallsBackToBoundsWhenWorkAreaMissing()
    {
        var monitor = new MonitorInfo
        {
            Id = "X",
            Bounds = new System.Windows.Rect(0, 0, 800, 600),
            DpiX = 96,
            DpiY = 96
        };
        Assert.Equal(monitor.Bounds, MonitorService.WorkAreaPixels(monitor));
    }

    [Fact]
    public void ClampToMonitor_KeepsTheWindowInsideTheWorkArea()
    {
        var monitor = Monitor(0, 0, 1920, 1080, 1040, 96);
        var service = new MonitorService();

        var clamped = service.ClampToMonitor(new System.Windows.Point(1900, 1070),
            new System.Windows.Size(200, 100), monitor);

        Assert.Equal(1720, clamped.X, 3);   // right edge aligned with the work area
        Assert.Equal(940, clamped.Y, 3);    // bottom edge aligned above the taskbar
    }

    [Fact]
    public void ClampToMonitor_UsesDipOnScaledMonitors()
    {
        // 150%: the work area is 1280x688 DIP. A pane pushed past the physical
        // bottom must be pulled back inside the DIP work area.
        var monitor = Monitor(0, 0, 1920, 1080, 1032, 144);
        var service = new MonitorService();

        var clamped = service.ClampToMonitor(new System.Windows.Point(1500, 1000),
            new System.Windows.Size(300, 200), monitor);

        var area = MonitorService.WorkAreaDip(monitor);
        Assert.True(clamped.X + 300 <= area.Right + 0.001);
        Assert.True(clamped.Y + 200 <= area.Bottom + 0.001);
    }

    [Fact]
    public void ClampToMonitor_CentersAWindowLargerThanTheMonitor()
    {
        var monitor = Monitor(0, 0, 800, 600, 600, 96);
        var service = new MonitorService();

        var clamped = service.ClampToMonitor(new System.Windows.Point(0, 0),
            new System.Windows.Size(1000, 800), monitor);

        Assert.Equal(-100, clamped.X, 3);
        Assert.Equal(-100, clamped.Y, 3);
    }
}

/// <summary>Theme defaults are stored as #AARRGGBB while older configurations
/// use #RRGGBB: a strict comparison stopped customized panes from following
/// theme changes.</summary>
public sealed class ColorComparisonTests
{
    [Theory]
    [InlineData("#FF202326", "#202326", true)]
    [InlineData("#FFC8C8C8", "#C8C8C8", true)]
    [InlineData("#202326", "#FF202326", true)]
    [InlineData("#ff202326", "#202326", true)]
    [InlineData("#FF202326", "#C8C8C8", false)]
    [InlineData("#FF202326", "#FF202327", false)]
    [InlineData("", "#202326", false)]
    [InlineData(null, "#202326", false)]
    public void SameColorIgnoringAlpha_ComparesRgbOnly(string? a, string? b, bool expected)
        => Assert.Equal(expected, MainViewModel.SameColorIgnoringAlpha(a, b));
}
