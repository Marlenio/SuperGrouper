using System.IO;
using System.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Segnale tra istanze: quando un secondo tentativo di avvio rileva
/// che SuperGrouper è già in esecuzione, attiva un evento nominato;
/// l'istanza in esecuzione lo intercetta e porta i riquadri in primo piano.
/// </summary>
public static class SingleInstanceSignal
{
    private const string SignalName = @"Global\SuperGrouper.ShowSignal";

    /// <summary>Da chiamare nell'istanza già in esecuzione (thread di background).</summary>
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
                    onSignal();
                }
            }
            catch (ObjectDisposedException) { /* chiusura applicativa */ }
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

    /// <summary>Da chiamare da un'istanza che rileva un'altra istanza attiva.</summary>
    public static void SignalExistingInstance()
    {
        try
        {
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
            signal.Set();
        }
        catch (Exception ex)
        {
            // Non critico: al massimo i riquadri non vengono portati in primo piano
            try { File.AppendAllText(Path.Combine(ConfigService.DataDirectory, "debug.log"), "SignalExistingInstance: " + ex.Message + Environment.NewLine); } catch { }
        }
    }
}