using System.IO;
using SuperGrouper.Models;
using SuperGrouper.Services;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Test automatici della persistenza (requisiti §19 della specifica):
/// salvataggio/caricamento, recupero da file corrotti, backup con rotazione,
/// migrazione versionata, esportazione/importazione con validazione.
/// Ogni test usa una cartella temporanea dedicata (ConfigService.Configure).
/// </summary>
public sealed class ConfigServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _originalDataDir;

    public ConfigServiceTests()
    {
        _originalDataDir = ConfigService.DataDirectory;
        _tempDir = Path.Combine(Path.GetTempPath(), "SuperGrouperTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        ConfigService.Configure(_tempDir);
    }

    public void Dispose()
    {
        ConfigService.Configure(_originalDataDir);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    // ---------- Round-trip ----------

    [Fact]
    public void SaveSettings_ThenLoad_PreservesValues()
    {
        var settings = new SettingsConfig
        {
            Language = "en",
            Theme = ThemeMode.Dark,
            SnapEnabled = false,
            SnapGridSize = 32,
            HotkeyToggleVisibility = "Ctrl+Alt+J",
            DirectoryRefreshSeconds = 120
        };

        ConfigService.SaveSettings(settings);
        var loaded = ConfigService.LoadSettings();

        Assert.Equal("en", loaded.Language);
        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.False(loaded.SnapEnabled);
        Assert.Equal(32, loaded.SnapGridSize);
        Assert.Equal("Ctrl+Alt+J", loaded.HotkeyToggleVisibility);
        Assert.Equal(120, loaded.DirectoryRefreshSeconds);
        Assert.Equal(SettingsConfig.CurrentVersion, loaded.Version);
    }

    [Fact]
    public void SaveLayout_ThenLoad_PreservesPanes()
    {
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Riquadro di test",
            Kind = PaneKind.Directory,
            DirectoryPath = @"C:\Temp",
            X = 10, Y = 20, Width = 300, Height = 250,
            MonitorId = "0,0,1920,1080"
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.Single(loaded.Panes);
        var pane = loaded.Panes[0];
        Assert.Equal("Riquadro di test", pane.Name);
        Assert.Equal(PaneKind.Directory, pane.Kind);
        Assert.Equal(@"C:\Temp", pane.DirectoryPath);
        Assert.Equal(300, pane.Width);
        Assert.Equal("0,0,1920,1080", pane.MonitorId);
    }

    // ---------- Recupero da guasti ----------

    [Fact]
    public void CorruptedMainFile_IsRestoredFromBackup()
    {
        // Prima versione salvata
        ConfigService.SaveSettings(new SettingsConfig { Language = "it" });
        // Seconda versione: la prima finisce nei backup
        ConfigService.SaveSettings(new SettingsConfig { Language = "en" });
        // Corruzione del file principale
        File.WriteAllText(ConfigService.SettingsFile, "{ questo non è JSON valido !!!");

        var loaded = ConfigService.LoadSettings();

        // Il recupero usa il backup (che contiene la prima versione)
        Assert.Equal("it", loaded.Language);
    }

    [Fact]
    public void CorruptedFile_WithoutBackup_FallsBackToDefaults()
    {
        File.WriteAllText(ConfigService.SettingsFile, "JSON totalmente invalido {{{");

        var loaded = ConfigService.LoadSettings();

        Assert.Equal(new SettingsConfig().Language, loaded.Language);
    }

    [Fact]
    public void EmptyFile_FallsBackToDefaults()
    {
        File.WriteAllText(ConfigService.SettingsFile, "");

        var loaded = ConfigService.LoadSettings();

        Assert.NotNull(loaded);
        Assert.Equal(new SettingsConfig().Language, loaded.Language);
    }

    [Fact]
    public void BackupRotation_KeepsAtMostFiveCopies()
    {
        for (int i = 0; i < 8; i++)
        {
            ConfigService.SaveSettings(new SettingsConfig { Language = i % 2 == 0 ? "it" : "en" });
            // BackupFile usa timestamp al secondo: attende per distinguere i backup
            Thread.Sleep(1100);
        }

        var backups = Directory.GetFiles(ConfigService.BackupDirectory, "settings.json.*.bak");
        Assert.InRange(backups.Length, 1, 5);
    }

    // ---------- Migrazione ----------

    [Fact]
    public void Migration_NormalizesVersionAndRemovesMalformedPanes()
    {
        // layout.json "datato": versione corrente ma con riquadri malformati
        string json = """
        {
          "Version": 1,
          "Panes": [
            { "Id": "", "Name": "senza id" },
            { "Id": "abc123", "Name": "senza items" },
            null
          ]
        }
        """;
        File.WriteAllText(ConfigService.LayoutFile, json);

        var loaded = ConfigService.LoadLayout();

        Assert.Equal(LayoutConfig.CurrentVersion, loaded.Version);
        Assert.Single(loaded.Panes);
        Assert.Equal("abc123", loaded.Panes[0].Id);
        Assert.NotNull(loaded.Panes[0].Items);
        Assert.Empty(loaded.Panes[0].Items);
    }

    // ---------- Export / Import ----------

    [Fact]
    public void ExportImport_RoundTrip()
    {
        ConfigService.SaveSettings(new SettingsConfig { Language = "en", SnapGridSize = 40 });
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig { Id = "pane-1", Name = "P1" });
        ConfigService.SaveLayout(layout);

        string exportDir = Path.Combine(_tempDir, "export");
        ConfigService.Export(exportDir);

        // Modifica lo stato corrente
        ConfigService.SaveSettings(new SettingsConfig { Language = "it" });

        string message = ConfigService.Import(exportDir);

        Assert.Contains("Impostazioni importate", message);
        Assert.Contains("Riquadri importati", message);
        Assert.Equal("en", ConfigService.LoadSettings().Language);
        Assert.Single(ConfigService.LoadLayout().Panes);
    }

    [Fact]
    public void Import_RejectsCorruptedSource()
    {
        string sourceDir = Path.Combine(_tempDir, "bad-source");
        Directory.CreateDirectory(sourceDir);
        File.WriteAllText(Path.Combine(sourceDir, "settings.json"), "{{{corrotto");

        string message = ConfigService.Import(sourceDir);

        Assert.Contains("non valido", message);
    }

    [Fact]
    public void Import_RejectsNewerVersion()
    {
        string sourceDir = Path.Combine(_tempDir, "future-source");
        Directory.CreateDirectory(sourceDir);
        File.WriteAllText(Path.Combine(sourceDir, "settings.json"),
            """{ "Version": 99, "Language": "it" }""");

        string message = ConfigService.Import(sourceDir);

        Assert.Contains("versione più recente", message);
    }

    [Fact]
    public void Import_EmptyFolder_ReportsNoFiles()
    {
        string sourceDir = Path.Combine(_tempDir, "empty");
        Directory.CreateDirectory(sourceDir);

        string message = ConfigService.Import(sourceDir);

        Assert.Contains("Nessun file", message);
    }

    // ---------- Salvataggio atomico ----------

    [Fact]
    public void SaveAtomic_LeavesNoTempFile()
    {
        ConfigService.SaveSettings(new SettingsConfig());

        Assert.False(File.Exists(ConfigService.SettingsFile + ".tmp"));
        Assert.True(File.Exists(ConfigService.SettingsFile));
    }
}