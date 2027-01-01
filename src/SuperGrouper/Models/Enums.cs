namespace SuperGrouper.Models;

/// <summary>Pane type.</summary>
public enum PaneKind
{
    /// <summary>Virtual pane: contains only references, does not touch files.</summary>
    Virtual = 0,
    /// <summary>Pane associated with a real directory.</summary>
    Directory = 1
}

/// <summary>Item display mode.</summary>
public enum ViewMode
{
    SmallIcons = 0,
    MediumIcons = 1,
    LargeIcons = 2,
    List = 3
}

/// <summary>Sort field.</summary>
public enum SortField
{
    Name = 0,
    Type = 1,
    Modified = 2,
    Size = 3,
    Manual = 4   // manual ordering (virtual panes only)
}

public enum SortDirection
{
    Ascending = 0,
    Descending = 1
}

/// <summary>Visual theme.</summary>
public enum ThemeMode
{
    Light = 0,
    Dark = 1,
    Auto = 2   // follows the Windows setting
}

/// <summary>Compact open/close mode of the pane.</summary>
public enum CollapseMode
{
    /// <summary>The pane always stays in the saved state.</summary>
    Manual = 0,
    /// <summary>Expands with a click on the title bar.</summary>
    Click = 1,
    /// <summary>
    /// Legacy value (mouse hover), no longer offered in the user interface.
    /// Kept only so that older layout.json files can still be deserialized;
    /// it is normalized to <see cref="Click"/> when the layout is loaded
    /// (see ConfigService.MigrateLayout).
    /// </summary>
    Hover = 2
}

/// <summary>Initial open state of the pane when the application starts.</summary>
public enum PaneStartupState
{
    /// <summary>Restores the last recorded state (default behavior).</summary>
    Last = 0,
    /// <summary>The pane always starts open.</summary>
    Open = 1,
    /// <summary>The pane always starts closed (compact bar).</summary>
    Closed = 2
}