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
/// Window for a pane: title bar, navigation (directory panes),
/// content with icons, search, file drag-and-drop, resizing,
/// compact/expand mode and desktop integration.
/// </summary>
public partial class PaneWindow : Window
{
    private readonly PaneViewModelBase _vm;
    private readonly MainViewModel _owner;
    private bool _dragMoved;
    private DispatcherTimer? _expandTimer;
    private DispatcherTimer? _collapseTimer;
    private double _savedHeight = -1;
    private double _savedWidth = -1;
    private bool _attached;
    /// <summary>Top of the bar saved when the pane was expanded upward
    /// (it did not fit below): restored when collapsing.</summary>
    private double _collapsedTop = double.NaN;
    private bool _shiftedForExpand;

    public PaneWindow(PaneViewModelBase vm, MainViewModel owner)
    {
        InitializeComponent();
        _vm = vm;
        _owner = owner;
        DataContext = vm;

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

    // ---- Initialization ----

    private void PaneWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Apply the open/closed state (size and visibility of the parts):
        // a pane saved as closed must start as an icon, without content
        // (otherwise the content stays visible and blocks clicks on the chest).
        UpdateState();

        // Desktop integration (behind windows, no taskbar/Alt+Tab)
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
            App.Log?.Warn("Desktop attach failed (staying a normal window): " + ex.Message);
        }
    }

    /// <summary>
    /// Puts the pane back on the desktop layer (behind windows).
    /// Necessary after a Show from hidden, because Show brings the window to the foreground.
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

    // ---- Appearance ----

    /// <summary>Applies the current graphical values from the configuration to the window:
    /// background (with its opacity), border, corners and border thickness.</summary>
    public void UpdateAppearance()
    {
        var baseColor = ColorUtils.Parse(_vm.Config.BackgroundColor, Color.FromArgb(255, 0x20, 0x23, 0x26));
        RootBorder.Background = new SolidColorBrush(ColorUtils.WithAlpha(baseColor, _vm.Config.BackgroundOpacity));
        RootBorder.BorderBrush = new SolidColorBrush(ColorUtils.Parse(_vm.Config.BorderColor, Colors.Gray));
        RootBorder.BorderThickness = new Thickness(_vm.Config.ShowBorder ? 1 : 0);
        RootBorder.CornerRadius = new CornerRadius(_vm.Config.RoundedCorners ? 8 : 0);

        // Bars (title, navigation, search) in a different shade of the background:
        // lighter on dark backgrounds, darker on light ones. Without this, on a
        // uniform background the title bar and the search bar are not visible.
        double r = _vm.Config.RoundedCorners ? 8 : 0;
        TitleBar.CornerRadius = new CornerRadius(r, r, 0, 0);
        TitleBar.Background = BarBrush(baseColor, 0.10);
        var thinBar = BarBrush(baseColor, 0.16);
        NavBar.Background = thinBar;
        SearchBar.Background = thinBar;
    }

    private SolidColorBrush BarBrush(Color baseColor, double amount)
        => new SolidColorBrush(ColorUtils.WithAlpha(ColorUtils.BarShade(baseColor, amount), _vm.Config.BackgroundOpacity));

    private void UpdateState()
    {
        if (_vm.IsOpen)
        {
            ContentArea.Visibility = Visibility.Visible;
            SearchBar.Visibility = _vm.Config.ShowSearchBar ? Visibility.Visible : Visibility.Collapsed;
            ResizeThumb.Visibility = Visibility.Visible;
            if (_vm is DirectoryPaneViewModel) NavBar.Visibility = Visibility.Visible;
            // Valid dimensions: never those of the closed bar (34 px)
            var w = _savedWidth > 0 ? _savedWidth : _vm.Config.Width;
            var h = _savedHeight > 0 ? _savedHeight : _vm.Config.Height;
            Width = Math.Max(w, 140);
            Height = Math.Max(h, PaneViewModelBase.TitleBarHeight + 60);
            ExpandUpwardIfItDoesNotFitBelow();
        }
        else
        {
            // Closed pane: simple bar (title bar only), width unchanged
            _savedWidth = Width;
            _savedHeight = Height;
            double expandedBottom = Top + Height; // bottom edge before compacting
            Height = PaneViewModelBase.TitleBarHeight;
            ContentArea.Visibility = Visibility.Collapsed;
            SearchBar.Visibility = Visibility.Collapsed;
            NavBar.Visibility = Visibility.Collapsed;
            ResizeThumb.Visibility = Visibility.Collapsed;
            // The pane had been expanded upward (no room below): the bar
            // goes back to its original position, gap from the taskbar
            // included. The taskbar-edge snap is only for the other cases
            // (e.g. a pane restored already expanded after a restart),
            // otherwise it would override the original position.
            if (_shiftedForExpand && !double.IsNaN(_collapsedTop))
            {
                Top = _collapsedTop;
                _shiftedForExpand = false;
            }
            else
            {
                // Pane at the edge of the taskbar: the bar goes flush with it
                // (0 px). This also fixes the case of a pane restored expanded
                // after a restart, which otherwise would leave the bar at the top.
                SnapBarToTaskbarEdge(expandedBottom);
            }
        }
        UpdateToggleButton();
    }

    /// <summary>Work area of the monitor (taskbar excluded); falls back to
    /// the full monitor bounds when it is not available.</summary>
    private static Rect WorkAreaOf(MonitorInfo monitor)
        => monitor.WorkArea.IsEmpty ? monitor.Bounds : monitor.WorkArea;

    /// <summary>
    /// When compacting, if the expanded pane touched the lower edge of the
    /// work area (taskbar), the bar is placed flush with that edge.
    /// </summary>
    private void SnapBarToTaskbarEdge(double expandedBottom)
    {
        try
        {
            var monitor = _owner.Monitors.FindMonitorContaining(
                new Point(Left + Width / 2, Top + PaneViewModelBase.TitleBarHeight / 2));
            var work = WorkAreaOf(monitor);
            double gap = work.Bottom - expandedBottom;
            if (gap is >= -24 and <= 24)
                Top = work.Bottom - PaneViewModelBase.TitleBarHeight;
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Bar positioning: " + ex.Message);
        }
    }

    /// <summary>After a drag the window never goes below the work area:
    /// if it passes the taskbar edge it is placed flush with it (0 px).</summary>
    private void ClampToWorkArea()
    {
        try
        {
            var monitor = _owner.Monitors.FindMonitorContaining(
                new Point(Left + Width / 2, Top + Height / 2));
            var work = WorkAreaOf(monitor);
            if (Top + Height > work.Bottom)
                Top = Math.Max(work.Top, work.Bottom - Height);
            if (Top < work.Top) Top = work.Top;
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Positioning after drag: " + ex.Message);
        }
    }

    /// <summary>
    /// A collapsed pane expands downward from the bar; if the expanded pane
    /// would go past the lower edge of the work area (taskbar), it grows
    /// upward instead (bottom edge flush with the work area, 0 px from the
    /// taskbar). If there is no room upward either, it is pinned to the top.
    /// </summary>
    private void ExpandUpwardIfItDoesNotFitBelow()
    {
        try
        {
            var monitor = _owner.Monitors.FindMonitorContaining(
                new Point(Left + Width / 2, Top + PaneViewModelBase.TitleBarHeight / 2));
            var work = WorkAreaOf(monitor);
            if (Top + Height <= work.Bottom) { _shiftedForExpand = false; return; }

            double newTop = work.Bottom - Height;
            if (newTop < work.Top) newTop = work.Top; // too tall even upward: pin to top
            if (newTop < Top)
            {
                _collapsedTop = Top;
                _shiftedForExpand = true;
                Top = newTop;
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Pane expansion: " + ex.Message);
        }
    }

    private void UpdateToggleButton()
    {
        ToggleButton.Content = _vm.IsOpen ? "▾" : "▸";
        ToggleButton.ToolTip = LocalizationService.Instance.Get(_vm.IsOpen ? "Pane_Collapse" : "Pane_Expand");
    }

    /// <summary>Shows or hides the bottom search bar according to the
    /// configuration (also used by the real-time preview of the
    /// customization window).</summary>
    public void UpdateSearchBarVisibility()
    {
        if (_vm.IsOpen)
            SearchBar.Visibility = _vm.Config.ShowSearchBar ? Visibility.Visible : Visibility.Collapsed;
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

    /// <summary>Applies the view mode: icon panel or vertical list,
    /// item template and reloading of icons at the new size.</summary>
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
            // Icons centered in the pane (same as the initial XAML template)
            factory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            ItemsList.ItemTemplate = (DataTemplate)FindResource("IconItemTemplate");
        }
        ItemsList.ItemsPanel = new ItemsPanelTemplate { VisualTree = factory };

        // Reloads the icons at the correct size for the new mode
        foreach (var item in _vm.Items)
            _ = item.LoadIconAsync(_owner.IconCache, _vm.IconSize);
    }

    // ---- Title bar: drag, click, hover ----

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsLocked && e.ButtonState == MouseButtonState.Pressed)
        {
            // During DragMove the window follows the cursor, so positions
            // relative to the window stay constant and do not detect the
            // drag: instead, compare the cursor's screen coordinates
            // before and after the drag.
            ShellInterop.GetCursorPos(out var before);
            try { DragMove(); }
            catch { /* window already closed */ }
            ShellInterop.GetCursorPos(out var after);

            _dragMoved = Math.Abs(after.X - before.X) > 4 || Math.Abs(after.Y - before.Y) > 4;

            if (!_dragMoved)
            {
                // Click without dragging: expand/collapse (if Click mode)
                if (_vm.Config.CollapseMode == CollapseMode.Click)
                    _vm.IsOpen = !_vm.IsOpen;
            }
            else
            {
                ApplySnap();
                ClampToWorkArea();
                SyncPositionToConfig();
                // The bar follows the window: after a drag the "original"
                // position to restore on collapse is the new top.
                if (_shiftedForExpand) _collapsedTop = Top;
            }
        }
    }

    private void TitleBar_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer?.Stop();
        if (_vm.Config.CollapseMode != CollapseMode.Hover || _vm.IsOpen) return;
        // A single handler for the timer's lifetime: adding one on every
        // mouse-over would accumulate them. The interval is re-read on each
        // start, so delay changes take effect immediately.
        if (_expandTimer == null)
        {
            _expandTimer = new DispatcherTimer();
            _expandTimer.Tick += (s, ev) => { _expandTimer!.Stop(); _vm.IsOpen = true; };
        }
        _expandTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, _vm.Config.ExpandDelayMs));
        _expandTimer.Start();
    }

    private void TitleBar_MouseLeave(object sender, MouseEventArgs e)
    {
        _expandTimer?.Stop();
        if (_vm.Config.CollapseMode != CollapseMode.Hover || !_vm.IsOpen) return;
        if (!_vm.Config.AutoCollapseOnMouseLeave) return;
        if (_collapseTimer == null)
        {
            _collapseTimer = new DispatcherTimer();
            _collapseTimer.Tick += (s, ev) => { _collapseTimer!.Stop(); _vm.IsOpen = false; };
        }
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, _vm.Config.CollapseDelayMs));
        _collapseTimer.Start();
    }

    // ---- Context menu ----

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

        // View mode (exclusive selection: only one size active)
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

        // Sorting (exclusive field + exclusive direction)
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

        // Menu also on the content (right-click)
        ContentArea.ContextMenu = menu;
        menu.PlacementTarget = TitleBar;
        menu.IsOpen = true;
    }

    // ---- Deleting icons inside the pane ----

    private void Item_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem lbi || lbi.DataContext is not PaneItemViewModel item) return;
        lbi.IsSelected = true;
        ShowItemContextMenu(item, lbi);
        e.Handled = true;
    }

    /// <summary>Context menu for a single icon: open, customization (virtual
    /// panes: rename, custom icon, icon scale) and delete.</summary>
    private void ShowItemContextMenu(PaneItemViewModel item, ListBoxItem target)
    {
        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        var open = new MenuItem { Header = loc.Get("Pane_Open") };
        open.Click += (_, _) => _vm.OpenItem(item);
        menu.Items.Add(open);

        if (_vm.Kind == PaneKind.Virtual)
        {
            var rename = new MenuItem { Header = loc.Get("Item_Rename") };
            rename.Click += (_, _) =>
            {
                var dlg = new InputDialog(loc.Get("Item_RenamePrompt"), item.Name) { Owner = this };
                if (dlg.ShowDialog() == true)
                    _vm.SetItemDisplayName(item, dlg.Result);
            };
            menu.Items.Add(rename);

            var changeIcon = new MenuItem { Header = loc.Get("Item_ChangeIcon") };
            changeIcon.Click += (_, _) =>
            {
                var dialog = new OpenFileDialog
                {
                    Filter = loc.Get("Item_IconFilter") + "|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif",
                    Title = loc.Get("Item_ChangeIcon")
                };
                if (dialog.ShowDialog() == true)
                    _vm.SetItemIcon(item, dialog.FileName);
            };
            menu.Items.Add(changeIcon);

            var sizeMenu = new MenuItem { Header = loc.Get("Item_IconSize") };
            foreach (double factor in new[] { 0.5, 0.75, 1.0, 1.5, 2.0, 3.0 })
            {
                var mi = new MenuItem
                {
                    Header = (factor * 100).ToString("0") + "%",
                    IsCheckable = true,
                    IsChecked = Math.Abs(item.IconScale - factor) < 0.01
                };
                double captured = factor;
                mi.Click += (_, _) => _vm.SetItemIconScale(item, captured);
                sizeMenu.Items.Add(mi);
            }
            menu.Items.Add(sizeMenu);

            if (item.CustomIconPath != null || Math.Abs(item.IconScale - 1.0) > 0.01)
            {
                var reset = new MenuItem { Header = loc.Get("Item_ResetIcon") };
                reset.Click += (_, _) => _vm.ResetItemIcon(item);
                menu.Items.Add(reset);
            }
            menu.Items.Add(new Separator());
        }

        var del = new MenuItem { Header = loc.Get("Item_Delete") };
        del.Click += (_, _) => DeleteItem(item);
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

    /// <summary>Deletes the icon from the pane: in virtual panes it removes
    /// only the reference; in directory panes it moves the file to the
    /// Recycle Bin (no permanent deletion). Always with confirmation.</summary>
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
        // Always update: if cancelled, the dialog has already restored the original values
        UpdateAppearance();
        UpdateSearchBarVisibility();
        if (ok)
        {
            ApplyViewMode();
            _owner.SaveLayoutNow();
        }
    }

    // ---- Items: double-click (or single-click with SingleClickOpen) ----

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // With single-click mode the item was already launched on mouse-up:
        // handling the double-click too would open it twice.
        if (_vm.Config.SingleClickOpen) return;
        if (ItemsList.SelectedItem is PaneItemViewModel item)
            _vm.OpenItem(item);
    }

    private ListBoxItem? _itemDownContainer;
    private PaneItemViewModel? _lastSingleClickItem;
    private DateTime _lastSingleClickTime;

    /// <summary>Single-click launch (when enabled in the Customize dialog):
    /// the item opens on mouse-up if the press started and ended on the same
    /// item without a drag. A short debounce prevents a double click from
    /// launching the same item twice.</summary>
    private void Item_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.Config.SingleClickOpen || e.ChangedButton != MouseButton.Left) return;
        if (sender is not ListBoxItem container || container != _itemDownContainer) return;
        if (container.DataContext is not PaneItemViewModel item) return;

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _itemDragStart.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(pos.Y - _itemDragStart.Y) >= SystemParameters.MinimumVerticalDragDistance)
            return; // it was a drag (reordering), not a click

        var now = DateTime.UtcNow;
        if (ReferenceEquals(item, _lastSingleClickItem) && (now - _lastSingleClickTime).TotalMilliseconds < 500)
            return;
        _lastSingleClickItem = item;
        _lastSingleClickTime = now;
        _vm.OpenItem(item);
    }

    // ---- Manual reordering of icons inside the pane (drag & drop) ----

    private Point _itemDragStart;

    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _itemDragStart = e.GetPosition(null);
        _itemDownContainer = sender as ListBoxItem;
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
        // External drag (files/URLs): let the content area decide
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

    // ---- Dragging files/folders/URLs ----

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

    // ---- Resizing ----

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_vm.IsLocked) return;
        Width = Math.Max(140, Width + e.HorizontalChange);
        Height = Math.Max(PaneViewModelBase.TitleBarHeight + 60, Height + e.VerticalChange);
    }

    // ---- Snap and position ----

    private void ApplySnap()
    {
        if (!_owner.Settings.SnapEnabled) return;
        int grid = Math.Max(4, _owner.Settings.SnapGridSize);
        Left = Math.Round(Left / grid) * grid;
        Top = Math.Round(Top / grid) * grid;

        // Alignment to the edges of the other panes (threshold 8 px)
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
            // When closed the window is the bar (34 px): save the position but
            // keep the real dimensions of the open pane.
            var w = _savedWidth > 0 ? _savedWidth : _vm.Config.Width;
            var h = _savedHeight > 0 ? _savedHeight : _vm.Config.Height;
            if (_vm.IsOpen) { w = Width; h = Height; }
            _vm.SyncPosition((int)Left, (int)Top, (int)w, (int)h, monitor.Id);
        }
        catch (Exception ex)
        {
            // Logged instead of swallowed: a positioning problem must
            // leave a trace in the log.
            App.Log?.Warn("Pane position sync: " + ex.Message);
        }
    }
}