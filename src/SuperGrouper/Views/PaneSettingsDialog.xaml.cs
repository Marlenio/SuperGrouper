using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// Personalizzazione per singolo riquadro: colori (con palette cliccabile),
/// opacità in anteprima in tempo reale, angoli, bordo, nomi, dimensione
/// caratteri e comportamento di compressione.
/// Le modifiche sono anticipate sul riquadro mentre si modifica il dialogo e
/// vengono salvate solo alla conferma con OK; annullando, i valori originali
/// vengono ripristinati.
/// </summary>
public partial class PaneSettingsDialog : Window
{
    private readonly PaneViewModelBase _vm;
    private readonly PaneWindow _window;
    private readonly PaneConfig _original;

    /// <summary>Campioni colore mostrati nella palette sotto ogni campo colore.</summary>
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

        // Anteprima in tempo reale: ogni modifica ai controlli è subito visibile sul riquadro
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
        AutoCollapseCheck.Checked += (s, e) => ApplyLive();
        AutoCollapseCheck.Unchecked += (s, e) => ApplyLive();
        CollapseModeCombo.SelectionChanged += (s, e) => { UpdateAutoCollapseEnabled(); ApplyLive(); };
    }

    /// <summary>Mostra accanto agli slider il valore numerico selezionato
    /// (percentuale per l'opacità, punti per la dimensione caratteri).</summary>
    private void UpdateSliderLabels()
    {
        OpacityValue.Text = $"{OpacitySlider.Value:P0}";
        FontSizeValue.Text = $"{FontSizeSlider.Value:0}";
    }

    /// <summary>«Comprimi all'uscita del mouse» ha effetto solo con la modalità
    /// compatta «Passaggio del mouse»: con le altre modalità il checkbox viene
    /// disabilitato per rendere chiaro che non c'è nulla da regolare.</summary>
    private void UpdateAutoCollapseEnabled()
    {
        AutoCollapseCheck.IsEnabled = CollapseModeCombo.SelectedItem is ComboBoxItem { Tag: CollapseMode.Hover };
    }

    /// <summary>Crea la palette di campioni colore sotto un campo colore:
    /// cliccando un campione il campo assume quel valore e l'anteprima si aggiorna.</summary>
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

    /// <summary>Applica in tempo reale i valori correnti dei controlli alla
    /// configurazione del riquadro e aggiorna la finestra (anteprima).
    /// Il salvataggio su disco avviene solo alla conferma con OK.</summary>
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
        config.AutoCollapseOnMouseLeave = AutoCollapseCheck.IsChecked == true;
        if (CollapseModeCombo.SelectedItem is ComboBoxItem { Tag: CollapseMode mode })
            config.CollapseMode = mode;

        _window.UpdateAppearance();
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

    /// <summary>Se il dialogo viene chiuso senza OK (annulla, Esc, chiusura finestra),
    /// ripristina i valori di configurazione originali e aggiorna il riquadro.</summary>
    protected override void OnClosed(EventArgs e)
    {
        if (DialogResult != true)
        {
            _vm.Config.CopyAppearanceFrom(_original);
            _window.UpdateAppearance();
            _vm.RaiseAppearanceChanged();
        }
        base.OnClosed(e);
    }
}