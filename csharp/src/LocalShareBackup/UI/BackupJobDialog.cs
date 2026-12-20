using LocalShareBackup.Models;

namespace LocalShareBackup.UI;

public sealed class BackupJobDialog : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _source = new();
    private readonly TextBox _destination = new();
    private readonly CheckBox _scheduleEnabled = new();
    private readonly DateTimePicker _dailyTime = new();

    public BackupJob? Job { get; private set; }

    public BackupJobDialog(BackupJob? existing = null)
    {
        Text = existing is null ? "백업 작업 만들기" : "백업 작업 편집";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(640, 410);
        BackColor = Palette.Canvas;
        Font = new Font("맑은 고딕", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20, 14, 20, 14),
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Palette.Canvas
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var intro = new Label
        {
            Text = "로컬 폴더를 대상 폴더의 날짜·시간별 백업 위치에 복사합니다.",
            Dock = DockStyle.Fill,
            ForeColor = Palette.Muted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(intro, 0, 0);
        layout.Controls.Add(CreateTextField("작업 이름", _name), 0, 1);
        layout.Controls.Add(CreatePathField("로컬 원본 폴더", _source, BrowseSource), 0, 2);
        layout.Controls.Add(CreatePathField("대상 폴더", _destination, BrowseDestination), 0, 3);
        layout.Controls.Add(CreateScheduleField(), 0, 4);
        layout.Controls.Add(BuildFooter(), 0, 5);
        Controls.Add(layout);

        if (existing is not null)
        {
            _name.Text = existing.Name;
            _source.Text = existing.SourcePath;
            _destination.Text = existing.SharePath;
            _scheduleEnabled.Checked = existing.ScheduleEnabled;
            if (existing.DailyRunTime is { } dailyRunTime)
                _dailyTime.Value = DateTime.Today.Add(dailyRunTime.ToTimeSpan());
            _editingJob = existing;
        }
        _dailyTime.Enabled = _scheduleEnabled.Checked;
    }

    private BackupJob? _editingJob;

    private static Control CreateTextField(string label, TextBox textBox)
    {
        var group = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        group.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        group.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        group.Controls.Add(CreateLabel(label), 0, 0);
        textBox.Dock = DockStyle.Fill;
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.Margin = Padding.Empty;
        group.Controls.Add(textBox, 0, 1);
        return group;
    }

    private static Control CreatePathField(string label, TextBox textBox, Action browse)
    {
        var group = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        group.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        group.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        group.Controls.Add(CreateLabel(label), 0, 0);

        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 94));
        textBox.Dock = DockStyle.Fill;
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.Margin = new Padding(0, 0, 8, 0);
        var button = new Button
        {
            Text = "찾아보기",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Palette.Text,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = Palette.Border;
        button.Click += (_, _) => browse();
        row.Controls.Add(textBox, 0, 0);
        row.Controls.Add(button, 1, 0);
        group.Controls.Add(row, 0, 1);
        return group;
    }

    private Control BuildFooter()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 4, 0, 0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        var note = new Label
        {
            Text = "예약은 Windows 작업 스케줄러에 등록됩니다. PC가 꺼져 있거나 절전·로그아웃 상태면 해당 회차는 건너뜁니다.",
            Dock = DockStyle.Fill,
            ForeColor = Palette.Muted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(note, 0, 0);
        layout.SetColumnSpan(note, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty
        };
        var save = new Button
        {
            Text = "저장",
            Width = 92,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            BackColor = Palette.Accent,
            ForeColor = Color.White,
            Font = new Font("맑은 고딕", 9, FontStyle.Bold),
            DialogResult = DialogResult.None
        };
        save.FlatAppearance.BorderSize = 0;
        save.Click += (_, _) => SaveJob();
        var cancel = new Button
        {
            Text = "취소",
            Width = 86,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Palette.Text,
            DialogResult = DialogResult.Cancel
        };
        cancel.FlatAppearance.BorderColor = Palette.Border;
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 1, 1);
        AcceptButton = save;
        CancelButton = cancel;
        return layout;
    }

    private Control CreateScheduleField()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));

        _scheduleEnabled.Text = "매일 지정 시각에 자동 백업";
        _scheduleEnabled.Dock = DockStyle.Fill;
        _scheduleEnabled.ForeColor = Palette.Text;
        _scheduleEnabled.Font = new Font("맑은 고딕", 9, FontStyle.Bold);
        _scheduleEnabled.CheckedChanged += (_, _) => _dailyTime.Enabled = _scheduleEnabled.Checked;
        row.Controls.Add(_scheduleEnabled, 0, 0);

        var timePanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 12, 0, 0),
            Margin = Padding.Empty
        };
        var timeLabel = new Label
        {
            Text = "실행 시각",
            AutoSize = true,
            ForeColor = Palette.Muted,
            Margin = new Padding(0, 5, 8, 0)
        };
        _dailyTime.Format = DateTimePickerFormat.Custom;
        _dailyTime.CustomFormat = "HH:mm";
        _dailyTime.ShowUpDown = true;
        _dailyTime.Width = 92;
        _dailyTime.Height = 28;
        _dailyTime.Value = DateTime.Today.AddHours(2);
        timePanel.Controls.Add(timeLabel);
        timePanel.Controls.Add(_dailyTime);
        row.Controls.Add(timePanel, 1, 0);
        return row;
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        ForeColor = Palette.Text,
        Font = new Font("맑은 고딕", 9, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleLeft
    };

    private void BrowseSource()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "백업할 로컬 원본 폴더를 선택하세요.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(_source.Text) ? _source.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _source.Text = dialog.SelectedPath;
    }

    private void BrowseDestination()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "백업을 저장할 대상 폴더를 선택하세요.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            InitialDirectory = Directory.Exists(_destination.Text) ? _destination.Text : string.Empty
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _destination.Text = dialog.SelectedPath;
    }

    private void SaveJob()
    {
        var name = _name.Text.Trim();
        var sourceText = _source.Text.Trim();
        var destinationText = _destination.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(sourceText) || string.IsNullOrWhiteSpace(destinationText))
        {
            ShowValidation("작업 이름, 원본 폴더, 대상 폴더를 모두 입력하세요.");
            return;
        }

        try
        {
            var source = Path.GetFullPath(sourceText);
            var destination = Path.GetFullPath(destinationText);
            if (source.StartsWith(@"\\", StringComparison.Ordinal))
                throw new ArgumentException("원본은 네트워크 공유가 아닌 로컬 폴더를 선택하세요.");
            if (!Directory.Exists(ToIoPath(source)))
                throw new DirectoryNotFoundException("원본 폴더가 존재하지 않습니다.");
            if (!Directory.Exists(ToIoPath(destination)))
                throw new DirectoryNotFoundException("대상 폴더에 접근할 수 없습니다. 로컬 경로 또는 네트워크 공유 경로와 권한을 확인하세요.");
            var accessProbe = Path.Combine(destination, $".local-share-backup-check-{Guid.NewGuid():N}.tmp");
            try
            {
                using (new FileStream(ToIoPath(accessProbe), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                }
            }
            finally
            {
                if (File.Exists(ToIoPath(accessProbe)))
                    File.Delete(ToIoPath(accessProbe));
            }

            var sourcePrefix = Path.EndsInDirectorySeparator(source) ? source : source + Path.DirectorySeparatorChar;
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) ||
                destination.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("백업 대상은 원본 폴더와 원본 내부 경로로 지정할 수 없습니다.");

            Job = new BackupJob(
                _editingJob?.Id ?? Guid.NewGuid(),
                name,
                source,
                destination,
                _editingJob?.IsEnabled ?? true,
                _scheduleEnabled.Checked,
                _scheduleEnabled.Checked ? TimeOnly.FromDateTime(_dailyTime.Value) : null,
                _scheduleEnabled.Checked ? GetNextRun(TimeOnly.FromDateTime(_dailyTime.Value)) : null,
                _editingJob?.LastRunAt,
                _editingJob?.LastRunStatus ?? BackupRunStatus.None);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception exception)
        {
            ShowValidation(exception.Message);
        }
    }

    private void ShowValidation(string message) => MessageBox.Show(
        this, message, "입력 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static DateTime GetNextRun(TimeOnly time)
    {
        var next = DateTime.Today.Add(time.ToTimeSpan());
        return next > DateTime.Now ? next : next.AddDays(1);
    }

    private static string ToIoPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            return fullPath;
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath.TrimStart('\\')
            : @"\\?\" + fullPath;
    }
}

