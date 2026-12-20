using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LocalShareBackup.Models;

namespace LocalShareBackup.Services;

public sealed class WindowsTaskScheduler
{
    public void Sync(BackupJob job)
    {
        if (!job.ScheduleEnabled || job.DailyRunTime is null)
        {
            Remove(job.Id);
            return;
        }

        var command = BuildCommand(job.Id);
        RunSchtasks([
            "/Create", "/F", "/SC", "DAILY",
            "/ST", job.DailyRunTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture),
            "/TN", GetTaskName(job.Id),
            "/TR", command,
            "/IT"
        ]);
    }

    public void Remove(Guid jobId)
    {
        var taskName = GetTaskName(jobId);
        if (RunSchtasks(["/Query", "/TN", taskName], throwOnError: false).ExitCode != 0)
            return;
        RunSchtasks(["/Delete", "/F", "/TN", taskName]);
    }

    private static string BuildCommand(Guid jobId)
    {
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("프로그램 실행 경로를 확인할 수 없습니다.");
        var executableName = Path.GetFileNameWithoutExtension(executablePath);
        if (string.Equals(executableName, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assemblyName = Assembly.GetEntryAssembly()?.GetName().Name;
            if (string.IsNullOrWhiteSpace(assemblyName))
                throw new InvalidOperationException("백그라운드 실행에 필요한 프로그램 경로를 확인할 수 없습니다.");
            var assemblyPath = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
            if (!File.Exists(assemblyPath))
                throw new FileNotFoundException("백그라운드 실행에 필요한 프로그램 파일을 찾을 수 없습니다.", assemblyPath);
            return $"{Quote(executablePath)} {Quote(assemblyPath)} --run-job {jobId:D}";
        }

        return $"{Quote(executablePath)} --run-job {jobId:D}";
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static string GetTaskName(Guid jobId) => $"LocalShareBackup_{jobId:N}";

    private static TaskResult RunSchtasks(IReadOnlyCollection<string> arguments, bool throwOnError = true)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows 작업 스케줄러를 실행하지 못했습니다.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(20000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Windows 작업 스케줄러 응답 시간이 초과되었습니다.");
        }

        var result = new TaskResult(process.ExitCode, standardOutput.GetAwaiter().GetResult(), standardError.GetAwaiter().GetResult());
        if (throwOnError && result.ExitCode != 0)
        {
            var details = string.Join(Environment.NewLine, new[] { result.StandardError, result.StandardOutput }
                .Where(text => !string.IsNullOrWhiteSpace(text)));
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(details)
                ? "예약 작업을 등록하지 못했습니다."
                : $"예약 작업을 등록하지 못했습니다.{Environment.NewLine}{details.Trim()}");
        }
        return result;
    }

    private sealed record TaskResult(int ExitCode, string StandardOutput, string StandardError);
}

