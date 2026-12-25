using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// Per-pane customization: colors (with a clickable palette),
/// opacity with real-time preview, corners, border, names, font
/// size, and collapse behavior.
/// Changes are previewed on the pane while editing the dialog and
/// are saved only when confirmed with OK; on cancel, the original values
/// are restored.
/// </summary>
public partial class PaneSettingsDialog : Window
{
    private readonly PaneViewModelBase _vm;
    private readonly PaneWindow _window;
    private readonly PaneConfig _original;

    /// <summary>Color swatches shown in the palette below each color field.</summary>
    private static readonly string[] PaletteColors =
    {
        "#FFFFFF", "#F5F5F5", "#E8E8E8", "#D7D7D7", "#C8C8C8", "#9E9E9E", "#6E6E6E", "#424242", "#202020", "#000000",
        "#E57373", "#FFB74D", "#FFF176", "#81C784", "#4DB6AC", "#64B5F6", "#7986CB", "#BA68C8", "#F06292", "#A1887F"
    };

    public PaneSettingsDialog(PaneViewModelBase vm, PaneWindow window)
    {
        InitializeComponent();
        _vm = vm;
        _window = window;
        _original = vm.Config.Clone();
        var config = vm.Config;

        BackgroundBox.Text = config.BackgroundColor;
        TitleColorBox.Text = config.TitleColor;
        BorderColorBox.Text = config.BorderColor;
        OpacitySlider.Value = config.BackgroundOpacity;
        FontSizeSlider.Value = config.FontSize;
        RoundedCheck.IsChecked = config.RoundedCorners;
        BorderCheck.IsChecked = config.ShowBorder;
        NamesCheck.IsChecked = config.ShowFileNames;
        SearchBarCheck.IsChecked = config.ShowSearchBar;
        SingleClickCheck.IsChecked = config.SingleClickOpen;
        AutoCollapseCheck.IsChecked = config.AutoCollapseOnMouseLeave;
        ExpandDelayBox.Text = config.ExpandDelayMs.ToString();
        CollapseDelayBox.Text = config.CollapseDelayMs.ToString();

        var loc = LocalizationService.Instance;
        CollapseModeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Collapse_Manual"), Tag = CollapseMode.Manual });
        CollapseModeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Collapse_Click"), Tag = CollapseMode.Click });
        CollapseModeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Collapse_Hover"), Tag = CollapseMode.Hover });
        foreach (ComboBoxItem item in CollapseModeCombo.Items)
        {
            if (Equals(item.Tag, config.CollapseMode)) CollapseModeCombo.SelectedItem = item;
        }
        if (CollapseModeCombo.SelectedItem == null) CollapseModeCombo.SelectedIndex = 1;

        BuildPalette(BackgroundPalette, BackgroundBox);
        BuildPalette(TitleColorPalette, TitleColorBox);
        BuildPalette(BorderColorPalette, BorderColorBox);

        UpdateSliderLabels();
        UpdateAutoCollapseEnabled();

        // Real-time preview: every change to the controls is immediately visible on the pane
        OpacitySlider.ValueChanged += (s, e) => { UpdateSliderLabels(); ApplyLive(); };
        FontSizeSlider.ValueChanged += (s, e) => { UpdateSliderLabels(); ApplyLive(); };
        BackgroundBox.TextChanged += (s, e) => ApplyLive();
        TitleColorBox.TextChanged += (s, e) => ApplyLive();
        BorderColorBox.TextChanged += (s, e) => ApplyLive();
        RoundedCheck.Checked += (s, e) => ApplyLive();
        RoundedCheck.Unchecked += (s, e) => ApplyLive();
        BorderCheck.Checked += (s, e) => ApplyLive();
        BorderCheck.Unchecked += (s, e) => ApplyLive();
        NamesCheck.Checked += (s, e) => ApplyLive();
        NamesCheck.Unchecked += (s, e) => ApplyLive();
        SearchBarCheck.Checked += (s, e) => ApplyLive();
        SearchBarCheck.Unchecked += (s, e) => ApplyLive();
        SingleClickCheck.Checked += (s, e) => ApplyLive();
        SingleClickCheck.Unchecked += (s, e) => ApplyLive();
        AutoCollapseCheck.Checked += (s, e) => ApplyLive();
        AutoCollapseCheck.Unchecked += (s, e) => ApplyLive();
        CollapseModeCombo.SelectionChanged += (s, e) => { UpdateAutoCollapseEnabled(); ApplyLive(); };
    }

