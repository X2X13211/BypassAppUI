using AntigravityBypassUI.Core.Abstractions;

namespace AntigravityBypassUI.Core.Diagnostics;

public sealed class FileAppLogger : IAppLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private readonly string _logFilePath;
    private readonly object _sync = new();

    public string LogFilePath => _logFilePath;

    public FileAppLogger(string? logDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AntigravityBypassUI",
                "AntigravityBypassUI",
                "Data",
                "logs")
            : logDirectory!;

        _logFilePath = Path.Combine(root, "app.log");
    }

    public void Info(string source, string message) => WriteEntry("INFO", source, message, null);

    public void Warn(string source, string message) => WriteEntry("WARN", source, message, null);

    public void Error(string source, string message, Exception? exception = null) =>
        WriteEntry("ERROR", source, message, exception);

    private void WriteEntry(string level, string source, string message, Exception? exception)
    {
        try
        {
            lock (_sync)
            {
                var dir = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                RotateIfNeeded();

                var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                var line = exception is null
                    ? $"[{timestamp}] [{level}] [{source}] {message}{Environment.NewLine}"
                    : $"[{timestamp}] [{level}] [{source}] {message} | {exception}{Environment.NewLine}";

                File.AppendAllText(_logFilePath, line);
            }
        }
        catch
        {
            // Logging must never throw and destabilize the application.
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath))
            return;

        var info = new FileInfo(_logFilePath);
        if (info.Length < MaxLogBytes)
            return;

        var backupPath = _logFilePath + ".old";
        if (File.Exists(backupPath))
            File.Delete(backupPath);

        File.Move(_logFilePath, backupPath);
    }
}
