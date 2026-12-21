using Microsoft.Win32;
using SuperGrouper.Models;

namespace SuperGrouper.Services;

/// <summary>
/// Light/dark/auto theme.
/// The "Auto" mode follows the Windows setting
/// (HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme).
/// </summary>
public static class ThemeService
{
    /// <summary>true if the effective theme (after resolving Auto) is dark.</summary>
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
        return false; // default: light
    }
}