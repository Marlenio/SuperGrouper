using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using SuperGrouper.Models;
using SuperGrouper.Services;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Stato e comandi comuni a tutti i riquadri (virtuali e associati a directory).
/// Il ViewModel non conosce la finestra: la vista (PaneWindow) si limita
/// a legare le proprietà ed eseguire i comandi (architettura MVVM).
/// </summary>
public abstract class PaneViewModelBase : ViewModelBase
{
    private readonly MainViewModel _owner;
    private string _searchText = "";

    protected PaneViewModelBase(MainViewModel owner, PaneConfig config)
    {
        _owner = owner;
        Config = config;
        Items = new ObservableCollection<PaneItemViewModel>();
    }

    /// <summary>ViewModel principale (servizi, dialoghi, persistenza).</summary>
    protected MainViewModel Owner => _owner;

    /// <summary>Configurazione persistita del riquadro.</summary>
    public PaneConfig Config { get; }

    public string Id => Config.Id;

    public ObservableCollection<PaneItemViewModel> Items { get; }

    /// <summary>Avvisato quando la configurazione cambia (per il salvataggio).</summary>
    public event Action? ConfigChanged;

    /// <summary>Avvisato quando gli elementi cambiano (per il salvataggio dei riferimenti).</summary>
    public event Action? ItemsChanged;

    // ---- Proprietà legate alla vista ----
    // (Config è una classe di persistenza: le proprietà notificano il cambio
    //  alla configurazione e alla vista, senza campi duplicati.)

    public string Title
    {
        get => Config.Name;
        set { if (Config.Name != value) { Config.Name = value; OnPropertyChanged(); RaiseConfigChanged(); } }
    }

    public bool IsOpen
    {
        get => Config.Open;
        set { if (Config.Open != value) { Config.Open = value; OnPropertyChanged(); RaiseConfigChanged(); } }
    }

    public bool IsLocked
    {
        get => Config.Locked;
        set { if (Config.Locked != value) { Config.Locked = value; OnPropertyChanged(); RaiseConfigChanged(); } }
    }

    public PaneKind Kind => Config.Kind;