    /// <summary>Shows the selected numeric value next to the sliders
    /// (percentage for opacity, points for font size).</summary>
    private void UpdateSliderLabels()
    {
        OpacityValue.Text = $"{OpacitySlider.Value:P0}";
        FontSizeValue.Text = $"{FontSizeSlider.Value:0}";
    }

    /// <summary>"Collapse on mouse leave" only takes effect with the compact
    /// "Mouse hover" mode: with the other modes the checkbox is disabled to
    /// make it clear there is nothing to adjust.</summary>
    private void UpdateAutoCollapseEnabled()
    {
        AutoCollapseCheck.IsEnabled = CollapseModeCombo.SelectedItem is ComboBoxItem { Tag: CollapseMode.Hover };
    }

    /// <summary>Creates the color swatch palette below a color field:
    /// clicking a swatch sets the field to that value and updates the preview.</summary>
    private void BuildPalette(WrapPanel panel, TextBox target)
    {
        foreach (var hex in PaletteColors)
        {
            var swatch = new Border
            {
                Width = 18,
                Height = 18,
                Margin = new Thickness(0, 0, 4, 4),
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(ColorUtils.Parse(hex, Colors.Gray)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = hex
            };
            swatch.MouseLeftButtonDown += (s, e) => target.Text = hex;
            panel.Children.Add(swatch);
        }
    }

    /// <summary>Applies the controls' current values to the pane's
    /// configuration in real time and updates the window (preview).
    /// Saving to disk happens only when confirmed with OK.</summary>
    private void ApplyLive()
    {
        var config = _vm.Config;
        config.BackgroundColor = ColorUtils.ToRgbHex(
            ColorUtils.Parse(BackgroundBox.Text, ColorUtils.Parse(_original.BackgroundColor, Colors.Black)));
        config.TitleColor = ColorUtils.ToHex(
            ColorUtils.Parse(TitleColorBox.Text, ColorUtils.Parse(_original.TitleColor, Colors.Black)));
        config.BorderColor = ColorUtils.ToHex(
            ColorUtils.Parse(BorderColorBox.Text, ColorUtils.Parse(_original.BorderColor, Colors.Black)));
        config.BackgroundOpacity = OpacitySlider.Value;
        config.FontSize = FontSizeSlider.Value;
        config.RoundedCorners = RoundedCheck.IsChecked == true;
        config.ShowBorder = BorderCheck.IsChecked == true;
        config.ShowFileNames = NamesCheck.IsChecked == true;
        config.ShowSearchBar = SearchBarCheck.IsChecked == true;
        // Hiding the bar with an active filter would leave the items invisibly
        // filtered: the search is cleared together with the bar.
        if (!config.ShowSearchBar && !string.IsNullOrEmpty(_vm.SearchText))
            _vm.SearchText = "";
        config.SingleClickOpen = SingleClickCheck.IsChecked == true;
        config.AutoCollapseOnMouseLeave = AutoCollapseCheck.IsChecked == true;
        if (CollapseModeCombo.SelectedItem is ComboBoxItem { Tag: CollapseMode mode })
            config.CollapseMode = mode;

        _window.UpdateAppearance();
        _window.UpdateSearchBarVisibility();
        _vm.RaiseAppearanceChanged();
    }

    private void OkClick(object sender, RoutedEventArgs e)
    {
        ApplyLive();
        var config = _vm.Config;

        if (int.TryParse(ExpandDelayBox.Text, out int expand) && expand >= 0) config.ExpandDelayMs = expand;
        if (int.TryParse(CollapseDelayBox.Text, out int collapse) && collapse >= 0) config.CollapseDelayMs = collapse;

        _vm.NotifyConfigChanged();
        DialogResult = true;
    }

    /// <summary>If the dialog is closed without OK (cancel, Esc, window close),
    /// restores the original configuration values and updates the pane.</summary>
    protected override void OnClosed(EventArgs e)
    {
        if (DialogResult != true)
        {
            _vm.Config.CopyAppearanceFrom(_original);
            _window.UpdateAppearance();
            _window.UpdateSearchBarVisibility();
            _vm.RaiseAppearanceChanged();
        }
        base.OnClosed(e);
    }
}