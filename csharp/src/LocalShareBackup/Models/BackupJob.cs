namespace LocalShareBackup.Models;

public sealed record BackupJob(
    Guid Id,
    string Name,
    string SourcePath,
    string SharePath,
    bool IsEnabled,
    bool ScheduleEnabled,
    TimeOnly? DailyRunTime,
    DateTime? NextRunAt,
    DateTime? LastRunAt,
    BackupRunStatus LastRunStatus);

public enum BackupRunStatus
{
    None,
    Waiting,
    Running,
    Paused,
    Completed,
    CompletedWithErrors,
    Failed,
    Stopped
}

