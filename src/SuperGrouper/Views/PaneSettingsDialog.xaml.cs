using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// Personalizzazione per singolo riquadro: colori, opacità, angoli,
/// bordo, nomi, dimensione caratteri e comportamento di compressione.
/// Le modifiche vengono applicate alla configurazione del riquadro.
/// </summary>
public partial class PaneSettingsDialog : Window
{
    private readonly PaneViewModelBase _vm;

    public PaneSettingsDialog(PaneViewModelBase vm)
    {
        InitializeComponent();
        _vm = vm;
        var config = vm.Config;

        BackgroundBox.Text = config.BackgroundColor;
        TitleColorBox.Text = config.TitleColor;
        BorderColorBox.Text = config.BorderColor;
        OpacitySlider.Value = config.BackgroundOpacity;
        FontSizeSlider.Value = config.FontSize;
        RoundedCheck.IsChecked = config.RoundedCorners;
        BorderCheck.IsChecked = config.ShowBorder;
        NamesCheck.IsChecked = config.ShowFileNames;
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
    }

    private void OkClick(object sender, RoutedEventArgs e)
    {
        var config = _vm.Config;

        string bg = NormalizeColor(BackgroundBox.Text, config.BackgroundColor);
        // Applica l'opacità scelta al canale alfa del colore di sfondo
        byte alpha = (byte)Math.Round((double)(OpacitySlider.Value * 255));
        bg = "#" + alpha.ToString("X2") + bg.Substring(7, 6);

        config.BackgroundColor = bg;
        config.TitleColor = NormalizeColor(TitleColorBox.Text, config.TitleColor);
        config.BorderColor = NormalizeColor(BorderColorBox.Text, config.BorderColor);
        config.BackgroundOpacity = (float)OpacitySlider.Value;
        config.FontSize = (int)FontSizeSlider.Value;
        config.RoundedCorners = RoundedCheck.IsChecked == true;
        config.ShowBorder = BorderCheck.IsChecked == true;
        config.ShowFileNames = NamesCheck.IsChecked == true;
        config.AutoCollapseOnMouseLeave = AutoCollapseCheck.IsChecked == true;

        if (int.TryParse(ExpandDelayBox.Text, out int expand) && expand >= 0) config.ExpandDelayMs = expand;
        if (int.TryParse(CollapseDelayBox.Text, out int collapse) && collapse >= 0) config.CollapseDelayMs = collapse;

        if (CollapseModeCombo.SelectedItem is ComboBoxItem { Tag: CollapseMode mode })
            config.CollapseMode = mode;

        _vm.NotifyConfigChanged();
        DialogResult = true;
    }

    /// <summary>Accetta "#RGB", "#RRGGBB", "#AARRGGBB"; in caso non valido mantiene il valore precedente.</summary>
    private static string NormalizeColor(string input, string fallback)
    {
        if (string.IsNullOrWhiteSpace(input)) return fallback;
        input = input.Trim();
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(input);
            return color.ToString(); // #AARRGGBB canonico
        }
        catch
        {
            return fallback;
        }
    }
}