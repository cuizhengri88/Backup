using LocalShareBackup.Models;

namespace LocalShareBackup.Services;

public interface IBackupRunner
{
    Task<BackupRun> RunAsync(
        BackupJob job,
        BackupRunControl control,
        IProgress<BackupProgress>? progress,
        CancellationToken cancellationToken = default,
        BackupRunCheckpoint? resumeCheckpoint = null);
}

public sealed record BackupProgress(
    string CurrentFile,
    int CompletedFiles,
    int? TotalFiles,
    int FailedFiles,
    long CopiedBytes,
    string Message,
    long TotalBytes = 0,
    long CurrentFileBytes = 0,
    string? LogEntry = null);

public sealed class BackupRunControl
{
    private readonly ManualResetEventSlim _resumeEvent = new(true);
    private readonly CancellationTokenSource _cancellation = new();

    public CancellationToken CancellationToken => _cancellation.Token;
    public bool IsPaused => !_resumeEvent.IsSet;

    public void Pause() => _resumeEvent.Reset();
    public void Resume() => _resumeEvent.Set();
    public void Stop() => _cancellation.Cancel();

    public void WaitIfPaused(CancellationToken cancellationToken)
    {
        WaitHandle.WaitAny([_resumeEvent.WaitHandle, cancellationToken.WaitHandle]);
        cancellationToken.ThrowIfCancellationRequested();
    }
}

