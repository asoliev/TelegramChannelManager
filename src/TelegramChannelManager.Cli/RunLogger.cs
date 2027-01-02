using System.Globalization;
using System.Text;

internal enum LogLevel
{
    Debug,
    Information,
    Warning,
    Error,
    Summary
}

internal enum ConsoleVerbosity
{
    Quiet,
    Normal,
    Debug
}

internal sealed class RunLogger : IDisposable
{
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;
    private const int MaxLogFileCount = 100;

    private readonly string _logPath;
    private readonly ConsoleVerbosity _verbosity;
    private readonly object _sync = new();
    private StreamWriter _writer;

    public RunLogger(string logPath, ConsoleVerbosity verbosity)
    {
        _logPath = logPath;
        _verbosity = verbosity;
        RotateIfNeeded();
        PruneOldLogs();
        _writer = OpenWriter();
    }

    public void Debug(string message) => Write(LogLevel.Debug, message);

    public void Information(string message) => Write(LogLevel.Information, message);

    public void Warning(string message) => Write(LogLevel.Warning, message);

    public void Error(string message) => Write(LogLevel.Error, message);

    public void Summary(string message) => Write(LogLevel.Summary, message);

    public void Telegram(int level, string message)
    {
        LogLevel mappedLevel = level switch
        {
            <= 1 => LogLevel.Debug,
            2 => LogLevel.Information,
            3 => LogLevel.Warning,
            _ => LogLevel.Error
        };

        Write(mappedLevel, $"Telegram: {message}");
    }

    public void Dispose()
    {
        lock (_sync)
            _writer.Dispose();
    }

    private void Write(LogLevel level, string message)
    {
        string line = $"{DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)} [{level.ToString().ToUpperInvariant()}] {message}";
        lock (_sync)
        {
            long lineSize = Encoding.UTF8.GetByteCount(line) + Encoding.UTF8.GetByteCount(Environment.NewLine);
            if (_writer.BaseStream.Length + lineSize > MaxFileSizeBytes)
            {
                _writer.Flush();
                _writer.Dispose();
                RotateCurrentLog();
                _writer = OpenWriter();
            }

            _writer.WriteLine(line);

            if (ShouldWriteToConsole(level))
            {
                TextWriter output = level == LogLevel.Error ? Console.Error : Console.Out;
                output.WriteLine(line);
            }
        }
    }

    private bool ShouldWriteToConsole(LogLevel level) => _verbosity switch
    {
        ConsoleVerbosity.Quiet => level == LogLevel.Error,
        ConsoleVerbosity.Normal => level is LogLevel.Warning or LogLevel.Error or LogLevel.Summary,
        ConsoleVerbosity.Debug => true,
        _ => false
    };

    private StreamWriter OpenWriter() => new(new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.Read))
    {
        AutoFlush = true
    };

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logPath) || new FileInfo(_logPath).Length < MaxFileSizeBytes)
            return;

        RotateCurrentLog();
    }

    private void RotateCurrentLog()
    {
        string timestamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
        string archivePath = $"{_logPath}.old.{timestamp}";
        int collisionIndex = 1;
        while (File.Exists(archivePath))
            archivePath = $"{_logPath}.old.{timestamp}.{collisionIndex++}";

        File.Move(_logPath, archivePath);
        PruneOldLogs();
    }

    private void PruneOldLogs()
    {
        string directory = Path.GetDirectoryName(_logPath)!;
        string backupPattern = $"{Path.GetFileName(_logPath)}.old.*";
        FileInfo[] backups = Directory.EnumerateFiles(directory, backupPattern)
            .Select(path => new FileInfo(path))
            .OrderBy(file => file.LastWriteTimeUtc)
            .ThenBy(file => file.Name, StringComparer.Ordinal)
            .ToArray();
        int backupsToRemove = Math.Max(0, backups.Length + 1 - MaxLogFileCount);

        for (int index = 0; index < backupsToRemove; index++)
            backups[index].Delete();
    }
}
