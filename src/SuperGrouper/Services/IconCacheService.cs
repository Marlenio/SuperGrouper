using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Cache of system icons (SHGetFileInfo).
/// Icons are retrieved from Windows' native associations and
/// stored in an LRU cache to reduce resource consumption.
/// Retrieval happens on background threads: the UI never blocks.
/// </summary>
public sealed class IconCacheService : IDisposable
{
    private const int MaxCacheEntries = 512;

    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
    private readonly SemaphoreSlim _throttle = new(4, 4); // max 4 concurrent requests

    /// <summary>Paths whose icon could not be loaded. Without this, every refresh
    /// of a directory asks the shell again for the same missing icon.</summary>
    private readonly ConcurrentDictionary<string, DateTime> _negative = new();
    private static readonly TimeSpan NegativeTtl = TimeSpan.FromMinutes(5);

    private bool IsNegativelyCached(string key)
    {
        if (!_negative.TryGetValue(key, out var when)) return false;
        if (DateTime.UtcNow - when < NegativeTtl) return true;
        _negative.TryRemove(key, out _);
        return false;
    }

    private void MarkNegative(string key)
    {
        if (_negative.Count > MaxCacheEntries) _negative.Clear();
        _negative[key] = DateTime.UtcNow;
    }

    private sealed class CacheEntry
    {
        public required BitmapSource Image { get; init; }
        public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Icon sizes in pixels per display mode.
    /// Aligned with the Windows desktop convention (small 32, medium 48,
    /// large 64): the default view shows the icons at the desktop size
    /// (48 px), not shrunk.</summary>
    public static int IconSizeFor(ViewMode mode) => mode switch
    {
        ViewMode.SmallIcons => 32,
        ViewMode.MediumIcons => 48,
        ViewMode.LargeIcons => 64,
        ViewMode.List => 16,
        _ => 48
    };

    /// <summary>
    /// Returns the icon for a path (synchronous, from the cache).
    /// If missing, starts asynchronous retrieval and returns null.
    /// </summary>
    public BitmapSource? GetCached(string path, int size)
    {
        return GetCachedByKey(Key(path, size));
    }

    private BitmapSource? GetCachedByKey(string key)
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            entry.LastUsed = DateTime.UtcNow;
            return entry.Image;
        }
        return null;
    }

    /// <summary>Retrieves the icon asynchronously and caches it.</summary>
    public async Task<BitmapSource?> GetOrLoadAsync(string path, int size, CancellationToken ct = default)
    {
        var cached = GetCached(path, size);
        if (cached != null) return cached;

        string key = Key(path, size);
        if (IsNegativelyCached(key)) return null;

        await _throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Double-check: another request may have loaded it
            cached = GetCachedByKey(key);
            if (cached != null) return cached;

            var image = await Task.Run(() => LoadIcon(path, size), ct).ConfigureAwait(false);
            if (image != null)
            {
                EvictIfNeeded();
                _cache[key] = new CacheEntry { Image = image };
            }
            else
            {
                MarkNegative(key);
            }
            return image;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            App.Log?.Warn($"Icon not available for {path}: {ex.Message}");
            return null;
        }
        finally
        {
            _throttle.Release();
        }
    }

    private static string Key(string path, int size) => path.ToLowerInvariant() + "|" + size;
    private static string CustomKey(string path, int size) => "custom|" + Key(path, size);

    /// <summary>
    /// Loads a CUSTOM icon chosen by the user: image files (.png/.jpg/...)
    /// are loaded directly as bitmaps, .ico/.lnk/.exe go through the shell.
    /// The result is cached like the system icons.
    /// </summary>
    public async Task<BitmapSource?> GetOrLoadCustomAsync(string iconPath, int size, CancellationToken ct = default)
    {
        string key = CustomKey(iconPath, size);
        var cached = GetCachedByKey(key);
        if (cached != null) return cached;
        if (IsNegativelyCached(key)) return null;

        await _throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            cached = GetCachedByKey(key);
            if (cached != null) return cached;

            var image = await Task.Run(() => IsImageFile(iconPath)
                ? LoadImageFile(iconPath, size)
                : LoadIcon(iconPath, size), ct).ConfigureAwait(false);
            if (image != null)
            {
                EvictIfNeeded();
                _cache[key] = new CacheEntry { Image = image };
            }
            else
            {
                MarkNegative(key);
            }
            return image;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            App.Log?.Warn($"Custom icon not available for {iconPath}: {ex.Message}");
            return null;
        }
        finally
        {
            _throttle.Release();
        }
    }

    private static bool IsImageFile(string path)
    {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";
    }

    private static BitmapSource? LoadImageFile(string path, int size)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            // Decode at the requested size instead of loading a potentially
            // huge image at full resolution into memory.
            bmp.DecodePixelWidth = Math.Max(1, size);
            // A stream, not a Uri: file names containing '#' or '%' would be
            // parsed as a URI fragment/escape and the icon would silently fail.
            using (var stream = File.OpenRead(path))
            {
                bmp.StreamSource = stream;
                bmp.EndInit();
            }
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            App.Log?.Warn($"Image not loadable for {path}: {ex.Message}");
            return null;
        }
    }

    private static BitmapSource? LoadIcon(string path, int size)
    {
        try
        {
            bool isDirectory = Directory.Exists(path);
            uint flags = ShellInterop.SHGFI_ICON |
                         (size <= 16 ? ShellInterop.SHGFI_SMALLICON : ShellInterop.SHGFI_LARGEICON);

            // For non-existent paths, uses file attributes (generic icon)
            if (!isDirectory && !File.Exists(path))
                flags |= ShellInterop.SHGFI_USEFILEATTRIBUTES;

            var info = new ShellInterop.SHFILEINFO();
            IntPtr result = ShellInterop.SHGetFileInfo(path,
                isDirectory ? ShellInterop.FILE_ATTRIBUTE_DIRECTORY : 0,
                ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<ShellInterop.SHFILEINFO>(), flags);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            try
            {
                // Creates the BitmapSource directly from the icon handle
                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    System.Windows.Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();

                if (size != 32 && size != 16)
                {
                    var scaled = new TransformedBitmap(source, new ScaleTransform(
                        (double)size / 32, (double)size / 32));
                    scaled.Freeze();
                    return scaled;
                }
                return source;
            }
            finally
            {
                ShellInterop.DestroyIcon(info.hIcon);
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn($"SHGetFileInfo failed for {path}: {ex.Message}");
            return null;
        }
    }

    private void EvictIfNeeded()
    {
        if (_cache.Count < MaxCacheEntries) return;
        // Removes the least-used entries until reaching 90% of capacity
        var oldest = _cache.OrderBy(kv => kv.Value.LastUsed).Take(_cache.Count - MaxCacheEntries * 9 / 10);
        foreach (var kv in oldest)
        {
            if (_cache.TryRemove(kv.Key, out _)) { }
        }
    }

    public void Clear()
    {
        _cache.Clear();
        _negative.Clear();
    }

    public void Dispose() => Clear();
}