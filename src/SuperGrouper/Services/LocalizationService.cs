using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace SuperGrouper.Services;

/// <summary>
/// Localizzazione centralizzata (italiano + inglese).
/// Le stringhe NON sono nel codice sorgente: sono cataloghi JSON in
/// Resources\Strings\{codice}.json, caricati a runtime.
/// Per aggiungere una lingua basta aggiungere un nuovo file JSON.
/// </summary>
public sealed class LocalizationService
{
    public static LocalizationService Instance { get; } = new();

    private Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _catalogs = new();

    public event EventHandler? LanguageChanged;

    /// <summary>Lingua attualmente attiva ("it" o "en").</summary>
    public string CurrentLanguage { get; private set; } = "it";

    /// <summary>Lingue disponibili (codici dei file JSON nel catalogo).</summary>
    public IReadOnlyList<string> AvailableLanguages => _catalogs.Keys.OrderBy(k => k).ToList();

    public void Initialize()
    {
        LoadCatalog("it");
        LoadCatalog("en");

        var settings = ConfigService.LoadSettings();
        ApplyLanguage(settings.Language);
    }

    /// <summary>Applica una lingua: "it", "en" oppure "system" (rilevata da Windows).</summary>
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

    /// <summary>Restituisce la stringa per la chiave; se assente, la chiave stessa.</summary>
    public string Get(string key)
    {
        if (_strings.TryGetValue(key, out var value)) return value;
        // fallback: inglese
        if (_catalogs.TryGetValue("en", out var en) && en.TryGetValue(key, out var enValue)) return enValue;
        return key;
    }

    private void LoadCatalog(string language)
    {
        try
        {
            // I cataloghi sono copiati nella directory di output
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
/// Facciata XAML-friendly per la localizzazione.
/// Uso in XAML: {Binding [Chiave], Source={x:Static loc:Loc.Instance}}
/// Le binding si aggiornano automaticamente al cambio di lingua.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public Loc()
    {
        LocalizationService.Instance.LanguageChanged += (s, e) =>
        {
            // Notifica tutte le binding all'indicatore: si rinfrescano
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        };
    }

    public string this[string key] => LocalizationService.Instance.Get(key);
}