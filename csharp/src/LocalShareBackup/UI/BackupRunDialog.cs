using LocalShareBackup.Models;
using LocalShareBackup.Services;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocalShareBackup.UI;

public sealed class BackupRunDialog : Form
{
    private readonly BackupJob _job;
    private readonly IBackupRunner _runner;
    private readonly BackupRunCheckpoint? _resumeCheckpoint;
    private readonly BackupRunControl _control = new();
    private readonly Label _status = new();
    private readonly Label _currentFile = new();
    private readonly Label _counts = new();
    private readonly ProgressBar _progress = new();
    private readonly Button _pauseButton = new();
    private readonly Button _stopButton = new();
    private readonly Button _minimizeButton = new();
    private readonly RichTextBox _liveLog = new();
    private readonly Stopwatch _speedClock = Stopwatch.StartNew();
    private long _lastSpeedBytes;
    private double _bytesPerSecond;
    private bool _running = true;
    private bool _closeWhenFinished;

    public BackupRun? Result { get; private set; }

    public BackupRunDialog(BackupJob job, IBackupRunner runner, BackupRunCheckpoint? resumeCheckpoint, bool isResume)
    {
        _job = job;
        _runner = runner;
        _resumeCheckpoint = resumeCheckpoint;
        Text = $"백업 실행 · {job.Name}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = true;
        MaximizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(720, 480);
        BackColor = Palette.Canvas;
        Font = new Font("맑은 고딕", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout(isResume);
        Shown += async (_, _) => await StartRunAsync();
        FormClosing += HandleFormClosing;
    }

    private void BuildLayout(bool isResume)
    {
        var outer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 12, 16, 12),
            ColumnCount = 1,
            RowCount = 7,
            BackColor = Palette.Canvas
        };
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

        _status.Text = isResume ? "중단된 백업 이어서 실행 중..." : "백업 준비 중...";
        _status.Dock = DockStyle.Fill;
        _status.Font = new Font("맑은 고딕", 11, FontStyle.Bold);
        _status.ForeColor = Palette.Text;
        outer.Controls.Add(_status, 0, 0);

        _progress.Dock = DockStyle.Fill;
        _progress.Style = ProgressBarStyle.Continuous;
        outer.Controls.Add(_progress, 0, 1);

        _counts.Text = "파일 목록을 확인하고 있습니다.";
        _counts.Dock = DockStyle.Fill;
        _counts.ForeColor = Palette.Muted;
        outer.Controls.Add(_counts, 0, 2);

        _currentFile.Text = "현재 파일: 준비 중";
        _currentFile.Dock = DockStyle.Fill;
        _currentFile.AutoEllipsis = true;
        _currentFile.ForeColor = Palette.Text;
        outer.Controls.Add(_currentFile, 0, 3);

