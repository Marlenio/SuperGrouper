using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using SuperGrouper.Models;
using SuperGrouper.Services;

namespace SuperGrouper.ViewModels;

/// <summary>
/// State and commands common to all panes (virtual and directory-associated).
/// The ViewModel does not know about the window: the view (PaneWindow) simply
/// binds the properties and executes the commands (MVVM architecture).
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

    /// <summary>Main ViewModel (services, dialogs, persistence).</summary>
    protected MainViewModel Owner => _owner;

    /// <summary>Persisted configuration of the pane.</summary>
    public PaneConfig Config { get; }

    public string Id => Config.Id;

    public ObservableCollection<PaneItemViewModel> Items { get; }

    /// <summary>Raised when the configuration changes (for saving).</summary>
    public event Action? ConfigChanged;

    /// <summary>Raised when the items change (for saving the references).</summary>
    public event Action? ItemsChanged;

    // ---- View-bound properties ----
    // (Config is a persistence class: the properties notify the change
    //  to the configuration and to the view, without duplicate fields.)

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

    /// <summary>Text/title color (exposed for view bindings).</summary>
    public string TitleColor => Config.TitleColor;

    /// <summary>Font size (exposed for view bindings).</summary>
    public double FontSizeValue => Config.FontSize;

    /// <summary>Title bar height in compact mode.</summary>
    public const double TitleBarHeight = 34;

    // ---- Commands ----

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

    /// <summary>Adds references (paths or URLs) to the pane.</summary>
    public virtual void AddItems(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            // The same resource can be referenced multiple times, even from multiple panes:
            // we store only the reference, without duplicating or moving the files.
            var item = new PaneItemViewModel { Path = path, ManualOrder = Items.Count };
            // Restore the persisted customization (name/icon/scale) before the
            // first icon load, so the custom icon appears immediately.
            if (Config.ItemOverrides.TryGetValue(path, out var ov))
                item.ApplyOverride(ov);
            _ = item.VerifyExistsAsync();
            Items.Add(item);
            _ = item.LoadIconAsync(_owner.IconCache, IconSize);
        }
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Removes an item: deletes ONLY the reference, never the original file.</summary>
    public virtual void RemoveItem(PaneItemViewModel? item)
    {
        if (item == null) return;
        Items.Remove(item);
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Manual ordering: moves an item up/down in the list.</summary>
    public virtual void MoveItem(PaneItemViewModel? item, int delta)
    {
        if (item == null || Config.Kind != PaneKind.Virtual) return;
        // The move follows the VISIBLE order: with an active search filter,
        // "down" must reach the next item the user can see, not the next entry
        // of the unfiltered list.
        int visible = ItemsView.IndexOf(item);
        if (visible < 0) return;
        int targetVisible = visible + delta;
        if (targetVisible < 0 || targetVisible >= ItemsView.Count) return;
        int index = Items.IndexOf(item);
        int target = Items.IndexOf(ItemsView[targetVisible]);
        if (index < 0 || target < 0) return;
        // With a different sorting the manual move would not be visible:
        // switch to manual (same behavior as MoveItemTo).
        if (Config.SortField != SortField.Manual) SortField = SortField.Manual;
        Items.Move(index, target);
        // Reassigns the manual order based on the new position
        for (int i = 0; i < Items.Count; i++) Items[i].ManualOrder = i;
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Manual reordering via drag &amp; drop: moves an item to the
    /// position of the target item (virtual panes only; if the ordering
    /// is not manual it switches to manual, so the new position stays visible).</summary>
    public virtual void MoveItemTo(PaneItemViewModel? item, PaneItemViewModel? target)
    {
        if (item == null || target == null || ReferenceEquals(item, target)) return;
        if (Config.Kind != PaneKind.Virtual) return;
        if (Config.SortField != SortField.Manual) SortField = SortField.Manual;
        int from = Items.IndexOf(item);
        int to = Items.IndexOf(target);
        if (from < 0 || to < 0) return;
        Items.Move(from, to);
        // Reassigns the manual order based on the new position
        for (int i = 0; i < Items.Count; i++) Items[i].ManualOrder = i;
        RaiseItemsChanged();
        RefreshView();
    }

    // ---- Item customization (virtual panes only): rename, custom icon, scale ----

    /// <summary>Renames the label of a reference (the original file or URL
    /// is never touched) and persists the override.</summary>
    public void SetItemDisplayName(PaneItemViewModel? item, string? name)
    {
        if (item == null || Config.Kind != PaneKind.Virtual) return;
        item.DisplayName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        SaveItemOverride(item);
    }

    /// <summary>Sets a custom icon file (.ico or image) for the item.</summary>
    public void SetItemIcon(PaneItemViewModel? item, string? iconPath)
    {
        if (item == null || Config.Kind != PaneKind.Virtual || string.IsNullOrWhiteSpace(iconPath)) return;
        item.CustomIconPath = iconPath;
        SaveItemOverride(item);
        _ = item.LoadIconAsync(_owner.IconCache, IconSize);
    }

    /// <summary>Scales the icon of the item relative to the pane's icon size.</summary>
    public void SetItemIconScale(PaneItemViewModel? item, double scale)
    {
        if (item == null || Config.Kind != PaneKind.Virtual) return;
        item.IconScale = Math.Clamp(scale, 0.25, 4.0);
        item.IconDisplaySize = Math.Max(8, (int)Math.Round(IconSize * item.IconScale));
        SaveItemOverride(item);
        _ = item.LoadIconAsync(_owner.IconCache, IconSize);
    }

    /// <summary>Removes icon customization (custom file and scale): the item
    /// goes back to the system icon at the pane's size.</summary>
    public void ResetItemIcon(PaneItemViewModel? item)
    {
        if (item == null || Config.Kind != PaneKind.Virtual) return;
        item.CustomIconPath = null;
        item.IconScale = 1.0;
        item.IconDisplaySize = IconSize;
        SaveItemOverride(item);
        _ = item.LoadIconAsync(_owner.IconCache, IconSize);
    }

    /// <summary>Writes (or removes) the override record of an item in the
    /// configuration and schedules the save of layout.json.</summary>
    private void SaveItemOverride(PaneItemViewModel item)
    {
        var ov = item.BuildOverride();
        if (ov == null) Config.ItemOverrides.Remove(item.Path);
        else Config.ItemOverrides[item.Path] = ov;
        RaiseItemsChanged();
        RefreshView();
    }

    /// <summary>Opens an item with the standard Windows behavior.</summary>
    public void OpenItem(PaneItemViewModel? item)
    {
        if (item == null) return;
        try
        {
            if (item.IsWebUrl)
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
            App.Log?.Error($"Opening {item.Path} failed", ex);
            _owner.ShowError(ex.Message);
        }
    }

    /// <summary>Rebuilds the view by applying search and sorting.</summary>
    public void RefreshView()
    {
        // Items and ItemsView are UI-owned collections. Marshal before
        // enumerating them when a background operation requests a refresh.
        if (!_owner.Dispatcher.CheckAccess())
        {
            _owner.Dispatcher.Invoke(RefreshView);
            return;
        }

        var filtered = PaneSorter.Filter(Items, SearchText);
        var sorted = PaneSorter.Sort(filtered, Config.SortField, Config.SortDirection);
        ItemsView.Clear();
        foreach (var item in sorted) ItemsView.Add(item);
    }

    /// <summary>Displayed collection (filtered and sorted).</summary>
    public ObservableCollection<PaneItemViewModel> ItemsView { get; } = new();

    /// <summary>
    /// true if the view should show the "directory unreachable" message.
    /// False in virtual panes; overridden in directory-associated panes.
    /// (Also defined in the base: a missing binding would leave the element
    /// visible by default in the XAML.)
    /// </summary>
    public virtual bool ShowUnavailableMessage => false;

    /// <summary>
    /// Message shown when the pane has no items. Overridden in directory
    /// panes to point out the missing associated directory.
    /// </summary>
    public virtual string EmptyMessageText => L("Pane_Empty");

    /// <summary>Refreshes the content (override in subclasses).</summary>
    public virtual void RefreshContent()
    {
        foreach (var item in Items) _ = item.VerifyExistsAsync();
        RefreshView();
    }

    /// <summary>Saves the current state in the configuration (called by the view).
    /// <paramref name="notify"/>=false avoids re-triggering a save
    /// (used by the save itself).</summary>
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

    /// <summary>Notifies views/controllers that the configuration changed
    /// (used by the customization windows): also refreshes the appearance
    /// bindings and schedules the save.</summary>
    public void NotifyConfigChanged()
    {
        RaiseAppearanceChanged();
        RaiseConfigChanged();
    }

    /// <summary>Refreshes the appearance-related bindings (text color, names,
    /// font size) without scheduling the save: used by the real-time preview
    /// in the customization window.</summary>
    public void RaiseAppearanceChanged()
    {
        OnPropertyChanged(nameof(TitleColor));
        OnPropertyChanged(nameof(ShowFileNames));
        OnPropertyChanged(nameof(FontSizeValue));
    }

    protected string L(string key) => LocalizationService.Instance.Get(key);
}