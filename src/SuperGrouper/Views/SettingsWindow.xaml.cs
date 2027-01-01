using System.Windows;
using System.Windows.Controls;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;

namespace SuperGrouper.Views;

/// <summary>
/// General settings window. Closing it does NOT terminate
/// the application (the icon stays in the notification area).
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

        // Language
        LanguageCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Language_System"), Tag = "system" });
        LanguageCombo.Items.Add(new ComboBoxItem { Content = "Italiano", Tag = "it" });
        LanguageCombo.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        SelectByTag(LanguageCombo, settings.Language);

        // Theme
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Auto"), Tag = Models.ThemeMode.Auto });
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Light"), Tag = Models.ThemeMode.Light });
        ThemeCombo.Items.Add(new ComboBoxItem { Content = loc.Get("Settings_Theme_Dark"), Tag = Models.ThemeMode.Dark });
        SelectByTag(ThemeCombo, settings.Theme);

        RefreshBox.Text = settings.DirectoryRefreshSeconds.ToString();
        SnapGridBox.Text = settings.SnapGridSize.ToString();
        SnapCheck.IsChecked = settings.SnapEnabled;
        // Initialized from the stored setting, not from the registry: otherwise a
        // manual registry edit silently overrides the configuration file, and the
        // two can end up disagreeing.
        AutoStartCheck.IsChecked = settings.AutoStart;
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

        // Numeric fields: an invalid value is reported, never silently replaced
        // with a default while the window closes as if the save succeeded.
        if (!TryParseInt(SnapGridBox.Text, out int snapGrid, 4, 200, loc.Get("Settings_SnapGrid"))) return;
        if (!TryParseInt(RefreshBox.Text, out int refreshSeconds, 0, 86400, loc.Get("Settings_RefreshInterval"))) return;

        var settings = new SettingsConfig
        {
            Version = 1,
            Language = (string)((ComboBoxItem)LanguageCombo.SelectedItem).Tag,
            Theme = (Models.ThemeMode)((ComboBoxItem)ThemeCombo.SelectedItem).Tag,
            SnapEnabled = SnapCheck.IsChecked == true,
            SnapGridSize = snapGrid,
            DirectoryRefreshSeconds = refreshSeconds,
            HotkeyToggleVisibility = HotkeyToggleBox.Text.Trim(),
            HotkeyBringToFront = HotkeyFrontBox.Text.Trim(),
            AutoStart = AutoStartCheck.IsChecked == true,
            MaxLogFiles = _main.Settings.MaxLogFiles
        };

        // Combination validation: if invalid, warn and don't save
        if (!HotkeyService.TryParseCombo(settings.HotkeyToggleVisibility, out _, out _) ||
            !HotkeyService.TryParseCombo(settings.HotkeyBringToFront, out _, out _))
        {
            MessageBox.Show(this, loc.Get("Settings_HotkeyInvalid"), loc.Get("Dialog_Error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // The settings (and the hotkeys) are committed first: the registry is
        // touched only once the configuration is really accepted, otherwise a
        // rejected save would leave the auto-start key out of sync with
        // settings.json.
        if (!_main.UpdateSettings(settings)) return;

        try
        {
            AutoStartService.SetEnabled(settings.AutoStart);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Auto-start not configured: " + ex.Message);
            MessageBox.Show(this, ex.Message, loc.Get("Dialog_Error"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        Close();
    }

    /// <summary>The «Close» button closes the window. The window is shown
    /// with Show() (non-modal): IsCancel alone only works with ShowDialog,
    /// so an explicit handler is needed.</summary>
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private bool TryParseInt(string text, out int value, int min, int max, string fieldName)
    {
        bool ok = int.TryParse(text?.Trim(), System.Globalization.NumberStyles.Integer,
                                   System.Globalization.CultureInfo.InvariantCulture, out int parsed)
                  && parsed >= min && parsed <= max;
        value = ok ? parsed : min;
        if (!ok)
        {
            MessageBox.Show(this,
                string.Format(LocalizationService.Instance.Get("Settings_NumberInvalid"), fieldName, min, max),
                LocalizationService.Instance.Get("Dialog_Error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        return ok;
    }
}