using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace SuperGrouper.Services;

/// <summary>
/// Global keyboard shortcuts (RegisterHotKey).
/// The default combinations (Ctrl+Alt+G and Ctrl+Alt+F) do not
/// overlap with Windows' native ones. If a combination is already
/// in use by another application, registration fails and the user
/// is notified: they can change it from the settings.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int IdToggle = 1;
    private const int IdFront = 2;

    private HwndSource? _source;
    private bool _toggleRegistered;
    private bool _frontRegistered;

    /// <summary>Raised when the "show/hide" shortcut is pressed.</summary>
    public event Action? TogglePressed;

    /// <summary>Raised when the "bring to front" shortcut is pressed.</summary>
    public event Action? FrontPressed;

    /// <summary>Raised if a combination cannot be registered (conflict).</summary>
    public event Action<string>? RegistrationFailed;

    /// <summary>
    /// Registers the shortcuts on a dedicated (hidden) message window.
    /// Returns false if at least one registration fails (conflict).
    /// </summary>
    public bool Register(string toggleCombo, string frontCombo)
    {
        _source?.Dispose();
        _source = null;
        _toggleRegistered = false;
        _frontRegistered = false;

        if (!TryParseCombo(toggleCombo, out uint toggleModifiers, out uint toggleKey) ||
            !TryParseCombo(frontCombo, out uint frontModifiers, out uint frontKey))
        {
            RegistrationFailed?.Invoke(toggleCombo);
            return false;
        }
        if (toggleModifiers == frontModifiers && toggleKey == frontKey)
        {
            RegistrationFailed?.Invoke(toggleCombo);
            return false;
        }

        try
        {
            var parameters = new HwndSourceParameters("SuperGrouper.HotkeyHost")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0,
                ExtendedWindowStyle = ShellInterop.WS_EX_TOOLWINDOW
            };
            _source = new HwndSource(parameters);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Hotkey window creation failed: " + ex.Message);
            return false;
        }
        if (_source == null) return false;

        _source.AddHook(WndProc);

        bool okToggle = TryRegister(IdToggle, toggleCombo);
        bool okFront = okToggle && TryRegister(IdFront, frontCombo);
        if (!okToggle || !okFront)
        {
            // Do not leave one shortcut active when registration is partial.
            if (_toggleRegistered && _source != null)
                ShellInterop.UnregisterHotKey(_source.Handle, IdToggle);
            if (_frontRegistered && _source != null)
                ShellInterop.UnregisterHotKey(_source.Handle, IdFront);
            _toggleRegistered = false;
            _frontRegistered = false;
            _source?.Dispose();
            _source = null;
            return false;
        }
        return true;
    }

    private bool TryRegister(int id, string combo)
    {
        if (!TryParseCombo(combo, out uint modifiers, out uint vk))
        {
            RegistrationFailed?.Invoke(combo + " (invalid format)");
            return false;
        }

        if (ShellInterop.RegisterHotKey(_source!.Handle, id, modifiers | ShellInterop.MOD_NOREPEAT, vk))
        {
            if (id == IdToggle) _toggleRegistered = true; else _frontRegistered = true;
            return true;
        }

        int error = Marshal.GetLastWin32Error();
        App.Log?.Warn($"Hotkey '{combo}' registration failed (Win32 error {error}): probably already in use.");
        RegistrationFailed?.Invoke(combo);
        return false;
    }

    /// <summary>Converts "Ctrl+Alt+G" into modifiers + virtual key.</summary>
    public static bool TryParseCombo(string combo, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        try
        {
            var parts = combo.Split('+');
            if (parts.Length < 2) return false;

            foreach (var raw in parts.Take(parts.Length - 1))
            {
                var p = raw.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase))
                    modifiers |= ShellInterop.MOD_CONTROL;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    modifiers |= ShellInterop.MOD_ALT;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    modifiers |= ShellInterop.MOD_SHIFT;
                else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase) || p.Equals("Meta", StringComparison.OrdinalIgnoreCase))
                    modifiers |= ShellInterop.MOD_WIN;
                else return false;
            }

            string key = parts[^1].Trim();
            if (key.Length == 1)
            {
                char c = char.ToUpperInvariant(key[0]);
                if (c >= 'A' && c <= 'Z') { vk = c; return true; }
                if (c >= '0' && c <= '9') { vk = c; return true; }
                return false;
            }

            // F-keys and other common keys
            vk = key.ToUpperInvariant() switch
            {
                "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73,
                "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77,
                "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A, "F12" => 0x7B,
                "SPACE" => 0x20, "TAB" => 0x09,
                _ => 0
            };
            return vk != 0;
        }
        catch
        {
            return false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == IdToggle) { TogglePressed?.Invoke(); handled = true; }
            else if (id == IdFront) { FrontPressed?.Invoke(); handled = true; }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        try
        {
            if (_source != null)
            {
                if (_toggleRegistered) ShellInterop.UnregisterHotKey(_source.Handle, IdToggle);
                if (_frontRegistered) ShellInterop.UnregisterHotKey(_source.Handle, IdFront);
                _source.RemoveHook(WndProc);
                // Without Dispose the hidden window (HWND) of the HwndSource
                // leaks: the service is recreated at every settings save.
                _source.Dispose();
                _source = null;
            }
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Dispose HotkeyService: " + ex.Message);
        }
    }
}