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
        var appDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LocalShareBackup");
        Directory.CreateDirectory(appDirectory);
        _dataPath = Path.Combine(appDirectory, "backup-data.json");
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
}

public sealed class BackupData
{
    public List<BackupJob> Jobs { get; set; } = [];
    public List<BackupRun> Runs { get; set; } = [];
}

