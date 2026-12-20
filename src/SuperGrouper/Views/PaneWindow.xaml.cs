using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// Finestra di un riquadro: barra del titolo, navigazione (riquadri directory),
/// contenuto con icone, ricerca, trascinamento file, ridimensionamento,
/// modalità compatta/espansione e integrazione con il desktop.
/// </summary>
public partial class PaneWindow : Window
{
    private readonly PaneViewModelBase _vm;
    private readonly MainViewModel _owner;
    private bool _dragMoved;
    private Point _dragStart;
    private DispatcherTimer? _expandTimer;
    private DispatcherTimer? _collapseTimer;
    private double _savedHeight = -1;
    private double _savedWidth = -1;
    private bool _attached;

    /// <summary>Lato (pixel) del riquadro quando è chiuso: diventa l'icona del baule.</summary>
    private const double ClosedSize = 80;

    public PaneWindow(PaneViewModelBase vm, MainViewModel owner)
    {
        InitializeComponent();
        _vm = vm;
        _owner = owner;
        DataContext = vm;

        KindGlyph.Text = vm.Kind == PaneKind.Directory ? "🗀" : "✦";
        UpdateToggleButton();
        UpdateAppearance();

        if (vm is DirectoryPaneViewModel dvm)
        {
            NavBar.Visibility = Visibility.Visible;
            UpdatePathText(dvm);
            dvm.NavigationChanged += () => UpdatePathText(dvm);
        }

        vm.PropertyChanged += Vm_PropertyChanged;
        Loaded += PaneWindow_Loaded;
        LocationChanged += (s, e) => SyncPositionToConfig();
        SizeChanged += (s, e) => { if (_vm.IsOpen) SyncPositionToConfig(); };
    }

    // ---- Inizializzazione ----

    private void PaneWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Applica lo stato aperto/chiuso (dimensioni e visibilità delle parti):
        // un riquadro salvato chiuso deve partire come icona, senza contenuto
        // (altrimenti il contenuto resta visibile e blocca i clic sul baule).
        UpdateState();

