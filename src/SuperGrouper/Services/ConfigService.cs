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

    /// <summary>Upper bound for the size of a configuration file we are willing
    /// to read: protects startup from a damaged or hostile payload.</summary>
    private const long MaxConfigFileBytes = 8 * 1024 * 1024;

    /// <summary>Configuration files on disk that were written by a NEWER version
    /// of the application. Those files are kept untouched and saving them stays
    /// refused until the mismatch is resolved: the user must be told about it
    /// instead of silently working on an empty configuration.</summary>
    private static readonly HashSet<string> _blockedFiles = new(StringComparer.OrdinalIgnoreCase);

    public static bool ConfigurationVersionBlocked
    {
        get { lock (_blockedFiles) return _blockedFiles.Count > 0; }
    }

    public static void EnsureDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BackupDirectory);
        CleanOrphanTempFiles();
    }

    /// <summary>Removes the *.tmp files left behind by a killed process.
    /// Only files older than a day are touched, so a save in progress is
    /// never deleted.</summary>
    private static void CleanOrphanTempFiles()
    {
        try
        {
            foreach (var tmp in Directory.GetFiles(DataDirectory, "*.tmp"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(tmp) < DateTime.UtcNow.AddDays(-1))
                        File.Delete(tmp);
                }
                catch { }
            }
        }
        catch { }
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
                lock (_blockedFiles) _blockedFiles.Add(file);
                App.Log?.Warn($"Configuration {Path.GetFileName(file)} has a newer version: keeping the file unchanged and refusing to overwrite it.");
                return defaults();
            }

            try
            {
                var migrated = migrate(result);
                // The file proved readable and valid: keep an immutable copy
                // that backup rotation can never evict.
                SaveLastKnownGood(file);
                return migrated;
            }
            catch (Exception ex)
            {
                App.Log?.Warn($"Migration/validation of {Path.GetFileName(file)} failed: {ex.Message}");
            }
        }

        // Attempt on the backups, from the most recent. The order comes from
        // the timestamp embedded in the name, not from a string comparison of
        // the whole path (older backups were named with a different width).
        if (Directory.Exists(BackupDirectory))
        {
            foreach (var backup in Directory.GetFiles(BackupDirectory, Path.GetFileName(file) + ".*.bak")
                         .OrderByDescending(f => BackupStamp(f, Path.GetFileName(file))))
            {
                result = TryLoad<T>(backup);
                if (result == null || IsNewerVersionFile(backup)) continue;
                try
                {
                    var migrated = migrate(result);
                    App.Log?.Warn($"Configuration {Path.GetFileName(file)} corrupted: restored from {Path.GetFileName(backup)}.");
                    try { File.Copy(backup, LastKnownGoodFile(file), overwrite: true); } catch { }
                    return migrated;
                }
                catch (Exception ex)
                {
                    App.Log?.Warn($"Backup {Path.GetFileName(backup)} is not usable: {ex.Message}");
                }
            }

            // Last resort: the immutable "last known good" snapshot, which the
            // rotation of the rotating backups can never evict.
            string good = LastKnownGoodFile(file);
            var goodResult = TryLoad<T>(good);
            if (goodResult != null && !IsNewerVersionFile(good))
            {
                try
                {
                    var migrated = migrate(goodResult);
                    App.Log?.Warn($"Configuration {Path.GetFileName(file)} corrupted: restored from the last known good snapshot.");
                    return migrated;
                }
                catch (Exception ex)
                {
                    App.Log?.Warn($"Last known good snapshot is not usable: {ex.Message}");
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
            long size = new FileInfo(file).Length;
            if (size > MaxConfigFileBytes)
            {
                App.Log?.Warn($"Reading {file} skipped: {size} bytes exceed the {MaxConfigFileBytes} byte limit.");
                return null;
            }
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

    // The version probe runs on every save; caching it per file stamp avoids
    // re-parsing the whole configuration each time.
    private static readonly Dictionary<string, (DateTime Stamp, bool Newer)> _versionProbe =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool IsNewerVersionFile(string file)
    {
        try
        {
            if (!File.Exists(file)) return false;
            var stamp = File.GetLastWriteTimeUtc(file);
            lock (_versionProbe)
            {
                if (_versionProbe.TryGetValue(file, out var cached) && cached.Stamp == stamp)
                    return cached.Newer;
            }

            bool newer = ProbeNewerVersion(file);
            lock (_versionProbe) { _versionProbe[file] = (stamp, newer); }
            return newer;
        }
        catch
        {
            return false;
        }
    }

    private static bool ProbeNewerVersion(string file)
    {
        if (new FileInfo(file).Length > MaxConfigFileBytes) return false;
        using var document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
        if (!document.RootElement.TryGetProperty("Version", out var version) ||
            !version.TryGetInt32(out int value)) return false;
        int current = Path.GetFileName(file).StartsWith("settings.json", StringComparison.OrdinalIgnoreCase)
            ? SettingsConfig.CurrentVersion
            : LayoutConfig.CurrentVersion;
        return value > current;
    }

    private static void ThrowIfNewerVersionFile(string file)
    {
        bool blocked;
        lock (_blockedFiles) blocked = _blockedFiles.Contains(file);
        if (blocked || IsNewerVersionFile(file))
            throw new InvalidDataException($"{Path.GetFileName(file)} has a newer version; refusing to overwrite it.");
    }

    /// <summary>Restores a configuration file to an exact previous content,
    /// through the same atomic path used by normal saving (never a bare
    /// WriteAllBytes on the live file).</summary>
    private static void RestoreFile(string file, byte[]? content)
    {
        if (content == null)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }

        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        lock (FileLockFor(file))
        {
            File.WriteAllBytes(temp, content);
            try { File.Replace(temp, file, null); }
            catch (FileNotFoundException) { File.Move(temp, file); }
        }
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
        ValidateForSave(layout);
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
        ValidateForSave(layout);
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
            // The queue is no longer idle: FlushWrites must wait until the
            // worker drains it.
            _writesDrained.Reset();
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
    private static readonly ManualResetEventSlim _writesDrained = new(true);

    // Writes to the same file are serialized, so a synchronous save (import,
    // export) and the background worker never race on the same target.
    private static readonly Dictionary<string, object> _fileLocks = new(StringComparer.OrdinalIgnoreCase);

    private static object FileLockFor(string file)
    {
        lock (_writerLock)
        {
            if (!_fileLocks.TryGetValue(file, out var gate))
                _fileLocks[file] = gate = new object();
            return gate;
        }
    }

    private static void WriteLoop()
    {
        try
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
                        _writesDrained.Set();
                        return;
                    }

                    writes = _pendingWrites.ToArray();
                    _pendingWrites.Clear();
                    Volatile.Write(ref _inFlight, writes.Length);
                    _writesDrained.Reset();
                }

                foreach (var write in writes)
                {
                    try { WriteToFile(write.Key, write.Value); }
                    catch (Exception ex)
                    {
                        lock (_writerLock) _writeFailed = true;
                        App.Log?.Error($"Async write of {write.Key} failed", ex);
                    }
                }

                Volatile.Write(ref _inFlight, 0);
            }
        }
        finally
        {
            // Whatever happens, the worker must never stay registered as the
            // active one: otherwise every later save would be queued and
            // silently never written, including the final shutdown save.
            lock (_writerLock)
            {
                _writerTask = null;
                Volatile.Write(ref _inFlight, 0);
                _writesDrained.Set();
            }
        }
    }

    /// <summary>
    /// Waits for all pending writes to complete. Returns false on timeout or
    /// when a queued write failed; callers that need durability must check the
    /// result.
    /// </summary>
    public static bool FlushWrites(int timeoutMs = 3000)
    {
        // Waiting on an event instead of polling the queue every 25 ms keeps
        // the UI thread parked until the worker really finishes.
        bool drained = _writesDrained.Wait(timeoutMs);
        lock (_writerLock)
        {
            bool succeeded = drained
                && _pendingWrites.Count == 0
                && Volatile.Read(ref _inFlight) == 0
                && !_writeFailed;
            _writeFailed = false;
            return succeeded;
        }
    }

    private static void WriteToFile(string file, string json)
    {
        // Unique temporary name: a synchronous and an asynchronous save
        // never collide on the same ".tmp" file.
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        lock (FileLockFor(file))
        {
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    // Ask the device to commit: without it a power loss can
                    // leave a zero-length configuration behind.
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(file))
                {
                    // The recovery copy is mandatory: replacing the file
                    // without one would destroy the only good version.
                    BackupFile(file);
                    try
                    {
                        File.Replace(temp, file, null);
                    }
                    catch (FileNotFoundException)
                    {
                        // The file vanished between the check and the replace.
                        File.Move(temp, file);
                    }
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
    }

    /// <summary>Copies the current file into the rotating backups. Failures are
    /// reported to the caller: a configuration file must never be replaced when
    /// its recovery copy could not be written.</summary>
    private static void BackupFile(string file)
    {
        Directory.CreateDirectory(BackupDirectory);
        string name = Path.GetFileName(file);
        // Fixed-width UTC timestamp, so the name sorts chronologically; the
        // GUID keeps two saves in the same millisecond distinct.
        string backup = Path.Combine(BackupDirectory,
            $"{name}.{DateTime.UtcNow:yyyyMMddHHmmssfff}.{Guid.NewGuid():N}.bak");
        File.Copy(file, backup, overwrite: false);

        // Backup rotation. The "last known good" snapshot uses a different name
        // pattern, so the rotation can never evict it.
        var all = Directory.GetFiles(BackupDirectory, name + ".*.bak")
                           .OrderByDescending(f => BackupStamp(f, name));
        int i = 0;
        foreach (var old in all)
        {
            if (++i > MaxBackups)
            {
                try { File.Delete(old); } catch { }
            }
        }
    }

    /// <summary>Immutable copy of the last configuration that loaded and
    /// validated correctly. Excluded from the backup rotation.</summary>
    private static string LastKnownGoodFile(string file) =>
        Path.Combine(BackupDirectory, "lastgood-" + Path.GetFileName(file));

    private static void SaveLastKnownGood(string file)
    {
        try
        {
            if (!File.Exists(file)) return;
            Directory.CreateDirectory(BackupDirectory);
            File.Copy(file, LastKnownGoodFile(file), overwrite: true);
        }
        catch (Exception ex)
        {
            App.Log?.Warn($"Cannot update the last known good snapshot of {Path.GetFileName(file)}: {ex.Message}");
        }
    }

    /// <summary>Timestamp embedded in a backup name, used to order the recovery
    /// attempts: files saved by older builds have names with a different width,
    /// so comparing whole paths as strings is not reliable.</summary>
    private static long BackupStamp(string backupPath, string fileName)
    {
        string name = Path.GetFileName(backupPath);
        if (!name.StartsWith(fileName + ".", StringComparison.OrdinalIgnoreCase)) return 0;
        string rest = name.Substring(fileName.Length + 1);
        int dot = rest.IndexOf('.');
        string digits = dot > 0 ? rest.Substring(0, dot) : rest;
        return long.TryParse(digits, out long stamp) ? stamp : 0;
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
            NormalizePaneValues(p);
        }
    }

    /// <summary>Validation applied on saving. Unlike the load-time validation it
    /// never changes the identity of a pane (no new ids, no removal): the pane
    /// windows are keyed by id, so rewriting an id here would silently detach
    /// the live window from its configuration.</summary>
    private static void ValidateForSave(LayoutConfig l)
    {
        l.Panes ??= new List<PaneConfig>();
        foreach (var p in l.Panes)
        {
            if (p == null) continue;
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            NormalizePaneValues(p);
        }
    }

    private static void NormalizePaneValues(PaneConfig p)
    {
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

    // ---------- Export / import ----------

    /// <summary>Exports settings.json and layout.json to a folder chosen by the user.</summary>
    public static void Export(string targetDirectory)
    {
        if (!FlushWrites())
            throw new IOException("Pending configuration writes did not complete; export cancelled.");
        Directory.CreateDirectory(targetDirectory);

        // Both files are staged first: if the second copy fails, the folder
        // keeps its previous (consistent) pair instead of a mixed one.
        string? stageSettings = null, stageLayout = null;
        try
        {
            if (File.Exists(SettingsFile))
            {
                stageSettings = Path.Combine(targetDirectory, "settings.json.export.tmp");
                File.Copy(SettingsFile, stageSettings, overwrite: true);
            }
            if (File.Exists(LayoutFile))
            {
                stageLayout = Path.Combine(targetDirectory, "layout.json.export.tmp");
                File.Copy(LayoutFile, stageLayout, overwrite: true);
            }

            if (stageSettings != null)
                File.Move(stageSettings, Path.Combine(targetDirectory, "settings.json"), overwrite: true);
            if (stageLayout != null)
                File.Move(stageLayout, Path.Combine(targetDirectory, "layout.json"), overwrite: true);
        }
        catch
        {
            foreach (var stage in new[] { stageSettings, stageLayout })
            {
                try { if (stage != null && File.Exists(stage)) File.Delete(stage); } catch { }
            }
            throw;
        }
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
        bool settingsWritten = false, layoutWritten = false;
        try
        {
            if (s != null)
            {
                SaveSettings(s);
                settingsWritten = true;
                messages.Add("Settings imported.");
            }

            if (l != null)
            {
                SaveLayout(l);
                layoutWritten = true;
                messages.Add("Panes imported.");
            }
        }
        catch
        {
            // Roll back only the files actually written, through the atomic
            // path: a bare WriteAllBytes would truncate the live file and, on a
            // crash halfway through, leave an unrecoverable configuration.
            try
            {
                if (settingsWritten) RestoreFile(SettingsFile, oldSettings);
                if (layoutWritten) RestoreFile(LayoutFile, oldLayout);
            }
            catch (Exception rollbackEx)
            {
                App.Log?.Error("Configuration import rollback failed", rollbackEx);
            }
            throw;
        }

        // An imported file is compatible by construction: the "newer version"
        // block recorded at startup no longer applies.
        lock (_blockedFiles) _blockedFiles.Clear();

        message = messages.Count > 0 ? string.Join(" ", messages) : "No changes made.";
        return true;
    }
}
