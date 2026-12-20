using Microsoft.Win32;

namespace SuperGrouper.Services;

/// <summary>
/// Avvio automatico all'accesso di Windows, senza privilegi di amministratore:
/// scrive il percorso dell'eseguibile nella chiave di registro
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// </summary>
public static class AutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SuperGrouper";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) != null;
        }
        catch (Exception ex)
        {
            App.Log?.Warn("AutoStart IsEnabled: " + ex.Message);
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return;

            if (enabled)
            {
                string exe = Environment.ProcessPath ??
                    System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                if (key.GetValue(ValueName) != null)
                    key.DeleteValue(ValueName);
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn("AutoStart SetEnabled: " + ex.Message);
            throw;
        }
    }
}