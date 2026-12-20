namespace SuperGrouper.Models;

/// <summary>Tipologia di riquadro.</summary>
public enum PaneKind
{
    /// <summary>Riquadro virtuale: contiene solo riferimenti, non tocca i file.</summary>
    Virtual = 0,
    /// <summary>Riquadro associato a una directory reale.</summary>
    Directory = 1
}

/// <summary>Modalità di visualizzazione degli elementi.</summary>
public enum ViewMode
{
    SmallIcons = 0,
    MediumIcons = 1,
    LargeIcons = 2,
    List = 3
}

/// <summary>Campo di ordinamento.</summary>
public enum SortField
{
    Name = 0,
    Type = 1,
    Modified = 2,
    Size = 3,
    Manual = 4   // ordinamento manuale (solo riquadri virtuali)
}

public enum SortDirection
{
    Ascending = 0,
    Descending = 1
}

/// <summary>Tema grafico.</summary>
public enum ThemeMode
{
    Light = 0,
    Dark = 1,
    Auto = 2   // segue l'impostazione di Windows
}

/// <summary>Modalità di apertura/chiusura compatta del riquadro.</summary>
public enum CollapseMode
{
    /// <summary>Il riquadro resta sempre nella condizione salvata.</summary>
    Manual = 0,
    /// <summary>Si espande con un clic sulla barra del titolo.</summary>
    Click = 1,
    /// <summary>Si espande al passaggio del mouse.</summary>
    Hover = 2
}