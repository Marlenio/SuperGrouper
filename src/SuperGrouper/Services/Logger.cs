using System.IO;
using System.Text;

namespace SuperGrouper.Services;

/// <summary>
/// Logger minimale con rotazione automatica (debug.log).
/// Thread-safe, senza dipendenze esterne. Non registra dati personali:
/// solo messaggi diagnostici e stack trace delle eccezioni.
/// </summary>
public sealed class Logger : IDisposable
{
    private readonly object _lock = new();
    private readonly string _filePath;
    private readonly long _maxBytes;
    private readonly int _maxFiles;
    private StreamWriter? _writer;

    public Logger(string filePath, long maxBytes = 1024 * 1024, int maxFiles = 5)
    {
        _filePath = filePath;
        _maxBytes = maxBytes;
        _maxFiles = maxFiles;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            RotateIfNeeded();
            _writer = new StreamWriter(filePath, append: true, new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }
        catch
        {
            // Il log non deve mai far fallire l'applicazione
            _writer = null;
        }
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null)
        => Write("ERROR", ex != null ? message + " :: " + FormatException(ex) : message);

    /// <summary>Formatta un'eccezione includendo a cascata le eventuali
    /// eccezioni interne (spesso è proprio l'interna a indicare la causa reale,
    /// es. l'XamlParseException che nasconde un errore di binding).</summary>
    private static string FormatException(Exception ex)
    {
        var sb = new StringBuilder();
        int depth = 0;
        for (Exception? cur = ex; cur != null && depth < 6; cur = cur.InnerException, depth++)
        {
            if (depth > 0) sb.AppendLine(" ---> (" + new string('-', 3) + ")");
            sb.Append(cur.GetType().FullName).Append(": ").AppendLine(cur.Message);
            if (!string.IsNullOrEmpty(cur.StackTrace)) sb.AppendLine(cur.StackTrace);
        }
        return sb.ToString();
    }

    private void Write(string level, string message)
    {
        try
        {
            lock (_lock)
            {
                RotateIfNeeded();
                _writer?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
            }
        }
        catch
        {
            // Silenzioso: il log è best-effort
        }
    }

    private void RotateIfNeeded()
    {
        if (_writer == null) return;
        try
        {
            if (!File.Exists(_filePath)) return;
            var info = new FileInfo(_filePath);
            if (info.Length < _maxBytes) return;

            _writer.Dispose();
            _writer = null;

            // debug.log -> debug.log.1 -> debug.log.2 ... (rotazione)
            for (int i = _maxFiles - 1; i >= 1; i--)
            {
                var src = $"{_filePath}.{i}";
                var dst = $"{_filePath}.{i + 1}";
                if (File.Exists(src))
                {
                    if (i + 1 >= _maxFiles) File.Delete(src);
                    else File.Move(src, dst, true);
                }
            }
            File.Move(_filePath, $"{_filePath}.1", true);
            _writer = new StreamWriter(_filePath, append: true, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch
        {
            // Best-effort
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}