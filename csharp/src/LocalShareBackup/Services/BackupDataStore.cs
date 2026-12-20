using System.Text.Json;
using System.Text.Json.Serialization;
using LocalShareBackup.Models;

namespace LocalShareBackup.Services;

public sealed class BackupDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _dataPath;
    private readonly object _sync = new();

    public BackupDataStore()
    {
        var appDirectory = Path.Combine(AppContext.BaseDirectory, "Data");
        Directory.CreateDirectory(appDirectory);
        _dataPath = Path.Combine(appDirectory, "backup-data.json");
        var legacyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LocalShareBackup", "backup-data.json");
        if (!File.Exists(_dataPath) && File.Exists(legacyPath))
            File.Copy(legacyPath, _dataPath);
    }

    public BackupData Load()
    {
        lock (_sync)
        {
            if (!File.Exists(_dataPath))
                return new BackupData();

            try
            {
                using var stream = File.OpenRead(_dataPath);
                return JsonSerializer.Deserialize<BackupData>(stream, JsonOptions) ?? new BackupData();
            }
            catch (JsonException)
            {
                var damagedCopy = _dataPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(_dataPath, damagedCopy, overwrite: false);
                return new BackupData();
            }
        }
    }

    public void Save(BackupData data)
    {
        lock (_sync)
        {
            var temporaryPath = _dataPath + ".tmp";
            using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _dataPath, overwrite: true);
        }
    }

    public void SaveCheckpoint(BackupRunCheckpoint checkpoint)
    {
        var checkpointDirectory = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints");
        Directory.CreateDirectory(checkpointDirectory);
        var path = Path.Combine(checkpointDirectory, $"{checkpoint.RunId:N}.json");
        var temporaryPath = path + ".tmp";
        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, checkpoint, JsonOptions);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporaryPath, path, overwrite: true);
    }

    public IReadOnlyList<BackupRunCheckpoint> LoadCheckpoints()
    {
        var checkpointDirectory = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints");
        if (!Directory.Exists(checkpointDirectory))
            return [];
        return Directory.EnumerateFiles(checkpointDirectory, "*.json")
            .Where(path => !path.EndsWith(".progress.json", StringComparison.OrdinalIgnoreCase))
            .Select(path =>
            {
                try
                {
                    var checkpoint = JsonSerializer.Deserialize<BackupRunCheckpoint>(File.ReadAllText(path), JsonOptions);
                    if (checkpoint is null)
                        return null;
                    var progressPath = Path.Combine(checkpointDirectory, $"{checkpoint.RunId:N}.progress.json");
                    if (!File.Exists(progressPath))
                        return checkpoint;
                    var progress = JsonSerializer.Deserialize<BackupRunProgress>(File.ReadAllText(progressPath), JsonOptions);
                    return progress is null ? checkpoint : checkpoint with
                    {
                        CopiedFiles = progress.CopiedFiles,
                        FailedFiles = progress.FailedFiles,
                        CopiedBytes = progress.CopiedBytes
                    };
                }
                catch (JsonException)
                {
                    return null;
                }
            })
            .Where(checkpoint => checkpoint is not null)
            .Cast<BackupRunCheckpoint>()
            .OrderBy(checkpoint => checkpoint.StartedAt)
            .ToArray();
    }

    public void SaveCheckpointProgress(Guid runId, int copiedFiles, int failedFiles, long copiedBytes)
    {
        var checkpointDirectory = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints");
        Directory.CreateDirectory(checkpointDirectory);
        var path = Path.Combine(checkpointDirectory, $"{runId:N}.progress.json");
        var temporaryPath = path + ".tmp";
        var progress = new BackupRunProgress(copiedFiles, failedFiles, copiedBytes);
        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, progress, JsonOptions);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporaryPath, path, overwrite: true);
    }

    public void DeleteCheckpoint(Guid runId)
    {
        var path = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints", $"{runId:N}.json");
        if (File.Exists(path))
            File.Delete(path);
        var progressPath = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints", $"{runId:N}.progress.json");
        if (File.Exists(progressPath))
            File.Delete(progressPath);
    }
}

public sealed record BackupRunCheckpoint(
    Guid RunId,
    Guid JobId,
    DateTime StartedAt,
    string SnapshotPath,
    string SourcePath,
    string[] Directories,
    string[] Files,
    long TotalBytes,
    string[] ScanErrors,
    int CopiedFiles = 0,
    int FailedFiles = 0,
    long CopiedBytes = 0)
{
    public bool HasBackupFolder() => !string.IsNullOrWhiteSpace(SnapshotPath) &&
        Directory.Exists(FileSystemBackupRunner.ToIoPath(SnapshotPath));
}

public sealed record BackupRunProgress(int CopiedFiles, int FailedFiles, long CopiedBytes);

public sealed class BackupData
{
    public List<BackupJob> Jobs { get; set; } = [];
    public List<BackupRun> Runs { get; set; } = [];
}

