using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Persistenza delle configurazioni in %APPDATA%\SuperGrouper\.
/// - Salvataggio atomico (file temporaneo + sostituzione) per evitare corruzioni.
/// - Backup automatico delle versioni precedenti.
/// - Struttura JSON versionata con migrazioni.
/// - Esportazione/importazione manuale dell'intera configurazione.
/// </summary>
public static class ConfigService
{
    // Cartella dati predefinita: %APPDATA%\SuperGrouper.
    // Configure(...) consente ai test automatici di reindirizzarla a una
    // cartella temporanea senza toccare i dati dell'utente.
    private static string _dataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SuperGrouper");

    public static string DataDirectory => _dataDirectory;

    public static string SettingsFile => Path.Combine(_dataDirectory, "settings.json");
    public static string LayoutFile => Path.Combine(_dataDirectory, "layout.json");
    public static string BackupDirectory => Path.Combine(_dataDirectory, "backups");

    /// <summary>Reindirizza la cartella dati (uso esclusivo nei test automatici).</summary>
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

    // ---------- Lettura ----------

    public static SettingsConfig LoadSettings()
    {
        return LoadWithRecovery<SettingsConfig>(SettingsFile, () => new SettingsConfig(), MigrateSettings);
    }

    public static LayoutConfig LoadLayout()
    {
        return LoadWithRecovery<LayoutConfig>(LayoutFile, () => new LayoutConfig(), MigrateLayout);
    }

    /// <summary>
    /// Carica un file JSON con recupero da guasti:
    /// 1. prova il file principale;
    /// 2. se corrotto, prova i backup più recenti;
    /// 3. se tutto fallisce, usa i valori predefiniti (e conserva il file corrotto).
    /// </summary>
    private static T LoadWithRecovery<T>(string file, Func<T> defaults, Func<T, T> migrate) where T : class
    {
        // Tentativo sul file principale
        var result = TryLoad<T>(file);
        if (result != null) return migrate(result);

        // Tentativo sui backup, dal più recente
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

    // ---------- Scrittura atomica ----------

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
    /// Salvataggio atomico: scrive su file temporaneo nella stessa directory,
    /// poi sostituisce il file originale. Il file precedente viene conservato
    /// nei backup (rotazione: massimo MaxBackups copie per file).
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

            // Rotazione backup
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

    // ---------- Migrazioni ----------

    private static SettingsConfig MigrateSettings(SettingsConfig s)
    {
        // Versione 1: formato attuale.
        // Le migrazioni future verranno aggiunte qui in base a s.Version.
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
        // Difese: rimuove riquadri malformati
        l.Panes.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Id));
        foreach (var p in l.Panes)
        {
            if (p.Items == null) p.Items = new List<string>();
        }
        return l;
    }

    // ---------- Esportazione / importazione ----------

    /// <summary>Esporta settings.json e layout.json in una cartella scelta dall'utente.</summary>
    public static void Export(string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        if (File.Exists(SettingsFile))
            File.Copy(SettingsFile, Path.Combine(targetDirectory, "settings.json"), true);
        if (File.Exists(LayoutFile))
            File.Copy(LayoutFile, Path.Combine(targetDirectory, "layout.json"), true);
    }

    /// <summary>
    /// Importa una configurazione da una cartella. I file vengono validati
    /// (JSON leggibile e versione compatibile) prima della sostituzione.
    /// Ritorna un messaggio di esito.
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