    public ViewMode ViewMode
    {
        get => Config.ViewMode;
        set
        {
            if (Config.ViewMode != value)
            {
                Config.ViewMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IconSize));
                RaiseConfigChanged();
                RaiseItemsChanged();
            }
        }
    }

    public SortField SortField
    {
        get => Config.SortField;
        set { if (Config.SortField != value) { Config.SortField = value; OnPropertyChanged(); RaiseConfigChanged(); RefreshView(); } }
    }

    public SortDirection SortDirection
    {
        get => Config.SortDirection;
        set { if (Config.SortDirection != value) { Config.SortDirection = value; OnPropertyChanged(); RaiseConfigChanged(); RefreshView(); } }
    }

    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) RefreshView(); }
    }

    public int IconSize => IconCacheService.IconSizeFor(Config.ViewMode);

    public bool ShowFileNames => Config.ShowFileNames;

    /// <summary>Colore del testo/titolo (esposto per i binding della vista).</summary>
    public string TitleColor => Config.TitleColor;

    /// <summary>Dimensione del testo (esposta per i binding della vista).</summary>
    public double FontSizeValue => Config.FontSize;

    /// <summary>Altezza della barra del titolo in modalità compatta.</summary>
    public const double TitleBarHeight = 34;

    // ---- Comandi ----

    public RelayCommand ToggleOpenCommand { get; private set; } = null!;
    public RelayCommand ToggleLockCommand { get; private set; } = null!;
    public RelayCommand RenameCommand { get; private set; } = null!;
    public RelayCommand DuplicateCommand { get; private set; } = null!;
    public RelayCommand DeleteCommand { get; private set; } = null!;
    public RelayCommand OpenItemCommand { get; private set; } = null!;
    public RelayCommand RemoveItemCommand { get; private set; } = null!;
    public RelayCommand MoveItemUpCommand { get; private set; } = null!;
    public RelayCommand MoveItemDownCommand { get; private set; } = null!;
    public RelayCommand RefreshCommand { get; private set; } = null!;

    protected void InitCommands()
    {
        ToggleOpenCommand = new RelayCommand(() => IsOpen = !IsOpen);
        ToggleLockCommand = new RelayCommand(() => IsLocked = !IsLocked);
        RenameCommand = new RelayCommand(_ => _owner.RequestRename(this));
        DuplicateCommand = new RelayCommand(_ => _owner.DuplicatePane(this));
        DeleteCommand = new RelayCommand(_ => _owner.DeletePane(this));
        OpenItemCommand = new RelayCommand(p => OpenItem(p as PaneItemViewModel), p => p is PaneItemViewModel);
        RemoveItemCommand = new RelayCommand(p => RemoveItem(p as PaneItemViewModel), p => p is PaneItemViewModel);
        MoveItemUpCommand = new RelayCommand(p => MoveItem(p as PaneItemViewModel, -1), p => p is PaneItemViewModel);
        MoveItemDownCommand = new RelayCommand(p => MoveItem(p as PaneItemViewModel, +1), p => p is PaneItemViewModel);
        RefreshCommand = new RelayCommand(_ => RefreshContent());
    }

    /// <summary>Aggiunge riferimenti (percorsi o URL) al riquadro.</summary>
    public virtual void AddItems(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            // La stessa risorsa può essere riferita più volte, anche da più riquadri:
            // memorizziamo solo il riferimento, senza duplicare o spostare i file.
            var item = new PaneItemViewModel { Path = path, ManualOrder = Items.Count };
            item.VerifyExists();
            Items.Add(item);
            _ = item.LoadIconAsync(_owner.IconCache, IconSize);
        }
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Rimuove un elemento: elimina SOLO il riferimento, mai il file originale.</summary>
    public virtual void RemoveItem(PaneItemViewModel? item)
    {
        if (item == null) return;
        Items.Remove(item);
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Ordinamento manuale: sposta un elemento su/giù nella lista.</summary>
    public void MoveItem(PaneItemViewModel? item, int delta)
    {
        if (item == null || Config.Kind != PaneKind.Virtual) return;
        int index = Items.IndexOf(item);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= Items.Count) return;
        Items.Move(index, target);
        // Riassegna l'ordine manuale in base alla nuova posizione
        for (int i = 0; i < Items.Count; i++) Items[i].ManualOrder = i;
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Riordino manuale da drag &amp; drop: sposta un elemento alla
    /// posizione dell'elemento bersaglio (solo riquadri virtuali; se l'ordinamento
    /// non è manuale passa a manuale, così la nuova posizione resta visibile).</summary>
    public void MoveItemTo(PaneItemViewModel? item, PaneItemViewModel? target)
    {
        if (item == null || target == null || ReferenceEquals(item, target)) return;
        if (Config.Kind != PaneKind.Virtual) return;
        if (Config.SortField != SortField.Manual) SortField = SortField.Manual;
        int from = Items.IndexOf(item);
        int to = Items.IndexOf(target);
        if (from < 0 || to < 0) return;
        Items.Move(from, to);
        // Riassegna l'ordine manuale in base alla nuova posizione
        for (int i = 0; i < Items.Count; i++) Items[i].ManualOrder = i;
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Apre un elemento con il comportamento standard di Windows.</summary>
    public void OpenItem(PaneItemViewModel? item)
    {
        if (item == null) return;
        try
        {
            if (item.IsUrl && !item.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Path) { UseShellExecute = true });
                return;
            }
            if (!item.Exists)
            {
                _owner.ShowInfo(string.Format(LocalizationService.Instance.Get("Pane_MissingFile"), item.Name));
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log?.Error($"Apertura di {item.Path} fallita", ex);
            _owner.ShowError(ex.Message);
        }
    }

    /// <summary>Ricostruisce la vista applicando ricerca e ordinamento.</summary>
    public void RefreshView()
    {
        var filtered = PaneSorter.Filter(Items, SearchText);
        var sorted = PaneSorter.Sort(filtered, Config.SortField, Config.SortDirection);

        // Aggiorna la collezione preservando gli elementi esistenti
        _owner.Dispatcher.BeginInvoke(() =>
        {
            ItemsView.Clear();
            foreach (var item in sorted) ItemsView.Add(item);
        });
    }

    /// <summary>Collezione visualizzata (filtrata e ordinata).</summary>
    public ObservableCollection<PaneItemViewModel> ItemsView { get; } = new();

    /// <summary>
    /// true se la vista deve mostrare il messaggio "directory non raggiungibile".
    /// Falso nei riquadri virtuali; sovrascritto nei riquadri associati a directory.
    /// (Definita anche nella base: un binding assente lascerebbe l'elemento
    /// visibile per default nella XAML.)
    /// </summary>
    public virtual bool ShowUnavailableMessage => false;

    /// <summary>Aggiorna il contenuto (override nelle sottoclassi).</summary>
    public virtual void RefreshContent()
    {
        foreach (var item in Items) item.VerifyExists();
        RefreshView();
    }

    /// <summary>Salva lo stato corrente nella configurazione (chiamato dalla vista).
    /// <paramref name="notify"/>=false evita di ri-innescare un salvataggio
    /// (usato dal salvataggio stesso).</summary>
    public void SyncPosition(int x, int y, int width, int height, string monitorId, bool notify = true)
    {
        Config.X = x;
        Config.Y = y;
        Config.Width = width;
        Config.Height = height;
        Config.MonitorId = monitorId;
        if (notify) RaiseConfigChanged();
    }

    protected void RaiseConfigChanged() => ConfigChanged?.Invoke();
    protected void RaiseItemsChanged() => ItemsChanged?.Invoke();

    /// <summary>Notifica alle viste/controller che la configurazione è cambiata
    /// (usato dalle finestre di personalizzazione): aggiorna anche i binding
    /// dell'aspetto e pianifica il salvataggio.</summary>
    public void NotifyConfigChanged()
    {
        RaiseAppearanceChanged();
        RaiseConfigChanged();
    }

    /// <summary>Aggiorna i binding degli elementi di aspetto (colore testo, nomi,
    /// dimensione caratteri) senza pianificare il salvataggio: usato dall'anteprima
    /// in tempo reale della finestra di personalizzazione.</summary>
    public void RaiseAppearanceChanged()
    {
        OnPropertyChanged(nameof(TitleColor));
        OnPropertyChanged(nameof(ShowFileNames));
        OnPropertyChanged(nameof(FontSizeValue));
    }

    protected string L(string key) => LocalizationService.Instance.Get(key);
}