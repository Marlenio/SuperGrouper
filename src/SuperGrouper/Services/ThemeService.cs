using Microsoft.Win32;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Tema chiaro/scuro/auto.
/// La modalità "Auto" segue l'impostazione di Windows
/// (HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme).
/// </summary>
public static class ThemeService
{
    /// <summary>true se il tema effettivo (dopo risoluzione di Auto) è scuro.</summary>
    public static bool IsDarkEffective(ThemeMode mode)
    {
        return mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => IsWindowsDark()
        };
    }

    private static bool IsWindowsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            if (value is int i) return i == 0;
        }
        catch { }
        return false; // predefinito: chiaro
    }
}