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
                    App.Log?.Warn($"Configurazione {Path.GetFileName(file)} corrotta: ripristinata da {Path.GetFileName(backup)}.");
                    return migrate(result);
                }
            }
        }

        if (File.Exists(file))
            App.Log?.Warn($"Configurazione {Path.GetFileName(file)} corrotta: uso valori predefiniti.");
        else
            App.Log?.Info($"Configurazione {Path.GetFileName(file)} assente (primo avvio): uso valori predefiniti.");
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
            App.Log?.Warn($"Lettura di {file} fallita: {ex.Message}");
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
    /// Atomic saving: writes to a temporary file in the same directory,
    /// then replaces the original file. The previous file is kept
    /// in the backups (rotation: at most MaxBackups copies per file).
    /// </summary>
    public static void SaveAtomic<T>(string file, T value)
    {
        EnsureDataDirectory();
        string temp = file + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(value, JsonOptions);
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
            App.Log?.Error($"Salvataggio di {file} fallito", ex);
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
            App.Log?.Warn($"Backup di {file} fallito: {ex.Message}");
        }
    }

    // ---------- Migrations ----------

    private static SettingsConfig MigrateSettings(SettingsConfig s)
    {
        // Version 1: current format.
        // Future migrations will be added here based on s.Version.
        if (s.Version > SettingsConfig.CurrentVersion)
        {
            App.Log?.Warn($"settings.json con versione {s.Version} più recente di {SettingsConfig.CurrentVersion}: uso così com'è.");
        }
        s.Version = SettingsConfig.CurrentVersion;
        return s;
    }

    private static LayoutConfig MigrateLayout(LayoutConfig l)
    {
        if (l.Version > LayoutConfig.CurrentVersion)
        {
            App.Log?.Warn($"layout.json con versione {l.Version} più recente di {LayoutConfig.CurrentVersion}: uso così com'è.");
        }
        l.Version = LayoutConfig.CurrentVersion;
        // Defenses: removes malformed panes
        l.Panes.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Id));
        foreach (var p in l.Panes)
        {
            if (p.Items == null) p.Items = new List<string>();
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
            return "Nessun file di configurazione trovato nella cartella selezionata.";

        if (File.Exists(srcSettings))
        {
            var s = TryLoad<SettingsConfig>(srcSettings);
            if (s == null) return "settings.json della sorgente non valido (JSON corrotto). Import annullato.";
            if (s.Version > SettingsConfig.CurrentVersion) return "settings.json della sorgente ha una versione più recente. Import annullato.";
            SaveSettings(s);
            messages.Add("Impostazioni importate.");
        }

        if (File.Exists(srcLayout))
        {
            var l = TryLoad<LayoutConfig>(srcLayout);
            if (l == null) return "layout.json della sorgente non valido (JSON corrotto). Import annullato.";
            if (l.Version > LayoutConfig.CurrentVersion) return "layout.json della sorgente ha una versione più recente. Import annullato.";
            SaveLayout(l);
            messages.Add("Riquadri importati.");
        }

        return messages.Count > 0 ? string.Join(" ", messages) : "Nessuna modifica apportata.";
    }
}