        var logHeading = new Label
        {
            Text = "실시간 상세 로그",
            Dock = DockStyle.Fill,
            ForeColor = Palette.Muted,
            Font = new Font("맑은 고딕", 8.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        outer.Controls.Add(logHeading, 0, 4);
        _liveLog.Dock = DockStyle.Fill;
        _liveLog.ReadOnly = true;
        _liveLog.BorderStyle = BorderStyle.FixedSingle;
        _liveLog.BackColor = Color.White;
        _liveLog.ForeColor = Palette.Text;
        _liveLog.Font = new Font("맑은 고딕", 8.5f);
        _liveLog.DetectUrls = false;
        outer.Controls.Add(_liveLog, 0, 5);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        var pathHint = new Label
        {
            Text = "공유 폴더에 날짜·시간별 백업 폴더를 만듭니다.",
            Dock = DockStyle.Fill,
            ForeColor = Palette.Muted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        footer.Controls.Add(pathHint, 0, 0);
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty
        };
        _minimizeButton.Text = "최소화";
        _minimizeButton.Size = new Size(82, 36);
        _minimizeButton.FlatStyle = FlatStyle.Flat;
        _minimizeButton.BackColor = Color.White;
        _minimizeButton.ForeColor = Palette.Text;
        _minimizeButton.FlatAppearance.BorderColor = Palette.Border;
        _minimizeButton.Click += (_, _) => MinimizeWindow();
        _stopButton.Text = "중지";
        _stopButton.Size = new Size(82, 36);
        _stopButton.FlatStyle = FlatStyle.Flat;
        _stopButton.BackColor = Color.White;
        _stopButton.ForeColor = Palette.Text;
        _stopButton.FlatAppearance.BorderColor = Palette.Border;
        _stopButton.Click += (_, _) => StopRun();
        _pauseButton.Text = "일시 중지";
        _pauseButton.Size = new Size(102, 36);
        _pauseButton.FlatStyle = FlatStyle.Flat;
        _pauseButton.BackColor = Palette.Accent;
        _pauseButton.ForeColor = Color.White;
        _pauseButton.FlatAppearance.BorderSize = 0;
        _pauseButton.Click += (_, _) => TogglePause();
        actions.Controls.Add(_stopButton);
        actions.Controls.Add(_pauseButton);
        actions.Controls.Add(_minimizeButton);
        footer.Controls.Add(actions, 1, 0);
        outer.Controls.Add(footer, 0, 6);
        Controls.Add(outer);
    }

    private async Task StartRunAsync()
    {
        BackupRun? result = null;
        try
        {
            var progress = new Progress<BackupProgress>(UpdateProgress);
            result = await _runner.RunAsync(
                _job, _control, progress, resumeCheckpoint: _resumeCheckpoint);
            Result = result;
            _status.Text = result.Status switch
            {
                BackupRunStatus.Completed => "백업이 완료되었습니다.",
                BackupRunStatus.CompletedWithErrors => "일부 파일을 복사하지 못했습니다.",
                BackupRunStatus.Stopped => "백업을 중지했습니다.",
                _ => "백업을 시작하지 못했습니다."
            };
            _status.ForeColor = result.Status switch
            {
                BackupRunStatus.Completed => Palette.Success,
                BackupRunStatus.CompletedWithErrors => Palette.Warning,
                BackupRunStatus.Stopped => Palette.Muted,
                _ => Palette.Danger
            };
            _currentFile.Text = string.IsNullOrWhiteSpace(result.SnapshotPath)
                ? "백업 폴더를 만들지 못했습니다."
                : $"백업 위치: {result.SnapshotPath}";
            _counts.Text = $"복사 {result.CopiedFiles:N0}개  ·  실패 {result.FailedFiles:N0}개  ·  {FormatSize(result.CopiedBytes)}";
            if (result.Status is BackupRunStatus.Completed or BackupRunStatus.CompletedWithErrors)
                _progress.Value = 100;
            AppendLog("INFO", $"상세 로그 저장 위치: {result.LogPath}");
            foreach (var error in result.Errors.Take(100))
                AppendLog("ERROR", error);
        }
        catch (Exception exception)
        {
            _status.Text = "백업 실행 중 오류가 발생했습니다.";
            _status.ForeColor = Palette.Danger;
            AppendLog("ERROR", exception.Message);
        }
        finally
        {
            _running = false;
            _pauseButton.Enabled = false;
            _stopButton.Text = "닫기";
            _stopButton.Enabled = true;
            if (_closeWhenFinished)
                Close();
        }
    }

    private void UpdateProgress(BackupProgress progress)
    {
        _currentFile.Text = $"{progress.Message}: {progress.CurrentFile}";
        if (_speedClock.ElapsedMilliseconds >= 500)
        {
            var elapsedSeconds = _speedClock.Elapsed.TotalSeconds;
            _bytesPerSecond = elapsedSeconds > 0
                ? (progress.CopiedBytes - _lastSpeedBytes) / elapsedSeconds
                : 0;
            _lastSpeedBytes = progress.CopiedBytes;
            _speedClock.Restart();
        }

        var percentage = progress.TotalBytes > 0
            ? Math.Clamp(progress.CopiedBytes * 100d / progress.TotalBytes, 0, 100)
            : progress.TotalFiles is > 0
                ? Math.Clamp(progress.CompletedFiles * 100d / progress.TotalFiles.Value, 0, 100)
                : 0;
        _counts.Text = progress.TotalFiles is null
            ? "파일 목록을 확인하고 있습니다."
            : $"{percentage:0.0}%   ·   파일 {progress.CompletedFiles:N0}/{progress.TotalFiles:N0}   ·   " +
              $"실패 {progress.FailedFiles:N0}   ·   {FormatSize(progress.CopiedBytes)} / {FormatSize(progress.TotalBytes)}   ·   {FormatSize((long)_bytesPerSecond)}/초";

        _progress.Style = progress.TotalFiles is 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        _progress.Value = progress.TotalFiles is 0
            ? 0
            : Math.Clamp((int)Math.Floor(percentage), 0, 100);

        _status.Text = _control.IsPaused ? "일시 중지됨" : "백업 중...";
        if (!string.IsNullOrWhiteSpace(progress.LogEntry))
        {
            var level = progress.LogEntry.Contains("실패", StringComparison.Ordinal) ||
                        progress.LogEntry.Contains("오류", StringComparison.Ordinal)
                ? "ERROR"
                : progress.LogEntry.Contains("재시도", StringComparison.Ordinal)
                    ? "WARN"
                    : "INFO";
            AppendLog(level, progress.LogEntry);
        }
    }

    private void AppendLog(string level, string message)
    {
        if (IsDisposed)
            return;
        _liveLog.AppendText($"{DateTime.Now:HH:mm:ss}  [{level}]  {message}{Environment.NewLine}");
        if (_liveLog.Lines.Length > 800)
        {
            var lines = _liveLog.Lines;
            _liveLog.Lines = lines[^600..];
        }
        _liveLog.SelectionStart = _liveLog.TextLength;
        _liveLog.ScrollToCaret();
    }

    private void TogglePause()
    {
        if (_control.IsPaused)
        {
            _control.Resume();
            _pauseButton.Text = "일시 중지";
            _status.Text = "백업 중...";
        }
        else
        {
            _control.Pause();
            _pauseButton.Text = "재개";
            _status.Text = "일시 중지됨 (현재 파일이 끝나면 멈춥니다)";
        }
    }

    private void StopRun()
    {
        if (_running)
        {
            _control.Stop();
            _pauseButton.Enabled = false;
            _stopButton.Enabled = false;
            _status.Text = "현재 파일을 정리한 뒤 중지합니다...";
        }
        else
        {
            Close();
        }
    }

    private void HandleFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_running)
            return;
        e.Cancel = true;
        _closeWhenFinished = true;
        StopRun();
    }

    private void MinimizeWindow()
    {
        WindowState = FormWindowState.Minimized;
        ShowWindow(Handle, SwMinimize);
    }

    private const int SwMinimize = 6;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr windowHandle, int command);

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }
}

