using System.Text;

namespace LocalShareBackup.Services;

public sealed class BackupRunLogger : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _sync = new();

    public string FilePath { get; }

    public BackupRunLogger(Guid jobId, DateTime startedAt)
    {
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LocalShareBackup", "Logs");
        Directory.CreateDirectory(logDirectory);
        FilePath = Path.Combine(logDirectory, $"{jobId:N}_{startedAt:yyyyMMdd_HHmmss}.log");
        _writer = new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
    }

    public void Write(string level, string message)
    {
        lock (_sync)
            _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t{level}\t{message}");
    }

    public void Dispose() => _writer.Dispose();
}

