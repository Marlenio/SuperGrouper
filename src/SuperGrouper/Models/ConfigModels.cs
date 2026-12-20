using System.Text.Json.Serialization;

namespace SuperGrouper.Models;

/// <summary>
/// Configurazione di un singolo riquadro (persistita in layout.json).
/// Tutti i campi sono serializzati in JSON con nomi espliciti e versionati.
/// </summary>
public class PaneConfig
{
    /// <summary>Identificativo univoco del riquadro.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Nome visualizzato nella barra del titolo.</summary>
    public string Name { get; set; } = "";

    /// <summary>Tipologia: virtuale o associata a directory.</summary>
    public PaneKind Kind { get; set; } = PaneKind.Virtual;

    // Posizione e dimensioni (coordinate virtuali, DPI-aware)
    public int X { get; set; } = 100;
    public int Y { get; set; } = 100;
    public int Width { get; set; } = 260;
    public int Height { get; set; } = 220;

    /// <summary>Identificativo del monitor (dispositivo) su cui vive il riquadro.</summary>
    public string MonitorId { get; set; } = "";

    /// <summary>Se true, posizione e dimensioni non possono essere modificate.</summary>
    public bool Locked { get; set; }

    /// <summary>Stato di apertura (espanso/compattato).</summary>
    public bool Open { get; set; } = true;

    /// <summary>Directory associata (solo per Kind = Directory).</summary>
    public string? DirectoryPath { get; set; }

    /// <summary>
    /// Riferimenti ai contenuti (solo per Kind = Virtual).
    /// Sono percorsi ai contenuti originali: i file non vengono mai duplicati o spostati.
    /// </summary>
    public List<string> Items { get; set; } = new();

    // ---- Personalizzazione grafica ----
    public string BackgroundColor { get; set; } = "#F0202326";
    public string TitleColor { get; set; } = "#FFFFFFFF";
    public string BorderColor { get; set; } = "#FF3F434A";
    /// <summary>Trasparenza dello sfondo, 0.3 - 1.0.</summary>
    public double BackgroundOpacity { get; set; } = 0.95;
    public bool RoundedCorners { get; set; } = true;
    public bool ShowBorder { get; set; } = true;
    public bool ShowFileNames { get; set; } = true;
    public double FontSize { get; set; } = 12;

    // ---- Visualizzazione e ordinamento ----
    public ViewMode ViewMode { get; set; } = ViewMode.MediumIcons;
    public SortField SortField { get; set; } = SortField.Name;
    public SortDirection SortDirection { get; set; } = SortDirection.Ascending;

    // ---- Comportamento richiudibile ----
    public CollapseMode CollapseMode { get; set; } = CollapseMode.Click;
    public bool AutoCollapseOnMouseLeave { get; set; }
    public int ExpandDelayMs { get; set; } = 150;
    public int CollapseDelayMs { get; set; } = 400;

    /// <summary>
    /// Copia della configurazione (per "duplica riquadro"). La lista dei
    /// riferimenti viene copiata: il duplicato condivide solo i valori,
    /// mai lo stato con l'originale. L'Id nuovo viene assegnato dal chiamante.
    /// </summary>
    public PaneConfig Clone()
    {
        var clone = (PaneConfig)MemberwiseClone();
        clone.Items = new List<string>(Items);
        return clone;
    }

    /// <summary>
    /// Copia i campi di personalizzazione grafica da un'altra configurazione.
    /// Usato per ripristinare i valori originali se la finestra di personalizzazione
    /// viene chiusa senza confermare (annullata).
    /// </summary>
    public void CopyAppearanceFrom(PaneConfig other)
    {
        BackgroundColor = other.BackgroundColor;
        TitleColor = other.TitleColor;
        BorderColor = other.BorderColor;
        BackgroundOpacity = other.BackgroundOpacity;
        RoundedCorners = other.RoundedCorners;
        ShowBorder = other.ShowBorder;
        ShowFileNames = other.ShowFileNames;
        FontSize = other.FontSize;
        CollapseMode = other.CollapseMode;
        AutoCollapseOnMouseLeave = other.AutoCollapseOnMouseLeave;
        ExpandDelayMs = other.ExpandDelayMs;
        CollapseDelayMs = other.CollapseDelayMs;
    }
}

/// <summary>
/// Contenuto di layout.json: elenco dei riquadri. Versionato per migrazioni future.
/// </summary>
public class LayoutConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public List<PaneConfig> Panes { get; set; } = new();
}

/// <summary>
/// Contenuto di settings.json: impostazioni generali. Versionato.
/// </summary>
public class SettingsConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Lingua interfaccia: "it", "en" oppure "system".</summary>
    public string Language { get; set; } = "system";

    public ThemeMode Theme { get; set; } = ThemeMode.Auto;

    /// <summary>Aggancio (snap) tra riquadri durante lo spostamento.</summary>
    public bool SnapEnabled { get; set; } = true;
    public int SnapGridSize { get; set; } = 20;

    /// <summary>Scorciatoie globali (formato "Ctrl+Alt+G").</summary>
    public string HotkeyToggleVisibility { get; set; } = "Ctrl+Alt+G";
    public string HotkeyBringToFront { get; set; } = "Ctrl+Alt+F";

    /// <summary>Avvio automatico all'accesso di Windows.</summary>
    public bool AutoStart { get; set; }

    /// <summary>Intervalo di aggiornamento periodico delle directory (secondi, 0 = disattivato).</summary>
    public int DirectoryRefreshSeconds { get; set; } = 60;

    /// <summary>Ultima finestra di log conservata (rotazione).</summary>
    public int MaxLogFiles { get; set; } = 5;
}