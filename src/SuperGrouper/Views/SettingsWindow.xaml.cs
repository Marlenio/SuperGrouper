using System.Windows;
using System.Windows.Controls;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// Finestra delle impostazioni generali. La sua chiusura NON termina
/// l'applicazione (l'icona resta nell'area di notifica).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly MainViewModel _main;

    public SettingsWindow(MainViewModel main)
    {
        InitializeComponent();
        _main = main;
        var settings = main.Settings;
        var loc = LocalizationService.Instance;

        // Lingua
        LanguageCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Language_System"), Tag = "system" });
        LanguageCombo.Items.Add(new ComboBoxItem { Content = "Italiano", Tag = "it" });
        LanguageCombo.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        SelectByTag(LanguageCombo, settings.Language);

        // Tema
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Auto"), Tag = Models.ThemeMode.Auto });
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Light"), Tag = Models.ThemeMode.Light });
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Dark"), Tag = Models.ThemeMode.Dark });
        SelectByTag(ThemeCombo, settings.Theme);

        RefreshBox.Text = settings.DirectoryRefreshSeconds.ToString();
        SnapGridBox.Text = settings.SnapGridSize.ToString();
        SnapCheck.IsChecked = settings.SnapEnabled;
        AutoStartCheck.IsChecked = AutoStartService.IsEnabled();
        HotkeyToggleBox.Text = settings.HotkeyToggleVisibility;
        HotkeyFrontBox.Text = settings.HotkeyBringToFront;
    }

    private static void SelectByTag(ComboBox combo, object tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (Equals(item.Tag, tag)) { combo.SelectedItem = item; return; }
        }
        combo.SelectedIndex = 0;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        var settings = new SettingsConfig
        {
            Version = 1,
            Language = (string)((ComboBoxItem)LanguageCombo.SelectedItem).Tag,
            Theme = (Models.ThemeMode)((ComboBoxItem)ThemeCombo.SelectedItem).Tag,
            SnapEnabled = SnapCheck.IsChecked == true,
            SnapGridSize = ParseInt(SnapGridBox.Text, 20, 4, 200),
            DirectoryRefreshSeconds = ParseInt(RefreshBox.Text, 60, 0, 86400),
            HotkeyToggleVisibility = HotkeyToggleBox.Text.Trim(),
            HotkeyBringToFront = HotkeyFrontBox.Text.Trim(),
            AutoStart = AutoStartCheck.IsChecked == true,
            MaxLogFiles = _main.Settings.MaxLogFiles
        };

        // Validazione combinazioni: se non valide, avvisa e non salvare
        if (!HotkeyService.TryParseCombo(settings.HotkeyToggleVisibility, out _, out _))
        {
            MessageBox.Show(this, loc.Get("Settings_HotkeyInvalid"), loc.Get("Dialog_Error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!HotkeyService.TryParseCombo(settings.HotkeyBringToFront, out _, out _))
        {
            MessageBox.Show(this, loc.Get("Settings_HotkeyInvalid"), loc.Get("Dialog_Error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            AutoStartService.SetEnabled(settings.AutoStart);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Avvio automatico non configurato: " + ex.Message);
        }

        _main.UpdateSettings(settings);
        Close();
    }

    /// <summary>Il pulsante «Chiudi» chiude la finestra. La finestra è mostrata
    /// con Show() (non modale): IsCancel da solo funziona solo con ShowDialog,
    /// quindi serve un gestore esplicito.</summary>
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private static int ParseInt(string text, int fallback, int min, int max)
    {
        if (int.TryParse(text, out int value))
            return Math.Clamp(value, min, max);
        return fallback;
    }
}