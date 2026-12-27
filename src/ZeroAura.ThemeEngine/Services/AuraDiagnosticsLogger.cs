using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.ThemeEngine.Services;

public sealed class AuraDiagnosticsLogger
{
    private const int MaxLogFileChars = 2 * 1024 * 1024;
    private const int MaxInMemoryEntries = 200;

    private readonly IFileSystem _fs;
    private readonly string _logPath;
    private readonly object _gate = new();
    private readonly List<string> _entries = new();

    public AuraDiagnosticsLogger(IFileSystem fs, AuraPaths paths)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _logPath = Path.Combine(paths.LogsDir, "zero-aura.log");
    }

    public string LogFilePath => _logPath;

    public void Info(string category, string message) => Write("INFO", category, message);
    public void Warning(string category, string message) => Write("WARN", category, message);
    public void Error(string category, string message) => Write("ERROR", category, message);

    public IReadOnlyList<string> GetSnapshot()
    {
        lock (_gate)
        {
            return _entries.ToList();
        }
    }

    private void Write(string level, string category, string message)
    {
        string line = $"[{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}] [{level}] [{category}] {message}";
        lock (_gate)
        {
            _entries.Add(line);
            if (_entries.Count > MaxInMemoryEntries)
            {
                _entries.RemoveAt(0);
            }

            try
            {
                string existing = _fs.FileExists(_logPath) ? _fs.ReadAllText(_logPath) : string.Empty;
                if (existing.Length > MaxLogFileChars)
                {
                    existing = existing.Substring(existing.Length - (MaxLogFileChars / 2));
                }
                _fs.WriteAllText(_logPath, existing + line + Environment.NewLine);
            }
            catch
            {
                // Logging must never crash theme operations.
            }
        }
    }
}
