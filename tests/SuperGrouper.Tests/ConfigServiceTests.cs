using System.IO;
using SuperGrouper.Models;
using SuperGrouper.Services;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Automated tests for persistence (requirements §19 of the specification):
/// save/load, recovery from corrupted files, backup with rotation,
/// versioned migration, export/import with validation.
/// Each test uses a dedicated temporary directory (ConfigService.Configure).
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
            Name = "Test pane",
            Kind = PaneKind.Directory,
            DirectoryPath = @"C:\Temp",
            X = 10, Y = 20, Width = 300, Height = 250,
            MonitorId = "0,0,1920,1080"
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.Single(loaded.Panes);
        var pane = loaded.Panes[0];
        Assert.Equal("Test pane", pane.Name);
        Assert.Equal(PaneKind.Directory, pane.Kind);
        Assert.Equal(@"C:\Temp", pane.DirectoryPath);
        Assert.Equal(300, pane.Width);
        Assert.Equal("0,0,1920,1080", pane.MonitorId);
    }

    [Fact]
    public void SaveLayout_ThenLoad_PreservesItemOverrides()
    {
        var layout = new LayoutConfig();
        var pane = new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Virtuali",
            Kind = PaneKind.Virtual,
            Items = new List<string> { "https://example.com" }
        };
        pane.ItemOverrides["https://example.com"] = new PaneItemOverride
        {
            DisplayName = "Example",
            IconPath = @"C:\icone\logo.png",
            IconScale = 0.5
        };
        layout.Panes.Add(pane);

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        var reloaded = loaded.Panes[0].ItemOverrides["https://example.com"];
        Assert.Equal("Example", reloaded.DisplayName);
        Assert.Equal(@"C:\icone\logo.png", reloaded.IconPath);
        Assert.Equal(0.5, reloaded.IconScale);
    }

    [Fact]
    public void SaveLayout_ThenLoad_PreservesShowSearchBar()
    {
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "No search bar",
            ShowSearchBar = false
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.False(loaded.Panes[0].ShowSearchBar);
        // Default for panes saved without the field: bar visible
        Assert.True(new PaneConfig().ShowSearchBar);
    }

    [Fact]
    public void SaveLayout_ThenLoad_PreservesSingleClickOpen()
    {
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Single click",
            SingleClickOpen = true
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.True(loaded.Panes[0].SingleClickOpen);
        // Default for panes saved without the field: double click
        Assert.False(new PaneConfig().SingleClickOpen);
    }

    [Fact]
    public void SaveLayout_ThenLoad_PreservesStartupState()
    {
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Start closed",
            StartupState = PaneStartupState.Closed
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.Equal(PaneStartupState.Closed, loaded.Panes[0].StartupState);
        // Default for panes saved without the field: last recorded state
        Assert.Equal(PaneStartupState.Last, new PaneConfig().StartupState);
    }

    [Fact]
    public void LoadLayout_NormalizesLegacyHoverCollapseMode()
    {
        // Older layouts may contain the removed "mouse hover" compact mode:
        // it must be normalized to the click mode on load.
        var layout = new LayoutConfig();
        layout.Panes.Add(new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Legacy hover",
            CollapseMode = CollapseMode.Hover
        });

        ConfigService.SaveLayout(layout);
        var loaded = ConfigService.LoadLayout();

        Assert.Equal(CollapseMode.Click, loaded.Panes[0].CollapseMode);
    }

    // ---------- Recovery from failures ----------

    [Fact]
    public void CorruptedMainFile_IsRestoredFromBackup()
    {
        // First saved version
        ConfigService.SaveSettings(new SettingsConfig { Language = "it" });
        // Second version: the first one ends up in the backups
        ConfigService.SaveSettings(new SettingsConfig { Language = "en" });
        // Corruption of the main file
        File.WriteAllText(ConfigService.SettingsFile, "{ this is not valid JSON !!!");

        var loaded = ConfigService.LoadSettings();

        // Recovery uses the backup (which contains the first version)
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
            // BackupFile uses a per-second timestamp: wait to distinguish the backups
            Thread.Sleep(1100);
        }

        var backups = Directory.GetFiles(ConfigService.BackupDirectory, "settings.json.*.bak");
        Assert.InRange(backups.Length, 1, 5);
    }

    // ---------- Migration ----------

    [Fact]
    public void Migration_NormalizesVersionAndRemovesMalformedPanes()
    {
        // "dated" layout.json: current version but with malformed panes
        string json = """
        {
          "Version": 1,
          "Panes": [
            { "Id": "", "Name": "no id" },
            { "Id": "abc123", "Name": "no items" },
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

        // Modify the current state
        ConfigService.SaveSettings(new SettingsConfig { Language = "it" });

        string message = ConfigService.Import(exportDir);

        Assert.Contains("Impostazioni importate", message);
        Assert.Contains("Panes imported", message);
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

        Assert.Contains("is invalid", message);
    }

    [Fact]
    public void Import_RejectsNewerVersion()
    {
        string sourceDir = Path.Combine(_tempDir, "future-source");
        Directory.CreateDirectory(sourceDir);
        File.WriteAllText(Path.Combine(sourceDir, "settings.json"),
            """{ "Version": 99, "Language": "it" }""");

        string message = ConfigService.Import(sourceDir);

        Assert.Contains("newer version", message);
    }

    [Fact]
    public void Import_EmptyFolder_ReportsNoFiles()
    {
        string sourceDir = Path.Combine(_tempDir, "empty");
        Directory.CreateDirectory(sourceDir);

        string message = ConfigService.Import(sourceDir);

        Assert.Contains("No configuration files", message);
    }

    // ---------- Atomic save ----------

    [Fact]
    public void SaveAtomic_LeavesNoTempFile()
    {
        ConfigService.SaveSettings(new SettingsConfig());

        Assert.False(File.Exists(ConfigService.SettingsFile + ".tmp"));
        Assert.True(File.Exists(ConfigService.SettingsFile));
    }
}