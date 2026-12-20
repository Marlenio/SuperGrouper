using System.IO;
using SuperGrouper.Services;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Test automatici della localizzazione: cataloghi IT/EN caricati da JSON,
/// cambio lingua, fallback per chiavi mancanti (requisiti §19).
/// </summary>
public sealed class LocalizationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _originalDataDir;

    public LocalizationTests()
    {
        // Initialize() legge settings.json: si reindirizza a una cartella vuota
        _originalDataDir = ConfigService.DataDirectory;
        _tempDir = Path.Combine(Path.GetTempPath(), "SuperGrouperLocTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        ConfigService.Configure(_tempDir);
    }

    public void Dispose()
    {
        ConfigService.Configure(_originalDataDir);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void Initialize_LoadsBothCatalogs()
    {
        LocalizationService.Instance.Initialize();

        Assert.Contains("it", LocalizationService.Instance.AvailableLanguages);
        Assert.Contains("en", LocalizationService.Instance.AvailableLanguages);
    }

    [Fact]
    public void ApplyLanguage_Italian()
    {
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("it");

        Assert.Equal("it", LocalizationService.Instance.CurrentLanguage);
        Assert.Equal("Impostazioni", LocalizationService.Instance.Get("Tray_Settings"));
    }

    [Fact]
    public void ApplyLanguage_English()
    {
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("en");

        Assert.Equal("en", LocalizationService.Instance.CurrentLanguage);
        Assert.Equal("Settings", LocalizationService.Instance.Get("Tray_Settings"));
    }

    [Fact]
    public void ApplyLanguage_System_ResolvesToSupportedLanguage()
    {
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("system");

        Assert.Contains(LocalizationService.Instance.CurrentLanguage, new[] { "it", "en" });
    }

    [Fact]
    public void ApplyLanguage_Unknown_FallsBackToEnglish()
    {
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("xx");

        Assert.Equal("en", LocalizationService.Instance.CurrentLanguage);
    }

    [Fact]
    public void Get_UnknownKey_ReturnsKeyItself()
    {
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("it");

        Assert.Equal("Chiave_Inesistente_12345", LocalizationService.Instance.Get("Chiave_Inesistente_12345"));
    }

    [Fact]
    public void Catalogs_ContainTheSameKeys()
    {
        // I due cataloghi devono coprire le stesse chiavi (nessuna stringa nel codice)
        LocalizationService.Instance.Initialize();
        LocalizationService.Instance.ApplyLanguage("it");
        var itKeys = CollectKeys("it");
        LocalizationService.Instance.ApplyLanguage("en");
        var enKeys = CollectKeys("en");

        Assert.NotEmpty(itKeys);
        Assert.Equal(itKeys.OrderBy(k => k), enKeys.OrderBy(k => k));
    }

    private static HashSet<string> CollectKeys(string language)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Strings", language + ".json");
        var text = File.ReadAllText(path);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        return doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
    }
}