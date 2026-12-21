using System.IO;
using System.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Cross-instance signal: when a second launch attempt detects
/// that SuperGrouper is already running, it sets a named event;
/// the running instance catches it and brings the panes to the foreground.
/// </summary>
public static class SingleInstanceSignal
{
    private const string SignalName = @"Global\SuperGrouper.ShowSignal";

    /// <summary>To be called from the already-running instance (background thread).</summary>
    public static void WaitForSignal(Action onSignal)
    {
        Thread thread = new(() =>
        {
            try
            {
                using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
                while (true)
                {
                    signal.WaitOne();
                    try
                    {
                        onSignal();
                    }
                    catch (Exception ex)
                    {
                        // Un errore del callback non deve uccidere il listener:
                        // il prossimo segnale deve comunque essere ricevuto.
                        App.Log?.Warn("Gestore segnale: " + ex.Message);
                    }
                }
            }
            catch (ObjectDisposedException) { /* application shutdown */ }
            catch (Exception ex)
            {
                App.Log?.Warn("WaitForSignal: " + ex.Message);
            }
        })
        {
            IsBackground = true,
            Name = "SuperGrouper.SignalListener"
        };
        thread.Start();
    }

    /// <summary>To be called from an instance that detects another active instance.</summary>
    public static void SignalExistingInstance()
    {
        try
        {
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
            signal.Set();
        }
        catch (Exception ex)
        {
            // Not critical: at worst the panes are not brought to the foreground
            try { File.AppendAllText(Path.Combine(ConfigService.DataDirectory, "debug.log"), "SignalExistingInstance: " + ex.Message + Environment.NewLine); } catch { }
        }
    }
}