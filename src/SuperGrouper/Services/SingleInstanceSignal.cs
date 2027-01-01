using System.Threading;

namespace SuperGrouper.Services;

/// <summary>
/// Cross-instance signal: when a second launch attempt detects
/// that SuperGrouper is already running, it sets a named event;
/// the running instance catches it and brings the panes to the foreground.
/// </summary>
public static class SingleInstanceSignal
{
    // Local (session) namespace: creating objects in the Global namespace requires
    // SeCreateGlobalPrivilege, which a standard user does not have, and the
    // instance guard is per user anyway.
    private const string SignalName = @"Local\SuperGrouper.ShowSignal";

    /// <summary>To be called from the already-running instance (background thread).</summary>
    public static void WaitForSignal(Action onSignal)
    {
        try
        {
            // Create the handle before starting the thread: a second instance
            // can signal immediately after detecting the mutex, without a race
            // with listener initialization.
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
            Thread thread = new(() =>
            {
                using (signal)
                {
                    while (true)
                    {
                        signal.WaitOne();
                        try
                        {
                            onSignal();
                        }
                        catch (Exception ex)
                        {
                            // A callback error must not kill the listener:
                            // the next signal must still be received.
                            App.Log?.Warn("Signal callback failed: " + ex.Message);
                        }
                    }
                }
            })
            {
                IsBackground = true,
                Name = "SuperGrouper.SignalListener"
            };
            thread.Start();
        }
        catch (Exception ex)
        {
            App.Log?.Warn("WaitForSignal: " + ex.Message);
        }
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
            // Not critical: at worst the panes are not brought to the foreground.
            App.Log?.Warn("SignalExistingInstance: " + ex.Message);
        }
    }
}
