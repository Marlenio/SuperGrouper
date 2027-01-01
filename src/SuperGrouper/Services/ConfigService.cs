using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Persistence of configurations in %APPDATA%\SuperGrouper\.
/// - Atomic saving (temporary file + replacement) to avoid corruption.
/// - Automatic backup of previous versions.
/// - Versioned JSON structure with migrations and semantic validation.
/// - Manual export/import of the entire configuration.
/// </summary>
public static class ConfigService
{
    // Default data folder: %APPDATA%\SuperGrouper.
    // Configure(...) allows automated tests to redirect it to a
    // temporary folder without touching the user's data.
    private static string _dataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SuperGrouper");

    public static string DataDirectory => _dataDirectory;

    public static string SettingsFile => Path.Combine(_dataDirectory, "settings.json");
    public static string LayoutFile => Path.Combine(_dataDirectory, "layout.json");
    public static string BackupDirectory => Path.Combine(_dataDirectory, "backups");

    /// <summary>Redirects the data folder (for use in automated tests only).</summary>
    public static void Configure(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private const int MaxBackups = 5;

    public static void EnsureDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BackupDirectory);
    }

    // ---------- Reading ----------

    public static SettingsConfig LoadSettings()
    {
        return LoadWithRecovery<SettingsConfig>(SettingsFile, () => new SettingsConfig(), MigrateSettings);
    }

    public static LayoutConfig LoadLayout()
    {
        return LoadWithRecovery<LayoutConfig>(LayoutFile, () => new LayoutConfig(), MigrateLayout);
    }

    /// <summary>
    /// Loads a JSON file with recovery from failures:
    /// 1. tries the main file;
    /// 2. if corrupted, tries the most recent backups;
    /// 3. if everything fails, uses the default values (and keeps the corrupted file).
    /// A newer configuration is never silently downgraded: it is left untouched
    /// and subsequent saves are rejected until the user resolves the version mismatch.
    /// </summary>
    private static T LoadWithRecovery<T>(string file, Func<T> defaults, Func<T, T> migrate) where T : class
    {
        var result = TryLoad<T>(file);
        if (result != null)
        {
            if (IsNewerVersionFile(file))
            {
                App.Log?.Warn($"Configuration {Path.GetFileName(file)} has a newer version: keeping the file unchanged.");
                return defaults();
            }

            try
            {
                return migrate(result);
            }
            catch (Exception ex)
            {
                App.Log?.Warn($"Migration/validation of {Path.GetFileName(file)} failed: {ex.Message}");
            }
        }

        // Attempt on the backups, from the most recent.
        if (Directory.Exists(BackupDirectory))
        {
            foreach (var backup in Directory.GetFiles(BackupDirectory, Path.GetFileName(file) + ".*.bak")
                         .OrderByDescending(f => f))
            {
                result = TryLoad<T>(backup);
                if (result == null || IsNewerVersionFile(backup)) continue;
                try
                {
                    var migrated = migrate(result);
                    App.Log?.Warn($"Configuration {Path.GetFileName(file)} corrupted: restored from {Path.GetFileName(backup)}.");
                    return migrated;
                }
                catch (Exception ex)
                {
                    App.Log?.Warn($"Backup {Path.GetFileName(backup)} is not usable: {ex.Message}");
                }
            }
        }

        if (File.Exists(file))
            App.Log?.Warn($"Configuration {Path.GetFileName(file)} corrupted: using default values.");
        else
            App.Log?.Info($"Configuration {Path.GetFileName(file)} missing (first start): using default values.");
        return defaults();
    }

    private static T? TryLoad<T>(string file) where T : class
    {
        try
        {
            if (!File.Exists(file)) return null;
            var text = File.ReadAllText(file, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(text)) return null;
            return JsonSerializer.Deserialize<T>(text, JsonOptions);
        }
        catch (Exception ex)
        {
            App.Log?.Warn($"Reading {file} failed: {ex.Message}");
            return null;
        }
    }

    private static bool IsNewerVersionFile(string file)
    {
        try
        {
            if (!File.Exists(file)) return false;
            using var document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
            if (!document.RootElement.TryGetProperty("Version", out var version) ||
                !version.TryGetInt32(out int value)) return false;
            int current = Path.GetFileName(file).StartsWith("settings.json", StringComparison.OrdinalIgnoreCase)
                ? SettingsConfig.CurrentVersion
                : LayoutConfig.CurrentVersion;
            return value > current;
        }
        catch
        {
            return false;
        }
    }

    private static void ThrowIfNewerVersionFile(string file)
    {
        if (IsNewerVersionFile(file))
            throw new InvalidDataException($"{Path.GetFileName(file)} has a newer version; refusing to overwrite it.");
    }

    // ---------- Atomic writing ----------

    public static void SaveSettings(SettingsConfig settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateSettings(settings);
        settings.Version = SettingsConfig.CurrentVersion;
        SaveAtomic(SettingsFile, settings);
    }

    public static void SaveLayout(LayoutConfig layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ValidateLayout(layout);
        layout.Version = LayoutConfig.CurrentVersion;
        SaveAtomic(LayoutFile, layout);
    }

    /// <summary>
    /// Asynchronous variant of <see cref="SaveLayout"/>: serialization happens
    /// immediately (on the calling thread, to capture the state at this moment),
    /// while the file I/O happens later on a background thread. Used for frequent
    /// saves (layout) so that the UI never waits for the disk.
    /// </summary>
    public static void SaveLayoutAsync(LayoutConfig layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ValidateLayout(layout);
        layout.Version = LayoutConfig.CurrentVersion;
        SaveAtomicAsync(LayoutFile, layout);
    }

    /// <summary>
    /// Atomic saving: writes to a temporary file in the same directory,
    /// then replaces the original file. The previous file is kept
    /// in the backups (rotation: at most MaxBackups copies per file).
    /// </summary>
    public static void SaveAtomic<T>(string file, T value)
    {
        EnsureDataDirectory();
        ThrowIfNewerVersionFile(file);
        WriteToFile(file, JsonSerializer.Serialize(value, JsonOptions));
    }

    /// <summary>
    /// Queues a save to be performed on a background thread: serialization
    /// happens immediately (on the calling thread), the file I/O later.
    /// A new save for the same file replaces the previous one (latest wins),
    /// so rapid saves don't pile up in the queue.
    /// </summary>
    public static void SaveAtomicAsync<T>(string file, T value)
    {
        EnsureDataDirectory();
        ThrowIfNewerVersionFile(file);
        string json;
        try
        {
            json = JsonSerializer.Serialize(value, JsonOptions);
        }
        catch (Exception ex)
        {
            App.Log?.Error($"Serialization of {file} failed", ex);
            throw;
        }

        lock (_writerLock)
        {
            _pendingWrites[file] = json;
            // Starting the worker while holding the same lock used by the
            // worker's empty-queue check prevents a lost enqueue race.
            _writerTask ??= Task.Run(WriteLoop);
        }
    }

    // Pending writes keyed by file (latest wins) and the single worker that
    // drains them. The worker exits when the queue is empty.
    private static readonly Dictionary<string, string> _pendingWrites = new(StringComparer.OrdinalIgnoreCase);
    private static Task? _writerTask;
    private static readonly object _writerLock = new();
    private static int _inFlight;
    private static bool _writeFailed;

    private static void WriteLoop()
    {
        while (true)
        {
            KeyValuePair<string, string>[] writes;
            lock (_writerLock)
            {
                if (_pendingWrites.Count == 0)
                {
                    _writerTask = null;
                    Volatile.Write(ref _inFlight, 0);
                    return;
                }

                writes = _pendingWrites.ToArray();
                _pendingWrites.Clear();
                Volatile.Write(ref _inFlight, writes.Length);
            }

            foreach (var write in writes)
            {
                try { WriteToFile(write.Key, write.Value); }
                catch (Exception ex)
                {
                    _writeFailed = true;
                    App.Log?.Error($"Async write of {write.Key} failed", ex);
                }
            }

            Volatile.Write(ref _inFlight, 0);
        }
    }

    /// <summary>
    /// Waits for all pending writes to complete. Returns false on timeout;
    /// callers that need durability must check the result.
    /// </summary>
    public static bool FlushWrites(int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            lock (_writerLock)
            {
                if (_pendingWrites.Count == 0 && Volatile.Read(ref _inFlight) == 0)
                {
                    bool succeeded = !_writeFailed;
                    _writeFailed = false;
                    return succeeded;
                }
            }
            Thread.Sleep(25);
        }

        lock (_writerLock)
        {
            return _pendingWrites.Count == 0 && Volatile.Read(ref _inFlight) == 0 && !_writeFailed;
        }
    }

    private static void WriteToFile(string file, string json)
    {
        // Unique temporary name: a synchronous and an asynchronous save
        // never collide on the same ".tmp" file.
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json, Encoding.UTF8);

            if (File.Exists(file))
            {
                BackupFile(file);
                File.Replace(temp, file, null);
            }
            else
            {
                File.Move(temp, file);
            }
        }
        catch (Exception ex)
        {
            App.Log?.Error($"Saving {file} failed", ex);
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    private static void BackupFile(string file)
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            string name = Path.GetFileName(file);
            // Milliseconds plus a GUID prevent two saves in the same second
            // from overwriting the same backup.
            string backup = Path.Combine(BackupDirectory,
                $"{name}.{DateTime.Now:yyyyMMddHHmmssfff}.{Guid.NewGuid():N}.bak");
            File.Copy(file, backup, overwrite: false);

            // Backup rotation
            var all = Directory.GetFiles(BackupDirectory, name + ".*.bak").OrderByDescending(f => f);
            int i = 0;
            foreach (var old in all)
            {
                if (++i > MaxBackups)
                {
                    try { File.Delete(old); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn($"Backup of {file} failed: {ex.Message}");
        }
    }

    // ---------- Validation and migrations ----------

    private static SettingsConfig MigrateSettings(SettingsConfig s)
    {
        if (s.Version > SettingsConfig.CurrentVersion)
            throw new InvalidDataException($"settings.json version {s.Version} is newer than {SettingsConfig.CurrentVersion}.");
        ValidateSettings(s);
        s.Version = SettingsConfig.CurrentVersion;
        return s;
    }

    private static LayoutConfig MigrateLayout(LayoutConfig l)
    {
        if (l.Version > LayoutConfig.CurrentVersion)
            throw new InvalidDataException($"layout.json version {l.Version} is newer than {LayoutConfig.CurrentVersion}.");
        ValidateLayout(l);
        l.Version = LayoutConfig.CurrentVersion;
        return l;
    }

    private static void ValidateSettings(SettingsConfig s)
    {
        if (string.IsNullOrWhiteSpace(s.Language)) s.Language = "system";
        s.Language = s.Language.ToLowerInvariant() is "it" or "en" or "system"
            ? s.Language.ToLowerInvariant()
            : "system";
        if (!Enum.IsDefined(s.Theme)) s.Theme = ThemeMode.Auto;
        s.SnapGridSize = Math.Max(1, s.SnapGridSize);
        s.DirectoryRefreshSeconds = Math.Max(0, s.DirectoryRefreshSeconds);
        s.MaxLogFiles = Math.Max(1, s.MaxLogFiles);
        if (string.IsNullOrWhiteSpace(s.HotkeyToggleVisibility)) s.HotkeyToggleVisibility = "Ctrl+Alt+G";
        if (string.IsNullOrWhiteSpace(s.HotkeyBringToFront)) s.HotkeyBringToFront = "Ctrl+Alt+F";
    }

    private static void ValidateLayout(LayoutConfig l)
    {
        l.Panes ??= new List<PaneConfig>();
        l.Panes.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Id));

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in l.Panes)
        {
            if (!ids.Add(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            p.Items ??= new List<string>();
            p.ItemOverrides ??= new Dictionary<string, PaneItemOverride>();
            p.ItemOverrides = p.ItemOverrides
                .Where(kv => kv.Value != null)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            p.Width = Math.Max(1, p.Width);
            p.Height = Math.Max(1, p.Height);
            p.BackgroundOpacity = Math.Clamp(p.BackgroundOpacity, 0.3, 1.0);
            p.FontSize = Math.Clamp(p.FontSize, 1, 72);
            foreach (var ov in p.ItemOverrides.Values)
                ov.IconScale = Math.Clamp(ov.IconScale, 0.25, 4.0);
            // The "mouse hover" compact mode was removed: older layouts may
            // still contain it, normalize it to the click mode.
            if (p.CollapseMode == CollapseMode.Hover) p.CollapseMode = CollapseMode.Click;
        }
    }

    // ---------- Export / import ----------

    /// <summary>Exports settings.json and layout.json to a folder chosen by the user.</summary>
    public static void Export(string targetDirectory)
    {
        if (!FlushWrites())
            throw new IOException("Pending configuration writes did not complete; export cancelled.");
        Directory.CreateDirectory(targetDirectory);
        if (File.Exists(SettingsFile))
            File.Copy(SettingsFile, Path.Combine(targetDirectory, "settings.json"), true);
        if (File.Exists(LayoutFile))
            File.Copy(LayoutFile, Path.Combine(targetDirectory, "layout.json"), true);
    }

    /// <summary>
    /// Imports a configuration from a folder. The files are validated
    /// (readable JSON, compatible version and semantic validation) before replacement.
    /// Returns a result message.
    /// </summary>
    public static string Import(string sourceDirectory)
    {
        Import(sourceDirectory, out string message);
        return message;
    }

    /// <summary>Imports a configuration and reports whether it was applied.</summary>
    public static bool Import(string sourceDirectory, out string message)
    {
        EnsureDataDirectory();
        var messages = new List<string>();

        string srcSettings = Path.Combine(sourceDirectory, "settings.json");
        string srcLayout = Path.Combine(sourceDirectory, "layout.json");

        if (!File.Exists(srcSettings) && !File.Exists(srcLayout))
        {
            message = "No configuration files found in the selected folder.";
            return false;
        }

        // Full validation BEFORE writing: an invalid layout.json must not
        // leave the settings already applied (import "cancelled"
        // but partial).
        SettingsConfig? s = null;
        if (File.Exists(srcSettings))
        {
            s = TryLoad<SettingsConfig>(srcSettings);
            if (s == null)
            {
                message = "Source settings.json is invalid (corrupted JSON). Import cancelled.";
                return false;
            }
            if (s.Version > SettingsConfig.CurrentVersion)
            {
                message = "Source settings.json has a newer version. Import cancelled.";
                return false;
            }
            s = MigrateSettings(s);
        }

        LayoutConfig? l = null;
        if (File.Exists(srcLayout))
        {
            l = TryLoad<LayoutConfig>(srcLayout);
            if (l == null)
            {
                message = "Source layout.json is invalid (corrupted JSON). Import cancelled.";
                return false;
            }
            if (l.Version > LayoutConfig.CurrentVersion)
            {
                message = "Source layout.json has a newer version. Import cancelled.";
                return false;
            }
            l = MigrateLayout(l);
        }

        // Wait for the asynchronous writes still queued: a save queued
        // before the import must not overwrite the files just imported.
        if (!FlushWrites())
        {
            message = "Pending configuration writes did not complete. Import cancelled.";
            return false;
        }

        byte[]? oldSettings = File.Exists(SettingsFile) ? File.ReadAllBytes(SettingsFile) : null;
        byte[]? oldLayout = File.Exists(LayoutFile) ? File.ReadAllBytes(LayoutFile) : null;
        try
        {
            if (s != null)
            {
                SaveSettings(s);
                messages.Add("Settings imported.");
            }

            if (l != null)
            {
                SaveLayout(l);
                messages.Add("Panes imported.");
            }
        }
        catch
        {
            // Best-effort rollback of the first file if the second write fails.
            try
            {
                if (oldSettings != null) File.WriteAllBytes(SettingsFile, oldSettings);
                else if (File.Exists(SettingsFile)) File.Delete(SettingsFile);
                if (oldLayout != null) File.WriteAllBytes(LayoutFile, oldLayout);
                else if (File.Exists(LayoutFile)) File.Delete(LayoutFile);
            }
            catch (Exception rollbackEx)
            {
                App.Log?.Error("Configuration import rollback failed", rollbackEx);
            }
            throw;
        }

        message = messages.Count > 0 ? string.Join(" ", messages) : "No changes made.";
        return true;
    }
}
