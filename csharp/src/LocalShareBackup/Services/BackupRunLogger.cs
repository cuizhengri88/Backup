using System.Text;

namespace LocalShareBackup.Services;

public sealed class BackupRunLogger : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _sync = new();

    public string FilePath { get; }

    public BackupRunLogger(Guid jobId, DateTime startedAt)
    {
        var logDirectory = Path.Combine(AppContext.BaseDirectory, "Logs", startedAt.ToString("yyyy"), startedAt.ToString("MM"));
        Directory.CreateDirectory(logDirectory);
        FilePath = Path.Combine(logDirectory, $"backup-{startedAt:yyyy-MM-dd}.log");
        _writer = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
        Write("INFO", $"실행 ID: {jobId:N}");
    }

    public void Write(string level, string message)
    {
        lock (_sync)
            _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t{level}\t{message}");
    }

    public void Dispose() => _writer.Dispose();
}

