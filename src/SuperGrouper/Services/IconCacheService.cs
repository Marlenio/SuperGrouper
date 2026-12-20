using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Cache delle icone di sistema (SHGetFileInfo).
/// Le icone vengono recuperate dalle associazioni native di Windows e
/// memorizzate in una cache LRU per ridurre il consumo di risorse.
/// Il recupero avviene su thread di background: l'UI non si blocca mai.
/// </summary>
public sealed class IconCacheService : IDisposable
{
    private const int MaxCacheEntries = 512;

    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
    private readonly SemaphoreSlim _throttle = new(4, 4); // max 4 richieste concorrenti

    private sealed class CacheEntry
    {
        public required BitmapSource Image { get; init; }
        public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Dimensioni icona in pixel per modalità di visualizzazione.
    /// Allineate alla convenzione desktop di Windows (piccole 32, medie 48,
    /// grandi 64): la vista predefinita mostra le icone alla dimensione del
    /// desktop (48 px), non rimpicciolite.</summary>
    public static int IconSizeFor(ViewMode mode) => mode switch
    {
        ViewMode.SmallIcons => 32,
        ViewMode.MediumIcons => 48,
        ViewMode.LargeIcons => 64,
        ViewMode.List => 16,
        _ => 48
    };

    /// <summary>
    /// Restituisce l'icona per un percorso (sincrona, dalla cache).
    /// Se assente, avvia il recupero asincrono e restituisce null.
    /// </summary>
    public BitmapSource? GetCached(string path, int size)
    {
        var key = Key(path, size);
        if (_cache.TryGetValue(key, out var entry))
        {
            entry.LastUsed = DateTime.UtcNow;
            return entry.Image;
        }
        return null;
    }

    /// <summary>Recupera l'icona in modo asincrono e la mette in cache.</summary>
    public async Task<BitmapSource?> GetOrLoadAsync(string path, int size, CancellationToken ct = default)
    {
        var cached = GetCached(path, size);
        if (cached != null) return cached;

        await _throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Doppio controllo: un'altra richiesta potrebbe averla caricata
            cached = GetCached(path, size);
            if (cached != null) return cached;

            var image = await Task.Run(() => LoadIcon(path, size), ct).ConfigureAwait(false);
            if (image != null)
            {
                EvictIfNeeded();
                _cache[Key(path, size)] = new CacheEntry { Image = image };
            }
            return image;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            App.Log?.Warn($"Icona non disponibile per {path}: {ex.Message}");
            return null;
        }
        finally
        {
            _throttle.Release();
        }
    }

    private static string Key(string path, int size) => path.ToLowerInvariant() + "|" + size;

    private static BitmapSource? LoadIcon(string path, int size)
    {
        try
        {
            bool isDirectory = Directory.Exists(path);
            uint flags = ShellInterop.SHGFI_ICON |
                         (size <= 16 ? ShellInterop.SHGFI_SMALLICON : ShellInterop.SHGFI_LARGEICON);

            // Per percorsi inesistenti usa gli attributi di file (icona generica)
            if (!isDirectory && !File.Exists(path))
                flags |= ShellInterop.SHGFI_USEFILEATTRIBUTES;

            var info = new ShellInterop.SHFILEINFO();
            IntPtr result = ShellInterop.SHGetFileInfo(path,
                isDirectory ? ShellInterop.FILE_ATTRIBUTE_DIRECTORY : 0,
                ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<ShellInterop.SHFILEINFO>(), flags);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            try
            {
                // Crea il BitmapSource direttamente dall'handle dell'icona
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
            App.Log?.Warn($"SHGetFileInfo fallito per {path}: {ex.Message}");
            return null;
        }
    }

    private void EvictIfNeeded()
    {
        if (_cache.Count < MaxCacheEntries) return;
        // Rimuove le voci meno usate fino a raggiungere il 90% della capienza
        var oldest = _cache.OrderBy(kv => kv.Value.LastUsed).Take(_cache.Count - MaxCacheEntries * 9 / 10);
        foreach (var kv in oldest)
        {
            if (_cache.TryRemove(kv.Key, out _)) { }
        }
    }

    public void Clear() => _cache.Clear();

    public void Dispose() => _cache.Clear();
}