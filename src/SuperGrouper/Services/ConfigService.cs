using System.Collections.Concurrent;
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
/// - Versioned JSON structure with migrations.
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
    /// </summary>
    private static T LoadWithRecovery<T>(string file, Func<T> defaults, Func<T, T> migrate) where T : class
    {
        // Attempt on the main file
        var result = TryLoad<T>(file);
        if (result != null) return migrate(result);

        // Attempt on the backups, from the most recent
        if (Directory.Exists(BackupDirectory))
        {
            foreach (var backup in Directory.GetFiles(BackupDirectory, Path.GetFileName(file) + ".*.bak")
                         .OrderByDescending(f => f))
            {
                result = TryLoad<T>(backup);
                if (result != null)
                {
                    App.Log?.Warn($"Configuration {Path.GetFileName(file)} corrupted: restored from {Path.GetFileName(backup)}.");
                    return migrate(result);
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

    // ---------- Atomic writing ----------

    public static void SaveSettings(SettingsConfig settings)
    {
        settings.Version = SettingsConfig.CurrentVersion;
        SaveAtomic(SettingsFile, settings);
    }

    public static void SaveLayout(LayoutConfig layout)
    {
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

        _pendingWrites[file] = json;
        lock (_writerLock)
        {
            _writerTask ??= Task.Run(WriteLoop);
        }
        _writerSignal.Release();
    }

    // Pending writes keyed by file (latest wins) and the single worker that
    // drains them. The worker lives for the lifetime of the process:
    // FlushWrites guarantees that the last save completes before exit.
    private static readonly ConcurrentDictionary<string, string> _pendingWrites = new();
    private static Task? _writerTask;
    private static readonly object _writerLock = new();
    private static readonly SemaphoreSlim _writerSignal = new(0);
    private static int _inFlight;

    private static void WriteLoop()
    {
        while (true)
        {
            _writerSignal.Wait();
            // _inFlight stays > 0 for the whole drain: FlushWrites must not
            // return between dequeuing a write and performing it.
            Interlocked.Increment(ref _inFlight);
            try
            {
                foreach (var key in _pendingWrites.Keys.ToList())
                {
                    if (_pendingWrites.TryRemove(key, out var json))
                    {
                        try { WriteToFile(key, json); }
                        catch (Exception ex) { App.Log?.Error($"Async write of {key} failed", ex); }
                    }
                }
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }
    }

    /// <summary>
    /// Waits (best effort, with a timeout) for all pending writes to complete.
    /// Used at shutdown so that the last save is not lost.
    /// </summary>
    public static void FlushWrites(int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while ((!_pendingWrites.IsEmpty || Volatile.Read(ref _inFlight) > 0)
               && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(25);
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
            string backup = Path.Combine(BackupDirectory, $"{name}.{DateTime.Now:yyyyMMddHHmmss}.bak");
            File.Copy(file, backup, overwrite: true);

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

    // ---------- Migrations ----------

    private static SettingsConfig MigrateSettings(SettingsConfig s)
    {
        // Version 1: current format.
        // Future migrations will be added here based on s.Version.
        if (s.Version > SettingsConfig.CurrentVersion)
        {
            App.Log?.Warn($"settings.json version {s.Version} is newer than {SettingsConfig.CurrentVersion}: using it as is.");
        }
        s.Version = SettingsConfig.CurrentVersion;
        return s;
    }

    private static LayoutConfig MigrateLayout(LayoutConfig l)
    {
        if (l.Version > LayoutConfig.CurrentVersion)
        {
            App.Log?.Warn($"layout.json version {l.Version} is newer than {LayoutConfig.CurrentVersion}: using it as is.");
        }
        l.Version = LayoutConfig.CurrentVersion;
        // Defenses: removes malformed panes
        l.Panes.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Id));
        foreach (var p in l.Panes)
        {
            if (p.Items == null) p.Items = new List<string>();
            if (p.ItemOverrides == null) p.ItemOverrides = new();
            // The "mouse hover" compact mode was removed: older layouts may
            // still contain it, normalize it to the click mode.
            if (p.CollapseMode == CollapseMode.Hover) p.CollapseMode = CollapseMode.Click;
        }
        return l;
    }

    // ---------- Export / import ----------

    /// <summary>Exports settings.json and layout.json to a folder chosen by the user.</summary>
    public static void Export(string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        if (File.Exists(SettingsFile))
            File.Copy(SettingsFile, Path.Combine(targetDirectory, "settings.json"), true);
        if (File.Exists(LayoutFile))
            File.Copy(LayoutFile, Path.Combine(targetDirectory, "layout.json"), true);
    }

    /// <summary>
    /// Imports a configuration from a folder. The files are validated
    /// (readable JSON and compatible version) before replacement.
    /// Returns a result message.
    /// </summary>
    public static string Import(string sourceDirectory)
    {
        EnsureDataDirectory();
        var messages = new List<string>();

        string srcSettings = Path.Combine(sourceDirectory, "settings.json");
        string srcLayout = Path.Combine(sourceDirectory, "layout.json");

        if (!File.Exists(srcSettings) && !File.Exists(srcLayout))
            return "No configuration files found in the selected folder.";

        // Full validation BEFORE writing: an invalid layout.json must not
        // leave the settings already applied (import "cancelled"
        // but partial).
        SettingsConfig? s = null;
        if (File.Exists(srcSettings))
        {
            s = TryLoad<SettingsConfig>(srcSettings);
            if (s == null) return "Source settings.json is invalid (corrupted JSON). Import cancelled.";
            if (s.Version > SettingsConfig.CurrentVersion) return "Source settings.json has a newer version. Import cancelled.";
        }

        LayoutConfig? l = null;
        if (File.Exists(srcLayout))
        {
            l = TryLoad<LayoutConfig>(srcLayout);
            if (l == null) return "Source layout.json is invalid (corrupted JSON). Import cancelled.";
            if (l.Version > LayoutConfig.CurrentVersion) return "Source layout.json has a newer version. Import cancelled.";
        }

        // Wait for the asynchronous writes still queued: a save queued
        // before the import must not overwrite the files
        // just imported.
        FlushWrites();

        if (s != null)
        {
            SaveSettings(s);
            messages.Add("Impostazioni importate.");
        }

        if (l != null)
        {
            SaveLayout(l);
            messages.Add("Panes imported.");
        }

        return messages.Count > 0 ? string.Join(" ", messages) : "No changes made.";
    }
}