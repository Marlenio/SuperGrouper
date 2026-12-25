using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SuperGrouper.Models;
using SuperGrouper.Services;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Item contained in a pane.
/// In virtual panes it represents a REFERENCE to an original item
/// (the file is never duplicated or moved); in panes associated with
/// a directory it represents the actual content of the directory.
/// </summary>
public sealed class PaneItemViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private ImageSource? _icon;
    private bool _exists = true;

    /// <summary>Path of the original item (or URL for links).</summary>
    public required string Path { get; init; }

    /// <summary>Manual order (virtual panes only).</summary>
    public int ManualOrder { get; set; }

    /// <summary>Custom display name (virtual panes only): the original file
    /// is never renamed, only the label shown in the pane changes.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Custom icon file (.ico/.png/.jpg): replaces the system icon.</summary>
    public string? CustomIconPath { get; set; }

    /// <summary>Icon scale relative to the pane's icon size (0.25 - 4.0).</summary>
    public double IconScale { get; set; } = 1.0;

    /// <summary>Icon size actually shown (pane size × scale), updated by
    /// LoadIconAsync; the item template binds the Image to this value.</summary>
    public int IconDisplaySize
    {
        get => _iconDisplaySize;
        set { if (_iconDisplaySize != value) { _iconDisplaySize = value; OnPropertyChanged(); OnPropertyChanged(nameof(IconCellWidth)); } }
    }
    private int _iconDisplaySize = 48;

    /// <summary>Width of the cell in the icon panel: at least the standard
    /// 76 px, wider when the icon is scaled up.</summary>
    public int IconCellWidth => Math.Max(76, _iconDisplaySize + 4);

    /// <summary>Applies a persisted override (name/icon/scale) to the item.</summary>
    public void ApplyOverride(Models.PaneItemOverride ov)
    {
        DisplayName = string.IsNullOrWhiteSpace(ov.DisplayName) ? null : ov.DisplayName;
        CustomIconPath = string.IsNullOrWhiteSpace(ov.IconPath) ? null : ov.IconPath;
        IconScale = Math.Clamp(ov.IconScale, 0.25, 4.0);
        OnPropertyChanged(nameof(Name));
    }

    /// <summary>The override record matching this item, for persistence
    /// (null when the item has no customization left).</summary>
    public Models.PaneItemOverride? BuildOverride()
    {
        if (DisplayName == null && CustomIconPath == null && Math.Abs(IconScale - 1.0) < 0.01)
            return null;
        return new Models.PaneItemOverride
        {
            DisplayName = DisplayName,
            IconPath = CustomIconPath,
            IconScale = IconScale
        };
    }

    public string Name
    {
        get
        {
            if (!string.IsNullOrEmpty(DisplayName)) return DisplayName!;
            if (IsUrl) return Path;
            try { return System.IO.Path.GetFileName(Path.TrimEnd(System.IO.Path.DirectorySeparatorChar)) ; }
            catch { return Path; }
        }
    }

    public bool IsUrl => Path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      || Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                      || Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    public bool IsDirectory { get; set; }

    public long Size { get; set; }
    public DateTime Modified { get; set; }

    /// <summary>Human-readable size (list view).</summary>
    public string SizeText
    {
        get
        {
            if (IsDirectory) return "";
            const double KB = 1024.0, MB = KB * 1024, GB = MB * 1024;
            if (Size < KB) return Size + " B";
            if (Size < MB) return (Size / KB).ToString("0.#") + " KB";
            if (Size < GB) return (Size / MB).ToString("0.#") + " MB";
            return (Size / GB).ToString("0.#") + " GB";
        }
    }
    public string Extension
    {
        get
        {
            try { return System.IO.Path.GetExtension(Path).ToLowerInvariant(); }
            catch { return ""; }
        }
    }

    public string TypeDescription
    {
        get
        {
            if (IsUrl) return "URL";
            if (IsDirectory) return LocalizationService.Instance.Get("Item_TypeFolder");
            // Uppercase extension only ("TXT"): the old format produced
            // duplicates like "TXT .txt" and an empty string with no extension.
            string ext = Extension.TrimStart('.');
            return ext.Length > 0 ? ext.ToUpperInvariant() : LocalizationService.Instance.Get("Item_TypeFile");
        }
    }

    /// <summary>false if the original item no longer exists (references only).</summary>
    public bool Exists
    {
        get => _exists;
        set { if (_exists != value) { _exists = value; OnPropertyChanged(); } }
    }

    public ImageSource? Icon
    {
        get => _icon;
        set { if (_icon != value) { _icon = value; OnPropertyChanged(); } }
    }

    /// <summary>Verifies that the original item exists (never modifies it).</summary>
    public void VerifyExists()
    {
        if (IsUrl) { Exists = true; return; }
        try
        {
            Exists = System.IO.Directory.Exists(Path) || System.IO.File.Exists(Path);
            if (Exists)
            {
                IsDirectory = System.IO.Directory.Exists(Path);
                if (!IsDirectory)
                {
                    var fi = new FileInfo(Path);
                    Size = fi.Length;
                    Modified = fi.LastWriteTime;
                }
                else
                {
                    Modified = System.IO.Directory.GetLastWriteTime(Path);
                }
            }
        }
        catch
        {
            // Unreachable network resources: don't block, mark as unverified
            Exists = false;
        }
        OnPropertyChanged(nameof(Exists));
    }

    /// <summary>Loads the icon asynchronously: a custom icon file when set
    /// (image or .ico), otherwise the system icon from the cache. The bitmap
    /// is scaled by IconScale and the shown size is published in IconDisplaySize.</summary>
    public async Task LoadIconAsync(IconCacheService iconCache, int size)
    {
        try
        {
            double scale = Math.Clamp(IconScale, 0.25, 4.0);
            IconDisplaySize = Math.Max(8, (int)Math.Round(size * scale));
            ImageSource? img = null;
            if (!string.IsNullOrEmpty(CustomIconPath))
                img = await iconCache.GetOrLoadCustomAsync(CustomIconPath!, size);
            img ??= await iconCache.GetOrLoadAsync(Path, size);
            if (img is BitmapSource bmp && Math.Abs(scale - 1.0) > 0.01)
            {
                var scaled = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
                scaled.Freeze();
                img = scaled;
            }
            if (img != null) Icon = img;
        }
        catch { }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Sorting of pane items. Pure logic, testable
/// independently of the graphical interface.
/// </summary>
public static class PaneSorter
{
    public static List<PaneItemViewModel> Sort(IEnumerable<PaneItemViewModel> items, SortField field, SortDirection direction)
    {
        var list = items.ToList();
        StringComparison cmp = StringComparison.CurrentCultureIgnoreCase;

        IComparer<PaneItemViewModel> comparer = field switch
        {
            SortField.Name => Comparer<PaneItemViewModel>.Create((a, b) => string.Compare(a.Name, b.Name, cmp)),
            SortField.Type => Comparer<PaneItemViewModel>.Create((a, b) =>
            {
                int c = string.Compare(a.Extension, b.Extension, cmp);
                return c != 0 ? c : string.Compare(a.Name, b.Name, cmp);
            }),
            SortField.Modified => Comparer<PaneItemViewModel>.Create((a, b) => a.Modified.CompareTo(b.Modified)),
            SortField.Size => Comparer<PaneItemViewModel>.Create((a, b) => a.Size.CompareTo(b.Size)),
            SortField.Manual => Comparer<PaneItemViewModel>.Create((a, b) => a.ManualOrder.CompareTo(b.ManualOrder)),
            _ => Comparer<PaneItemViewModel>.Create((a, b) => string.Compare(a.Name, b.Name, cmp))
        };

        list.Sort(comparer);
        if (direction == SortDirection.Descending) list.Reverse();
        return list;
    }

    /// <summary>Filter for text search (name or path).</summary>
    public static List<PaneItemViewModel> Filter(IEnumerable<PaneItemViewModel> items, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return items.ToList();
        return items.Where(i =>
            i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            i.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }
}