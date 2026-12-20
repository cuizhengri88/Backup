using LocalShareBackup.Models;
using LocalShareBackup.Services;
using System.Text;

namespace LocalShareBackup;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        RegisterCrashHandlers();
        WriteDiagnostic("INFO", $"시작: OS={Environment.OSVersion.Version}, 64-bit={Environment.Is64BitOperatingSystem}, 실행={Environment.ProcessPath}");

        try
        {
            if (args.Length == 2 && args[0] == "--run-job")
            {
                RunScheduledJob(args[1]);
                return;
            }

            if (args.Length == 1 && args[0] == "--remove-scheduled-tasks")
            {
                RemoveScheduledTasks();
                return;
            }

            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
            WriteDiagnostic("INFO", "앱이 정상적으로 종료되었습니다.");
        }
        catch (Exception exception)
        {
            WriteDiagnostic("FATAL", exception.ToString());
            if (args.Length == 2 && args[0] == "--run-job")
                return;
            MessageBox.Show(
                $"프로그램을 시작하거나 실행하는 중 오류가 발생했습니다.\n\n{exception.Message}\n\n상세 내용은 다음 로그에서 확인할 수 있습니다.\n{GetDiagnosticPath()}",
                "로컬 백업 오류",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static void RegisterCrashHandlers()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, eventArgs) =>
        {
            WriteDiagnostic("UI-ERROR", eventArgs.Exception.ToString());
            MessageBox.Show(
                $"화면을 처리하는 중 오류가 발생했습니다.\n\n{eventArgs.Exception.Message}\n\n상세 내용: {GetDiagnosticPath()}",
                "로컬 백업 오류",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            WriteDiagnostic("UNHANDLED", eventArgs.ExceptionObject?.ToString() ?? "알 수 없는 오류");
        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            WriteDiagnostic("TASK-ERROR", eventArgs.Exception.ToString());
            eventArgs.SetObserved();
        };
    }

    private static string GetDiagnosticPath()
    {
        var now = DateTime.Now;
        var directory = Path.Combine(AppContext.BaseDirectory, "Logs", now.ToString("yyyy"), now.ToString("MM"));
        return Path.Combine(directory, $"application-{now:yyyy-MM-dd}.log");
    }

    private static void WriteDiagnostic(string level, string message)
    {
        try
        {
            var path = GetDiagnosticPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t{level}\t{message}{Environment.NewLine}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // Startup diagnostics must not prevent the app from opening.
        }
    }

    private static void RunScheduledJob(string jobIdText)
    {
        if (!Guid.TryParse(jobIdText, out var jobId))
            return;

        var store = new BackupDataStore();
        var data = store.Load();
        var index = data.Jobs.FindIndex(job => job.Id == jobId && job.ScheduleEnabled);
        if (index < 0)
            return;

        var job = data.Jobs[index];
        var runner = new FileSystemBackupRunner();
        var startedAt = DateTime.Now;
        var checkpoint = new BackupRunCheckpoint(
            Guid.NewGuid(), job.Id, startedAt, string.Empty, job.SourcePath,
            [], [], 0, []);
        store.SaveCheckpoint(checkpoint);
        data.Runs.Add(new BackupRun(
            checkpoint.RunId, job.Id, startedAt, null, string.Empty,
            BackupRunStatus.Running, 0, 0, 0, []));
        store.Save(data);
        var run = runner.RunAsync(
            job, new BackupRunControl(), progress: null, resumeCheckpoint: checkpoint).GetAwaiter().GetResult();
        var existingRunIndex = data.Runs.FindIndex(item => item.Id == run.Id);
        if (existingRunIndex < 0)
            data.Runs.Add(run);
        else
            data.Runs[existingRunIndex] = run;
        data.Jobs[index] = job with
        {
            LastRunAt = run.StartedAt,
            LastRunStatus = run.Status,
            NextRunAt = GetNextDailyRun(job.DailyRunTime, DateTime.Now)
        };
        store.Save(data);
    }

    private static void RemoveScheduledTasks()
    {
        try
        {
            var store = new BackupDataStore();
            var scheduler = new WindowsTaskScheduler();
            foreach (var job in store.Load().Jobs)
                scheduler.Remove(job.Id);
            WriteDiagnostic("INFO", "프로그램 제거를 위해 예약 작업을 삭제했습니다.");
        }
        catch (Exception exception)
        {
            WriteDiagnostic("UNINSTALL-ERROR", exception.ToString());
        }
    }

    private static DateTime? GetNextDailyRun(TimeOnly? time, DateTime now)
    {
        if (time is null)
            return null;
        var next = now.Date.Add(time.Value.ToTimeSpan());
        return next > now ? next : next.AddDays(1);
    }
}

