using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace SuperGrouper.Services;

/// <summary>
/// Centralized localization (Italian + English).
/// The strings are NOT in the source code: they are JSON catalogs in
/// Resources\Strings\{code}.json, loaded at runtime.
/// To add a language, just add a new JSON file.
/// </summary>
public sealed class LocalizationService
{
    public static LocalizationService Instance { get; } = new();

    private Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _catalogs = new();

    public event EventHandler? LanguageChanged;

    /// <summary>Currently active language ("it" or "en").</summary>
    public string CurrentLanguage { get; private set; } = "it";

    /// <summary>Available languages (JSON file codes in the catalog).</summary>
    public IReadOnlyList<string> AvailableLanguages => _catalogs.Keys.OrderBy(k => k).ToList();

    public void Initialize()
    {
        LoadCatalog("it");
        LoadCatalog("en");

        var settings = ConfigService.LoadSettings();
        ApplyLanguage(settings.Language);
    }

    /// <summary>Applies a language: "it", "en" or "system" (detected from Windows).</summary>
    public void ApplyLanguage(string language)
    {
        string resolved = language;
        if (language.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            resolved = _catalogs.ContainsKey(ui) ? ui : "en";
        }
        if (!_catalogs.ContainsKey(resolved)) resolved = "en";

        CurrentLanguage = resolved;
        _strings = _catalogs[resolved];
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Returns the string for the key; if missing, the key itself.</summary>
    public string Get(string key)
    {
        if (_strings.TryGetValue(key, out var value)) return value;
        // fallback: English
        if (_catalogs.TryGetValue("en", out var en) && en.TryGetValue(key, out var enValue)) return enValue;
        return key;
    }

    private void LoadCatalog(string language)
    {
        try
        {
            // The catalogs are copied to the output directory
            string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Strings", language + ".json");
            if (!File.Exists(path))
            {
                App.Log?.Warn($"Catalogo di localizzazione mancante: {path}");
                _catalogs[language] = new Dictionary<string, string>();
                return;
            }
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            _catalogs[language] = data ?? new Dictionary<string, string>();
        }
        catch (Exception ex)
        {
            App.Log?.Error($"Caricamento catalogo '{language}' fallito", ex);
            _catalogs[language] = new Dictionary<string, string>();
        }
    }
}

/// <summary>
/// XAML-friendly facade for localization.
/// Usage in XAML: {Binding [Chiave], Source={x:Static loc:Loc.Instance}}
/// The bindings update automatically when the language changes.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public Loc()
    {
        LocalizationService.Instance.LanguageChanged += (s, e) =>
        {
            // Notifies all bindings to the indexer: they refresh
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        };
    }

    public string this[string key] => LocalizationService.Instance.Get(key);
}