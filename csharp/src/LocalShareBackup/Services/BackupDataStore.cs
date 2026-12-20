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
            .Select(path =>
            {
                try
                {
                    return JsonSerializer.Deserialize<BackupRunCheckpoint>(File.ReadAllText(path), JsonOptions);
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

    public void DeleteCheckpoint(Guid runId)
    {
        var path = Path.Combine(Path.GetDirectoryName(_dataPath)!, "Checkpoints", $"{runId:N}.json");
        if (File.Exists(path))
            File.Delete(path);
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
    string[] ScanErrors);

public sealed class BackupData
{
    public List<BackupJob> Jobs { get; set; } = [];
    public List<BackupRun> Runs { get; set; } = [];
}

