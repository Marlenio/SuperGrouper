using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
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

    public string Name
    {
        get
        {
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
            // Solo l'estensione maiuscola ("TXT"): il formato vecchio produceva
            // duplicazioni tipo "TXT .txt" e una stringa vuota senza estensione.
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

    /// <summary>Loads the icon asynchronously from the system cache.</summary>
    public async Task LoadIconAsync(IconCacheService iconCache, int size)
    {
        try
        {
            var img = await iconCache.GetOrLoadAsync(Path, size);
            Icon = img;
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