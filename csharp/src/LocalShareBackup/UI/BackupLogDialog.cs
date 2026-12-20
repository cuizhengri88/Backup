using LocalShareBackup.Models;

namespace LocalShareBackup.UI;

public sealed class BackupLogDialog : Form
{
    public BackupLogDialog(BackupRun run, string jobName)
    {
        Text = $"상세 로그 · {jobName}";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(620, 360);
        ClientSize = new Size(800, 480);
        BackColor = Palette.Canvas;
        Font = new Font("맑은 고딕", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
            BackColor = Palette.Canvas
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        var heading = new Label
        {
            Text = $"{run.StartedAt:yyyy-MM-dd HH:mm:ss}  ·  {StatusText(run.Status)}  ·  복사 {run.CopiedFiles:N0}개 / 실패 {run.FailedFiles:N0}개",
            Dock = DockStyle.Fill,
            ForeColor = Palette.Text,
            Font = new Font("맑은 고딕", 9.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        layout.Controls.Add(heading, 0, 0);

        var log = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White,
            ForeColor = Palette.Text,
            Font = new Font("맑은 고딕", 9),
            DetectUrls = true,
            WordWrap = false
        };
        try
        {
            if (!string.IsNullOrWhiteSpace(run.LogPath) && File.Exists(run.LogPath))
                log.Text = File.ReadAllText(run.LogPath);
            else
                log.Text = "이 실행의 상세 로그 파일을 찾을 수 없습니다." + Environment.NewLine;
        }
        catch (Exception exception)
        {
            log.Text = $"상세 로그를 읽지 못했습니다: {exception.Message}";
        }

        if (run.Errors.Length > 0)
        {
            log.AppendText(Environment.NewLine + "--- 실행 기록의 오류 목록 ---" + Environment.NewLine);
            foreach (var error in run.Errors)
                log.AppendText(error + Environment.NewLine);
        }
        layout.Controls.Add(log, 0, 1);

        var close = new Button
        {
            Text = "닫기",
            Width = 88,
            Height = 32,
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            FlatStyle = FlatStyle.Flat,
            BackColor = Palette.Accent,
            ForeColor = Color.White,
            DialogResult = DialogResult.OK
        };
        close.FlatAppearance.BorderSize = 0;
        layout.Controls.Add(close, 0, 2);
        Controls.Add(layout);
        AcceptButton = close;
    }

    private static string StatusText(BackupRunStatus status) => status switch
    {
        BackupRunStatus.Completed => "완료",
        BackupRunStatus.CompletedWithErrors => "일부 실패",
        BackupRunStatus.Failed => "실패",
        BackupRunStatus.Stopped => "중지됨",
        _ => status.ToString()
    };
}