        // Integrazione con il desktop (dietro le finestre, niente taskbar/Alt+Tab)
        AttachToDesktop();
        _attached = true;
    }

    private void AttachToDesktop()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) _owner.DesktopHost.AttachWindow(handle);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Aggancio al desktop fallito (resto finestra normale): " + ex.Message);
        }
    }

    /// <summary>
    /// Riporta il riquadro sul layer del desktop (dietro le finestre).
    /// Necessario dopo un Show da nascosta, perché Show porta la finestra in primo piano.
    /// </summary>
    public void PlaceAtDesktopLayer()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) _owner.DesktopHost.PlaceAtDesktopLayer(handle);
        }
        catch { }
    }

    // ---- Aspetto ----

    /// <summary>Applica alla finestra i valori grafici correnti della configurazione:
    /// sfondo (con la sua opacità), bordo, angoli e spessore del bordo.</summary>
    public void UpdateAppearance()
    {
        var bg = ColorUtils.WithAlpha(
            ColorUtils.Parse(_vm.Config.BackgroundColor, Color.FromArgb(255, 0x20, 0x23, 0x26)),
            _vm.Config.BackgroundOpacity);
        RootBorder.Background = new SolidColorBrush(bg);
        RootBorder.BorderBrush = new SolidColorBrush(ColorUtils.Parse(_vm.Config.BorderColor, Colors.Gray));
        RootBorder.BorderThickness = new Thickness(_vm.Config.ShowBorder ? 1 : 0);
        RootBorder.CornerRadius = new CornerRadius(_vm.Config.RoundedCorners ? 8 : 0);
    }

    private void UpdateState()
    {
        if (_vm.IsOpen)
        {
            ContentArea.Visibility = Visibility.Visible;
            SearchBar.Visibility = Visibility.Visible;
            ResizeThumb.Visibility = Visibility.Visible;
            if (_vm is DirectoryPaneViewModel) NavBar.Visibility = Visibility.Visible;
            // Dimensioni valide: mai quelle dell'icona chiusa (56 px)
            var w = _savedWidth > ClosedSize ? _savedWidth : _vm.Config.Width;
            var h = _savedHeight > ClosedSize ? _savedHeight : _vm.Config.Height;
            Width = Math.Max(w, 140);
            Height = Math.Max(h, PaneViewModelBase.TitleBarHeight + 60);
        }
        else
        {
            _savedWidth = Width;
            _savedHeight = Height;
            Width = Height = ClosedSize;
            ContentArea.Visibility = Visibility.Collapsed;
            SearchBar.Visibility = Visibility.Collapsed;
            NavBar.Visibility = Visibility.Collapsed;
            ResizeThumb.Visibility = Visibility.Collapsed;
        }
        UpdateToggleButton();
    }

    private void UpdateToggleButton()
    {
        ToggleButton.Content = _vm.IsOpen ? "▾" : "▸";
        ToggleButton.ToolTip = LocalizationService.Instance.Get(_vm.IsOpen ? "Pane_Collapse" : "Pane_Expand");
    }

    private void UpdatePathText(DirectoryPaneViewModel dvm)
    {
        PathText.Text = dvm.CurrentPath;
        PathText.ToolTip = dvm.CurrentPath;
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PaneViewModelBase.IsOpen):
                UpdateState();
                break;
            case nameof(PaneViewModelBase.ViewMode):
                ApplyViewMode();
                break;
            case nameof(PaneViewModelBase.Title):
                Title = _vm.Title;
                break;
        }
    }

    /// <summary>Applica la modalità di vista: pannello a icone o elenco verticale,
    /// template dell'elemento e ricarica delle icone alla nuova dimensione.</summary>
    private void ApplyViewMode()
    {
        FrameworkElementFactory factory;
        if (_vm.ViewMode == ViewMode.List)
        {
            factory = new FrameworkElementFactory(typeof(StackPanel));
            factory.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
            ItemsList.ItemTemplate = (DataTemplate)FindResource("ListItemTemplate");
        }
        else
        {
            factory = new FrameworkElementFactory(typeof(WrapPanel));
            factory.SetValue(WrapPanel.OrientationProperty, Orientation.Horizontal);
            ItemsList.ItemTemplate = (DataTemplate)FindResource("IconItemTemplate");
        }
        ItemsList.ItemsPanel = new ItemsPanelTemplate { VisualTree = factory };

        // Ricarica le icone alla dimensione corretta per la nuova modalità
        foreach (var item in _vm.Items)
            _ = item.LoadIconAsync(_owner.IconCache, _vm.IconSize);
    }

    // ---- Barra del titolo: trascina, clic, hover ----

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragMoved = false;
        _dragStart = e.GetPosition(this);

        if (!_vm.IsLocked && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch { /* finestra già chiusa */ }

            if (!_dragMoved)
            {
                // Clic senza trascinamento: espandi/comprimi (se modalità Click)
                if (_vm.Config.CollapseMode == CollapseMode.Click)
                    _vm.IsOpen = !_vm.IsOpen;
            }
            else
            {
                ApplySnap();
                SyncPositionToConfig();
            }
        }
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            var pos = e.GetPosition(this);
            if (Math.Abs(pos.X - _dragStart.X) > 4 || Math.Abs(pos.Y - _dragStart.Y) > 4)
                _dragMoved = true;
        }
    }

    private void TitleBar_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer?.Stop();
        if (_vm.Config.CollapseMode != CollapseMode.Hover || _vm.IsOpen) return;
        _expandTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_vm.Config.ExpandDelayMs) };
        _expandTimer.Tick += (s, ev) => { _expandTimer!.Stop(); _vm.IsOpen = true; };
        _expandTimer.Start();
    }

    private void TitleBar_MouseLeave(object sender, MouseEventArgs e)
    {
        _expandTimer?.Stop();
        if (_vm.Config.CollapseMode != CollapseMode.Hover || !_vm.IsOpen) return;
        if (!_vm.Config.AutoCollapseOnMouseLeave) return;
        _collapseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_vm.Config.CollapseDelayMs) };
        _collapseTimer.Tick += (s, ev) => { _collapseTimer!.Stop(); _vm.IsOpen = false; };
        _collapseTimer.Start();
    }

    /// <summary>Clic/trascinamento sul baule chiuso: un clic riapre il riquadro,
    /// trascinando lo si sposta (come la barra titolo).</summary>
    private void ClosedIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragMoved = false;
        _dragStart = e.GetPosition(this);

        if (!_vm.IsLocked && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch { /* finestra già chiusa */ }

            if (!_dragMoved)
                _vm.IsOpen = true;
            else
            {
                ApplySnap();
                SyncPositionToConfig();
            }
        }
    }

    // ---- Menu contestuale ----

    private void TitleBar_RightClick(object sender, MouseButtonEventArgs e)
    {
        ShowContextMenu();
    }

    private void ShowContextMenu()
    {
        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = loc.Get(key) };
            item.Click += (s, e) => action();
            menu.Items.Add(item);
        }

        Add("Pane_Rename", () => _owner.RequestRename(_vm));
        Add("Pane_Duplicate", () => _owner.DuplicatePane(_vm));
        Add("Pane_Personalize", () => OpenPersonalize());
        menu.Items.Add(new Separator());
        Add(_vm.IsLocked ? "Pane_Unlock" : "Pane_Lock", () => _vm.IsLocked = !_vm.IsLocked);
        menu.Items.Add(new Separator());

        // Modalità di vista (selezione esclusiva: una sola dimensione attiva)
        var viewMenu = new MenuItem { Header = loc.Get("Pane_ViewMode") };
        var viewItems = new List<MenuItem>();
        foreach (ViewMode mode in Enum.GetValues<ViewMode>())
        {
            var item = new MenuItem { Header = loc.Get("View_" + mode), IsCheckable = true, IsChecked = _vm.ViewMode == mode };
            item.Click += (s, e) =>
            {
                _vm.ViewMode = mode;
                foreach (var other in viewItems) other.IsChecked = ReferenceEquals(other, item);
            };
            viewItems.Add(item);
            viewMenu.Items.Add(item);
        }
        menu.Items.Add(viewMenu);

        // Ordinamento (campo esclusivo + direzione esclusiva)
        var sortMenu = new MenuItem { Header = loc.Get("Pane_Sort") };
        var fieldItems = new List<MenuItem>();
        foreach (SortField field in Enum.GetValues<SortField>())
        {
            var item = new MenuItem { Header = loc.Get("Sort_" + field), IsCheckable = true, IsChecked = _vm.SortField == field };
            item.Click += (s, e) =>
            {
                _vm.SortField = field;
                foreach (var other in fieldItems) other.IsChecked = ReferenceEquals(other, item);
            };
            fieldItems.Add(item);
            sortMenu.Items.Add(item);
        }
        sortMenu.Items.Add(new Separator());
        var asc = new MenuItem { Header = loc.Get("Sort_Ascending"), IsCheckable = true, IsChecked = _vm.SortDirection == SortDirection.Ascending };
        var desc = new MenuItem { Header = loc.Get("Sort_Descending"), IsCheckable = true, IsChecked = _vm.SortDirection == SortDirection.Descending };
        asc.Click += (s, e) => { _vm.SortDirection = SortDirection.Ascending; asc.IsChecked = true; desc.IsChecked = false; };
        desc.Click += (s, e) => { _vm.SortDirection = SortDirection.Descending; desc.IsChecked = true; asc.IsChecked = false; };
        sortMenu.Items.Add(asc);
        sortMenu.Items.Add(desc);
        menu.Items.Add(sortMenu);

        menu.Items.Add(new Separator());

        if (_vm.Kind == PaneKind.Virtual)
        {
            Add("Pane_AddFiles", () =>
            {
                var dialog = new OpenFileDialog
                {
                    Multiselect = true,
                    Title = loc.Get("Pane_AddFiles")
                };
                if (dialog.ShowDialog() == true)
                    _vm.AddItems(dialog.FileNames);
            });
        }
        else if (_vm is DirectoryPaneViewModel dvm)
        {
            Add("Pane_SetDirectory", () => _owner.RequestSetDirectory(dvm));
            Add("Pane_OpenInExplorer", () => dvm.OpenCurrentInExplorer());
        }

        Add("Pane_Refresh", () => _vm.RefreshContent());
        menu.Items.Add(new Separator());
        Add("Pane_Delete", () => _owner.DeletePane(_vm));

        // Menu anche sul contenuto (tasto destro)
        ContentArea.ContextMenu = menu;
        menu.PlacementTarget = TitleBar;
        menu.IsOpen = true;
    }

    // ---- Cancellazione icone dentro il riquadro ----

    private void Item_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem lbi || lbi.DataContext is not PaneItemViewModel item) return;
        lbi.IsSelected = true;
        ShowItemContextMenu(item, lbi);
        e.Handled = true;
    }

    /// <summary>Menu contestuale della singola icona: apri ed elimina.</summary>
    private void ShowItemContextMenu(PaneItemViewModel item, ListBoxItem target)
    {
        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        var open = new MenuItem { Header = loc.Get("Pane_Open") };
        open.Click += (_, _) => _vm.OpenItem(item);

        var del = new MenuItem { Header = loc.Get("Item_Delete") };
        del.Click += (_, _) => DeleteItem(item);

        menu.Items.Add(open);
        menu.Items.Add(del);
        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }

    private void Items_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && ItemsList.SelectedItem is PaneItemViewModel item)
        {
            DeleteItem(item);
            e.Handled = true;
        }
    }

    /// <summary>Cancella l'icona dal riquadro: nei riquadri virtuali rimuove
    /// solo il riferimento; nei riquadri da directory sposta il file nel
    /// Cestino (nessuna cancellazione definitiva in 0.1.0). Sempre con conferma.</summary>
    private void DeleteItem(PaneItemViewModel item)
    {
        var loc = LocalizationService.Instance;
        if (_vm.Kind == PaneKind.Virtual)
        {
            string msg = string.Format(loc.Get("Item_DeleteConfirmVirtual"), item.Name);
            if (_owner.Confirm(loc.Get("Item_Delete"), msg))
                _vm.RemoveItem(item);
        }
        else if (_vm is DirectoryPaneViewModel dvm)
        {
            string msg = string.Format(loc.Get("Item_DeleteConfirmDirectory"), item.Name);
            if (_owner.Confirm(loc.Get("Item_Delete"), msg))
                dvm.DeleteItemToRecycleBin(item);
        }
    }

    private void OpenPersonalize()
    {
        var dialog = new PaneSettingsDialog(_vm, this) { Owner = this };
        var ok = dialog.ShowDialog() == true;
        // Aggiorna sempre: se annullato, il dialogo ha già ripristinato i valori originali
        UpdateAppearance();
        if (ok)
        {
            ApplyViewMode();
            _owner.SaveLayoutNow();
        }
    }

    // ---- Elementi: doppio clic ----

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsList.SelectedItem is PaneItemViewModel item)
            _vm.OpenItem(item);
    }

    // ---- Riordino manuale delle icone dentro il riquadro (drag & drop) ----

    private Point _itemDragStart;

    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _itemDragStart = e.GetPosition(null);
    }

    private void Item_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (sender is not DependencyObject source) return;
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _itemDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _itemDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if ((sender as FrameworkElement)?.DataContext is not PaneItemViewModel item) return;
        DragDrop.DoDragDrop(source, new DataObject(typeof(PaneItemViewModel), item), DragDropEffects.Move);
    }

    private void Item_DragOver(object sender, DragEventArgs e)
    {
        // Trascinamento esterno (file/URL): lascia decidere all'area di contenuto
        if (!e.Data.GetDataPresent(typeof(PaneItemViewModel))) return;
        var src = e.Data.GetData(typeof(PaneItemViewModel)) as PaneItemViewModel;
        var tgt = (sender as FrameworkElement)?.DataContext as PaneItemViewModel;
        e.Effects = src != null && tgt != null && !ReferenceEquals(src, tgt)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Item_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(PaneItemViewModel))) return;
        var src = e.Data.GetData(typeof(PaneItemViewModel)) as PaneItemViewModel;
        var tgt = (sender as FrameworkElement)?.DataContext as PaneItemViewModel;
        if (src != null && tgt != null) _vm.MoveItemTo(src, tgt);
        e.Handled = true;
    }

    // ---- Trascinamento file/cartelle/URL ----

    private void Content_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ||
                   e.Data.GetDataPresent(DataFormats.UnicodeText) ||
                   e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Content_Drop(object sender, DragEventArgs e)
    {
        var paths = new List<string>();
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            paths.AddRange((string[])e.Data.GetData(DataFormats.FileDrop)!);
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText))
        {
            var text = ((string)e.Data.GetData(DataFormats.UnicodeText)!).Trim();
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                paths.Add(text);
        }

        if (paths.Count == 0) return;

        if (_vm is DirectoryPaneViewModel dvm)
            dvm.AddDroppedFiles(paths);
        else
            _vm.AddItems(paths);

        e.Handled = true;
    }

    // ---- Ridimensionamento ----

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_vm.IsLocked) return;
        Width = Math.Max(140, Width + e.HorizontalChange);
        Height = Math.Max(PaneViewModelBase.TitleBarHeight + 60, Height + e.VerticalChange);
    }

    // ---- Snap e posizione ----

    private void ApplySnap()
    {
        if (!_owner.Settings.SnapEnabled) return;
        int grid = Math.Max(4, _owner.Settings.SnapGridSize);
        Left = Math.Round(Left / grid) * grid;
        Top = Math.Round(Top / grid) * grid;

        // Allineamento ai bordi degli altri riquadri (soglia 8 px)
        const double threshold = 8;
        foreach (var other in _owner.Panes)
        {
            if (other.Id == _vm.Id) continue;
            var w = _owner.GetWindow(other);
            if (w == null) continue;

            if (Math.Abs(Left - w.Left) < threshold) Left = w.Left;
            if (Math.Abs(Left + Width - (w.Left + w.Width)) < threshold) Left = w.Left + w.Width - Width;
            if (Math.Abs(Top - w.Top) < threshold) Top = w.Top;
            if (Math.Abs(Top + Height - (w.Top + w.Height)) < threshold) Top = w.Top + w.Height - Height;
        }
    }

    private void SyncPositionToConfig()
    {
        if (!_attached) return;
        try
        {
            var center = new Point(Left + Width / 2, Top + Height / 2);
            var monitor = _owner.Monitors.FindMonitorContaining(center);
            // Da chiuso la finestra è l'icona (56 px): salva la posizione ma
            // conserva le dimensioni reali del riquadro aperto.
            var w = _savedWidth > ClosedSize ? _savedWidth : _vm.Config.Width;
            var h = _savedHeight > ClosedSize ? _savedHeight : _vm.Config.Height;
            if (_vm.IsOpen) { w = Width; h = Height; }
            _vm.SyncPosition((int)Left, (int)Top, (int)w, (int)h, monitor.Id);
        }
        catch { }
    }
}