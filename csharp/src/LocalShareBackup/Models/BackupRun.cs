namespace LocalShareBackup.Models;

public sealed record BackupRun(
    Guid Id,
    Guid JobId,
    DateTime StartedAt,
    DateTime? FinishedAt,
    string SnapshotPath,
    BackupRunStatus Status,
    int CopiedFiles,
    int FailedFiles,
    long CopiedBytes,
    string[] Errors,
    string LogPath = "",
    int? TotalFiles = null);

