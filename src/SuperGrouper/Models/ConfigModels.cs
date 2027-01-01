using System.Text.Json.Serialization;

namespace SuperGrouper.Models;

/// <summary>
/// Configuration of a single pane (persisted in layout.json).
/// All fields are serialized to JSON with explicit, versioned names.
/// </summary>
public class PaneConfig
{
    /// <summary>Unique identifier of the pane.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Name displayed in the title bar.</summary>
    public string Name { get; set; } = "";

    /// <summary>Type: virtual or associated with a directory.</summary>
    public PaneKind Kind { get; set; } = PaneKind.Virtual;

    // Position and size (virtual coordinates, DPI-aware)
    public int X { get; set; } = 100;
    public int Y { get; set; } = 100;
    public int Width { get; set; } = 260;
    public int Height { get; set; } = 220;

    /// <summary>Identifier of the monitor (device) the pane lives on.</summary>
    public string MonitorId { get; set; } = "";

    /// <summary>If true, position and size cannot be modified.</summary>
    public bool Locked { get; set; }

    /// <summary>Open state (expanded/compacted).</summary>
    public bool Open { get; set; } = true;

    /// <summary>Associated directory (only for Kind = Directory).</summary>
    public string? DirectoryPath { get; set; }

    /// <summary>
    /// References to the items (only for Kind = Virtual).
    /// These are paths to the original items: files are never duplicated or moved.
    /// </summary>
    public List<string> Items { get; set; } = new();

    /// <summary>
    /// Per-item customizations for virtual panes (key = original path):
    /// display name, custom icon and icon scale. Optional: missing
    /// entries keep the default name and the system icon.
    /// </summary>
    public Dictionary<string, PaneItemOverride> ItemOverrides { get; set; } = new();

    // ---- Visual customization ----
    public string BackgroundColor { get; set; } = "#F0202326";
    public string TitleColor { get; set; } = "#FFFFFFFF";
    public string BorderColor { get; set; } = "#FF3F434A";
    /// <summary>Background opacity, 0.3 - 1.0.</summary>
    public double BackgroundOpacity { get; set; } = 0.95;
    public bool RoundedCorners { get; set; } = true;
    public bool ShowBorder { get; set; } = true;
    public bool ShowFileNames { get; set; } = true;

    /// <summary>Shows the bottom search bar inside the pane.</summary>
    public bool ShowSearchBar { get; set; } = true;

    /// <summary>Launches items with a single mouse click instead of a double click.</summary>
    public bool SingleClickOpen { get; set; }
    public double FontSize { get; set; } = 12;

    // ---- Display and sorting ----
    public ViewMode ViewMode { get; set; } = ViewMode.MediumIcons;
    public SortField SortField { get; set; } = SortField.Name;
    public SortDirection SortDirection { get; set; } = SortDirection.Ascending;

    // ---- Collapsible behavior ----
    public CollapseMode CollapseMode { get; set; } = CollapseMode.Click;

    /// <summary>Initial open state of the pane at application start
    /// (open, closed, or the last recorded state).</summary>
    public PaneStartupState StartupState { get; set; } = PaneStartupState.Last;

    /// <summary>The pane is currently expanded upward because it did not fit
    /// below the work area. Persisted so that after a restart collapsing the pane
    /// puts the bar back where it started instead of snapping it to the taskbar.</summary>
    public bool ExpandedUpward { get; set; }

    /// <summary>Top of the bar before the upward expansion (WPF DIP), used with
    /// <see cref="ExpandedUpward"/>. Null when the pane never expanded upward.</summary>
    public int? ExpandedUpwardFromY { get; set; }

    /// <summary>
    /// Copy of the configuration (for "duplicate pane"). The list of
    /// references is copied: the duplicate shares only the values,
    /// never the state with the original. The new Id is assigned by the caller.
    /// </summary>
    public PaneConfig Clone()
    {
        var clone = (PaneConfig)MemberwiseClone();
        clone.Items = Items != null ? new List<string>(Items) : new List<string>();
        clone.ItemOverrides = ItemOverrides != null
            ? ItemOverrides.Where(kv => kv.Value != null).ToDictionary(
                kv => kv.Key,
                kv => new PaneItemOverride
                {
                    DisplayName = kv.Value.DisplayName,
                    IconPath = kv.Value.IconPath,
                    IconScale = kv.Value.IconScale
                })
            : new Dictionary<string, PaneItemOverride>();
        return clone;
    }

    /// <summary>
    /// Copies the visual customization fields from another configuration.
    /// Used to restore the original values if the customization window
    /// is closed without confirming (cancelled).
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
        ShowSearchBar = other.ShowSearchBar;
        SingleClickOpen = other.SingleClickOpen;
        FontSize = other.FontSize;
        CollapseMode = other.CollapseMode;
        StartupState = other.StartupState;
    }
}

/// <summary>
/// Customization of a single item inside a virtual pane: display name
/// (without touching the original file), custom icon file and a scale
/// factor applied to the icon (1.0 = the pane's icon size).
/// </summary>
public class PaneItemOverride
{
    public string? DisplayName { get; set; }

    /// <summary>Path of a .ico/.png/.jpg file used instead of the system icon.</summary>
    public string? IconPath { get; set; }

    /// <summary>Icon scale relative to the pane's icon size (0.25 - 4.0).</summary>
    public double IconScale { get; set; } = 1.0;
}

/// <summary>
/// Content of layout.json: list of panes. Versioned for future migrations.
/// </summary>
public class LayoutConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public List<PaneConfig> Panes { get; set; } = new();
}

/// <summary>
/// Content of settings.json: general settings. Versioned.
/// </summary>
public class SettingsConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Interface language: "it", "en" or "system".</summary>
    public string Language { get; set; } = "system";

    public ThemeMode Theme { get; set; } = ThemeMode.Auto;

    /// <summary>Snap between panes while moving.</summary>
    public bool SnapEnabled { get; set; } = true;
    public int SnapGridSize { get; set; } = 20;

    /// <summary>Global hotkeys (format "Ctrl+Alt+G").</summary>
    public string HotkeyToggleVisibility { get; set; } = "Ctrl+Alt+G";
    public string HotkeyBringToFront { get; set; } = "Ctrl+Alt+F";

    /// <summary>Automatic start at Windows sign-in.</summary>
    public bool AutoStart { get; set; }

    /// <summary>Interval for periodic directory refresh (seconds, 0 = disabled).</summary>
    public int DirectoryRefreshSeconds { get; set; } = 60;

    /// <summary>Maximum number of log files kept (rotation).</summary>
    public int MaxLogFiles { get; set; } = 5;
}
