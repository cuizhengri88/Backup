using System.Diagnostics;
using System.Runtime.InteropServices;
using LocalShareBackup.Models;
using LocalShareBackup.Services;
using LocalShareBackup.UI;

namespace LocalShareBackup;

public sealed class MainForm : Form
{
    private readonly BackupDataStore _store = new();
    private readonly IBackupRunner _runner = new FileSystemBackupRunner();
    private readonly WindowsTaskScheduler _taskScheduler = new();
    private readonly TableLayoutPanel _shell = new();
    private readonly Panel _pageHost = new();
    private readonly Label _pageTitle = new();
    private readonly Label _pageSubtitle = new();
    private readonly Button _newJobButton = new();
    private readonly Dictionary<AppPage, Button> _navigationButtons = [];
    private readonly HashSet<Guid> _activeJobIds = [];
    private BackupData _data;
    private AppPage _currentPage;
    private DataGridView? _jobsGrid;
    private DataGridView? _historyGrid;

    public MainForm()
    {
        _data = _store.Load();
        RestoreCheckpointRecords();
        Text = "로컬 백업 관리";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(840, 520);
        ClientSize = new Size(980, 600);
        BackColor = Palette.Canvas;
        ForeColor = Palette.Text;
        Font = new Font("맑은 고딕", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        BuildShell();
        Navigate(AppPage.Dashboard);
    }

    private void RestoreCheckpointRecords()
    {
        var existingRunIds = _data.Runs.Select(run => run.Id).ToHashSet();
        var restoredAny = false;
        foreach (var checkpoint in _store.LoadCheckpoints())
        {
            var existingRun = _data.Runs.FirstOrDefault(run => run.Id == checkpoint.RunId);
            if (existingRun is not null)
            {
                if (!string.IsNullOrWhiteSpace(checkpoint.SnapshotPath) &&
                    existingRun.SnapshotPath != checkpoint.SnapshotPath)
                {
                    _data.Runs[_data.Runs.IndexOf(existingRun)] = existingRun with
                    {
                        SnapshotPath = checkpoint.SnapshotPath,
                        CopiedFiles = checkpoint.CopiedFiles,
                        FailedFiles = checkpoint.FailedFiles,
                        CopiedBytes = checkpoint.CopiedBytes
                    };
                    restoredAny = true;
                }
                continue;
            }
            if (_data.Jobs.All(job => job.Id != checkpoint.JobId))
                continue;

            _data.Runs.Add(new BackupRun(
                checkpoint.RunId, checkpoint.JobId, checkpoint.StartedAt, null,
                checkpoint.SnapshotPath, BackupRunStatus.Running,
                checkpoint.CopiedFiles, checkpoint.FailedFiles, checkpoint.CopiedBytes, []));
            existingRunIds.Add(checkpoint.RunId);
            restoredAny = true;
        }
        if (restoredAny)
            _store.Save(_data);
    }

    private void BuildShell()
    {
        _shell.Dock = DockStyle.Fill;
        _shell.Margin = Padding.Empty;
        _shell.Padding = Padding.Empty;
        _shell.ColumnCount = 2;
        _shell.RowCount = 1;
        _shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
        _shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(_shell);
        _shell.Controls.Add(BuildSidebar(), 0, 0);
        _shell.Controls.Add(BuildMainArea(), 1, 0);
    }

    private Control BuildSidebar()
    {
        var sidebar = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Palette.Sidebar,
            Padding = new Padding(12, 12, 10, 10)
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Palette.Sidebar
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

        var brand = new Panel { Dock = DockStyle.Fill, BackColor = Palette.Sidebar };
        var mark = new Label
        {
            Text = "B",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("맑은 고딕", 15, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Palette.Accent,
            Location = new Point(2, 5),
            Size = new Size(36, 36)
        };
        var brandName = MakeLabel("BACKUP MANAGER", 8.5f, Palette.SidebarText, FontStyle.Bold);
        brandName.Location = new Point(47, 5);
        brandName.AutoSize = true;
        var brandCaption = MakeLabel("로컬 폴더 백업", 8.5f, Palette.SidebarMuted);
        brandCaption.Location = new Point(47, 24);
        brandCaption.AutoSize = true;
        brand.Controls.AddRange([mark, brandName, brandCaption]);
        layout.Controls.Add(brand, 0, 0);

        var navigation = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Palette.Sidebar,
            Padding = new Padding(0, 5, 0, 0)
        };
        navigation.Controls.Add(CreateSectionLabel("작업 공간"));
        AddNavigation(navigation, AppPage.Dashboard, "대시보드");
        AddNavigation(navigation, AppPage.Jobs, "백업 작업");
        AddNavigation(navigation, AppPage.History, "실행 기록");
        navigation.Controls.Add(CreateSectionLabel("환경 설정"));
        AddNavigation(navigation, AppPage.Settings, "설정");
        layout.Controls.Add(navigation, 0, 1);

        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Palette.Sidebar };
        var separator = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.FromArgb(56, 72, 94) };
        var version = MakeLabel("로컬 백업  ·  v0.2", 8, Palette.SidebarMuted);
        version.Location = new Point(2, 15);
        version.AutoSize = true;
        footer.Controls.AddRange([separator, version]);
        layout.Controls.Add(footer, 0, 2);
        sidebar.Controls.Add(layout);
        return sidebar;
    }

    private static Label CreateSectionLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        Font = new Font("맑은 고딕", 8, FontStyle.Bold),
        ForeColor = Palette.SidebarMuted,
        AutoSize = true,
        Margin = new Padding(8, 12, 0, 7)
    };

    private void AddNavigation(FlowLayoutPanel parent, AppPage page, string text)
    {
        var button = new Button
        {
            Text = "   " + text,
            Width = 160,
            Height = 34,
            Margin = new Padding(0, 1, 0, 1),
            TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat,
            BackColor = Palette.Sidebar,
            ForeColor = Palette.SidebarMuted,
            Font = new Font("맑은 고딕", 9.5f),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Palette.Hover;
        button.Click += (_, _) => Navigate(page);
        _navigationButtons[page] = button;
        parent.Controls.Add(button);
    }

    private Control BuildMainArea()
    {
        var main = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Palette.Canvas,
            Padding = new Padding(18, 0, 18, 12),
            Margin = Padding.Empty
        };
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Palette.Canvas };
        _pageTitle.AutoSize = true;
        _pageTitle.Font = new Font("맑은 고딕", 17, FontStyle.Bold);
        _pageTitle.ForeColor = Palette.Text;
        _pageTitle.Location = new Point(0, 12);
        _pageSubtitle.AutoSize = true;
        _pageSubtitle.Font = new Font("맑은 고딕", 9.5f);
        _pageSubtitle.ForeColor = Palette.Muted;
        _pageSubtitle.Location = new Point(1, 46);

        _newJobButton.Text = "+  새 백업 작업";
        _newJobButton.Size = new Size(148, 36);
        _newJobButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _newJobButton.FlatStyle = FlatStyle.Flat;
        _newJobButton.FlatAppearance.BorderSize = 0;
        _newJobButton.BackColor = Palette.Accent;
        _newJobButton.ForeColor = Color.White;
        _newJobButton.Font = new Font("맑은 고딕", 9, FontStyle.Bold);
        _newJobButton.Cursor = Cursors.Hand;
        _newJobButton.Click += (_, _) => CreateJob();

        var minimizeButton = CreateButton("최소화", 82);
        minimizeButton.Location = new Point(header.ClientSize.Width - minimizeButton.Width, 20);
        minimizeButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        minimizeButton.Click += (_, _) => MinimizeWindow();

        _newJobButton.Location = new Point(minimizeButton.Left - _newJobButton.Width - 8, 20);
        header.Resize += (_, _) =>
        {
            minimizeButton.Location = new Point(header.ClientSize.Width - minimizeButton.Width, 20);
            _newJobButton.Location = new Point(minimizeButton.Left - _newJobButton.Width - 8, 20);
        };
        header.Controls.AddRange([_pageTitle, _pageSubtitle, _newJobButton, minimizeButton]);
        main.Controls.Add(header, 0, 0);

        _pageHost.Dock = DockStyle.Fill;
        _pageHost.BackColor = Palette.Canvas;
        main.Controls.Add(_pageHost, 0, 1);
        return main;
    }

    private void Navigate(AppPage page)
    {
        _currentPage = page;
        foreach (var (item, button) in _navigationButtons)
        {
            var selected = item == page;
            button.BackColor = selected ? Color.FromArgb(39, 57, 82) : Palette.Sidebar;
            button.ForeColor = selected ? Color.White : Palette.SidebarMuted;
            button.Font = new Font("맑은 고딕", 9.5f, selected ? FontStyle.Bold : FontStyle.Regular);
        }

        (_pageTitle.Text, _pageSubtitle.Text) = page switch
        {
            AppPage.Dashboard => ("백업 대시보드", "백업 작업과 최근 실행 현황을 관리합니다."),
            AppPage.Jobs => ("백업 작업", "작업을 만들고 실행 상태를 관리합니다."),
            AppPage.History => ("실행 기록", "백업 시점과 결과를 확인합니다."),
            AppPage.Settings => ("환경 설정", "백업 저장 방식과 접근 권한을 확인합니다."),
            _ => ("백업 대시보드", string.Empty)
        };

        _pageHost.SuspendLayout();
        _pageHost.Controls.Clear();
        _jobsGrid = null;
        _historyGrid = null;
        _pageHost.Controls.Add(page switch
        {
            AppPage.Dashboard => BuildDashboardPage(),
            AppPage.Jobs => BuildJobsPage(),
            AppPage.History => BuildHistoryPage(),
            AppPage.Settings => BuildSettingsPage(),
            _ => BuildDashboardPage()
        });
        _pageHost.ResumeLayout();
        _newJobButton.Visible = page is AppPage.Dashboard or AppPage.Jobs;
    }

    private Control BuildDashboardPage()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Palette.Canvas,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Palette.Canvas,
            Margin = new Padding(0, 0, 0, 12)
        };
        for (var column = 0; column < 4; column++)
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var latest = _data.Runs.OrderByDescending(run => run.StartedAt).FirstOrDefault();
        var todayRuns = _data.Runs.Count(run => run.StartedAt.Date == DateTime.Today);
        metrics.Controls.Add(CreateMetricCard("등록 작업", _data.Jobs.Count.ToString(), "백업 작업 수"), 0, 0);
        metrics.Controls.Add(CreateMetricCard("오늘 실행", todayRuns.ToString(), "오늘 시작한 백업"), 1, 0);
        metrics.Controls.Add(CreateMetricCard("최근 결과", latest is null ? "—" : StatusText(latest.Status), "마지막 실행"), 2, 0);
        metrics.Controls.Add(CreateMetricCard("저장 위치", "공유 폴더", "날짜 · 시간별 보관"), 3, 0);
        page.Controls.Add(metrics, 0, 0);

        var lower = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Palette.Canvas,
            Margin = Padding.Empty
        };
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        lower.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        lower.Controls.Add(CreateRecentJobsCard(), 0, 0);
        lower.Controls.Add(CreateBackupInfoCard(), 1, 0);
        page.Controls.Add(lower, 0, 1);
        return page;
    }

    private Control CreateRecentJobsCard()
    {
        var card = CreateCard();
        card.Padding = new Padding(13, 10, 13, 10);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = MakeLabel("백업 작업", 11, Palette.Text, FontStyle.Bold);
        title.Dock = DockStyle.Fill;
        layout.Controls.Add(title, 0, 0);

        if (_data.Jobs.Count == 0)
        {
            var empty = CreateEmptyState("등록된 백업 작업이 없습니다", "새 작업을 추가하면 이곳에서 상태를 확인할 수 있습니다.");
            layout.Controls.Add(empty, 0, 1);
        }
        else
        {
            var grid = CreateGrid();
            grid.Columns.Add(CreateTextColumn("Name", "작업 이름", 40));
            grid.Columns.Add(CreateTextColumn("Status", "최근 상태", 22));
            grid.Columns.Add(CreateTextColumn("LastRun", "최근 실행", 38));
            foreach (var job in _data.Jobs.Take(8))
            {
                var row = grid.Rows.Add(job.Name, StatusText(job.LastRunStatus), FormatDate(job.LastRunAt));
                grid.Rows[row].Tag = job;
            }
            grid.CellDoubleClick += (_, _) => Navigate(AppPage.Jobs);
            layout.Controls.Add(grid, 0, 1);
        }

        card.Controls.Add(layout);
        return card;
    }

    private static Control CreateBackupInfoCard()
    {
        var card = CreateCard();
        card.Padding = new Padding(13, 10, 13, 10);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        for (var row = 1; row < 6; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        var heading = MakeLabel("백업 정책", 11, Palette.Text, FontStyle.Bold);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(CreatePolicyRow("실행 방식", "실행마다 전체 스냅샷"), 0, 1);
        layout.Controls.Add(CreatePolicyRow("저장 구조", "날짜 폴더 / 시간 폴더"), 0, 2);
        layout.Controls.Add(CreatePolicyRow("원본 삭제", "백업본은 보존"), 0, 3);
        layout.Controls.Add(CreatePolicyRow("예약 실행", "작업별 매일 지정 시각"), 0, 4);
        layout.Controls.Add(CreatePolicyRow("자동 정리", "사용 안 함"), 0, 5);
        card.Controls.Add(layout);
        return card;
    }

    private static Control CreatePolicyRow(string label, string value)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.White,
            Margin = new Padding(0, 2, 0, 2)
        };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        var labelText = MakeLabel(label, 8.5f, Palette.Muted);
        var valueText = MakeLabel(value, 9.5f, Palette.Text, FontStyle.Bold);
        labelText.Dock = valueText.Dock = DockStyle.Fill;
        row.Controls.Add(labelText, 0, 0);
        row.Controls.Add(valueText, 0, 1);
        return row;
    }

    private Control BuildJobsPage()
    {
        var page = CreateFillPage(2, 48);
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10),
            BackColor = Palette.Canvas
        };
        var add = CreateButton("+ 새 작업", 104, primary: true);
        add.Click += (_, _) => CreateJob();
        var run = CreateButton("실행", 78);
        run.Click += (_, _) => RunSelectedJob();
        var edit = CreateButton("편집", 72);
        edit.Click += (_, _) => EditSelectedJob();
        var delete = CreateButton("삭제", 72, danger: true);
        delete.Click += (_, _) => DeleteSelectedJob();
        toolbar.Controls.AddRange([add, run, edit, delete]);
        page.Controls.Add(toolbar, 0, 0);

        var card = CreateCard();
        card.Padding = Padding.Empty;
        if (_data.Jobs.Count == 0)
        {
            card.Controls.Add(CreateEmptyState("백업 작업이 없습니다", "새 작업을 만들어 원본 폴더와 공유 대상 폴더를 지정하세요."));
        }
        else
        {
            var grid = CreateGrid();
            grid.Columns.Add(CreateTextColumn("Name", "작업 이름", 16));
            grid.Columns.Add(CreateTextColumn("SourcePath", "로컬 원본 폴더", 22));
            grid.Columns.Add(CreateTextColumn("SharePath", "공유 대상 폴더", 23));
            grid.Columns.Add(CreateTextColumn("Schedule", "예약", 14));
            grid.Columns.Add(CreateTextColumn("Status", "최근 상태", 11));
            grid.Columns.Add(CreateTextColumn("LastRun", "최근 실행", 14));
            foreach (var job in _data.Jobs)
            {
                var scheduleText = job.ScheduleEnabled && job.DailyRunTime is { } runTime
                    ? $"매일 {runTime:HH\\:mm}"
                    : "없음";
                var row = grid.Rows.Add(job.Name, job.SourcePath, job.SharePath, scheduleText,
                    StatusText(job.LastRunStatus), FormatDate(job.LastRunAt));
                grid.Rows[row].Tag = job;
            }
            grid.CellDoubleClick += (_, _) => EditSelectedJob();
            _jobsGrid = grid;
            card.Controls.Add(grid);
        }
        page.Controls.Add(card, 0, 1);
        return page;
    }

    private Control BuildHistoryPage()
    {
        var page = CreateFillPage(2, 48);
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10),
            BackColor = Palette.Canvas
        };
        var open = CreateButton("백업 폴더 열기", 138);
        open.Click += (_, _) => OpenSelectedSnapshot();
        var logs = CreateButton("상세 로그 보기", 138);
        logs.Click += (_, _) => OpenSelectedLog();
        var resume = CreateButton("이어서 실행", 112);
        resume.Enabled = false;
        resume.Click += (_, _) =>
        {
            if (_historyGrid?.CurrentRow?.Tag is BackupRun run)
                ResumeRun(run);
        };
        toolbar.Controls.AddRange([open, logs, resume]);
        page.Controls.Add(toolbar, 0, 0);

        var card = CreateCard();
        card.Padding = Padding.Empty;
        if (_data.Runs.Count == 0)
        {
            card.Controls.Add(CreateEmptyState("실행 기록이 없습니다", "백업을 실행하면 날짜, 결과, 저장 경로가 여기에 표시됩니다."));
        }
        else
        {
            var grid = CreateGrid();
            grid.RowTemplate.Height = 36;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Palette.Border;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Palette.Canvas;
            grid.Columns.Add(CreateTextColumn("Started", "시작 시각", 18));
            grid.Columns.Add(CreateTextColumn("Job", "작업", 14));
            grid.Columns.Add(CreateTextColumn("Status", "상태", 12));
            var progressColumn = CreateTextColumn("Progress", "완성도", 22);
            progressColumn.MinimumWidth = 115;
            grid.Columns.Add(progressColumn);
            grid.Columns.Add(CreateTextColumn("Failures", "실패", 7));
            grid.Columns.Add(new DataGridViewButtonColumn
            {
                Name = "Resume", HeaderText = "이어하기", Width = 88,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.Flat
            });
            grid.Columns.Add(new DataGridViewButtonColumn
            {
                Name = "Delete", HeaderText = "삭제", Width = 58,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.Flat
            });
            var checkpoints = _store.LoadCheckpoints().ToDictionary(item => item.RunId);
            var progressByRun = new Dictionary<Guid, (int? Percent, string Label)>();
            var resumableRuns = new HashSet<Guid>();
            foreach (var run in _data.Runs.OrderByDescending(item => item.StartedAt))
            {
                var job = _data.Jobs.FirstOrDefault(item => item.Id == run.JobId);
                var idle = !_activeJobIds.Contains(run.JobId);
                checkpoints.TryGetValue(run.Id, out var checkpoint);
                if (idle && job is not null && checkpoint?.HasBackupFolder() == true)
                    resumableRuns.Add(run.Id);
                var total = !string.IsNullOrWhiteSpace(checkpoint?.SnapshotPath) ? checkpoint.Files.Length : run.TotalFiles;
                var copied = checkpoint?.CopiedFiles ?? run.CopiedFiles;
                int? percent = run.Status == BackupRunStatus.Completed ? 100
                    : total > 0 ? (int)Math.Clamp(100L * copied / total.Value, 0, 100) : null;
                var count = total is int knownTotal ? $"{copied:N0}/{knownTotal:N0}" : $"{copied:N0}개";
                var label = percent.HasValue ? $"{percent}%   {count}" : $"—   {count}";
                progressByRun.Add(run.Id, (percent, label));
                var rowIndex = grid.Rows.Add(run.StartedAt.ToString("yy-MM-dd HH:mm:ss"), job?.Name ?? "삭제된 작업",
                    StatusText(run.Status), label, run.FailedFiles, resumableRuns.Contains(run.Id) ? "이어하기" : "—",
                    idle ? "삭제" : "—");
                var row = grid.Rows[rowIndex];
                row.Tag = run;
                var (background, foreground) = HistoryStatusColors(run.Status);
                var statusStyle = row.Cells["Status"].Style;
                statusStyle.BackColor = statusStyle.SelectionBackColor = background;
                statusStyle.ForeColor = statusStyle.SelectionForeColor = foreground;
                row.Cells["Delete"].Style.ForeColor = idle ? Palette.Danger : Palette.Muted;
            }
            void UpdateResumeButton() => resume.Enabled =
                grid.CurrentRow?.Tag is BackupRun run && resumableRuns.Contains(run.Id);
            grid.SelectionChanged += (_, _) => UpdateResumeButton();
            grid.CellContentClick += (_, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || grid.Rows[e.RowIndex].Tag is not BackupRun run)
                    return;
                var column = grid.Columns[e.ColumnIndex].Name;
                if (column == "Resume" && resumableRuns.Contains(run.Id))
                    ResumeRun(run);
                else if (column == "Delete" && !_activeJobIds.Contains(run.JobId))
                    DeleteRun(run);
            };
            grid.CellDoubleClick += (_, e) =>
            {
                if (e.ColumnIndex >= 0 && grid.Columns[e.ColumnIndex] is not DataGridViewButtonColumn)
                    OpenSelectedSnapshot();
            };
            grid.CellPainting += (_, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != progressColumn.Index ||
                    grid.Rows[e.RowIndex].Tag is not BackupRun run)
                    return;
                var (percent, label) = progressByRun[run.Id];
                PaintHistoryProgress(e, percent, label, HistoryStatusColors(run.Status).Foreground);
            };
            _historyGrid = grid;
            card.Controls.Add(grid);
            UpdateResumeButton();
        }
        page.Controls.Add(card, 0, 1);
        return page;
    }

    private static (Color Background, Color Foreground) HistoryStatusColors(BackupRunStatus status) => status switch
    {
        BackupRunStatus.Completed => (Color.FromArgb(229, 245, 236), Color.FromArgb(23, 99, 63)),
        BackupRunStatus.CompletedWithErrors or BackupRunStatus.Paused =>
            (Color.FromArgb(255, 241, 219), Color.FromArgb(139, 81, 8)),
        BackupRunStatus.Failed => (Color.FromArgb(252, 233, 233), Palette.Danger),
        BackupRunStatus.Running => (Color.FromArgb(231, 239, 255), Palette.Accent),
        _ => (Palette.Canvas, Palette.Muted)
    };

    private static void PaintHistoryProgress(DataGridViewCellPaintingEventArgs e, int? percent, string label, Color accent)
    {
        e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground |
                             DataGridViewPaintParts.Border | DataGridViewPaintParts.Focus);
        var bounds = e.CellBounds;
        var track = new Rectangle(bounds.Left + 7, bounds.Bottom - 10, Math.Max(0, bounds.Width - 14), 5);
        e.Graphics!.FillRectangle(Brushes.Gainsboro, track);
        if (percent is int value)
        {
            using var fill = new SolidBrush(accent);
            e.Graphics.FillRectangle(fill, track.X, track.Y, track.Width * value / 100, track.Height);
        }
        var text = new Rectangle(bounds.Left + 7, bounds.Top + 2, track.Width, Math.Max(0, bounds.Height - 13));
        TextRenderer.DrawText(e.Graphics, label, e.CellStyle!.Font, text, Palette.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        e.Handled = true;
    }

    private static Control BuildSettingsPage()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Palette.Canvas,
            Margin = Padding.Empty
        };
        for (var row = 0; row < 3; row++)
        {
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        }
        page.Controls.Add(CreateSettingsCard("스냅샷 저장 구조",
            "작업명 아래 날짜 폴더를 하루에 하나 만들고 실행 시각별 하위 폴더에 전체 복사본을 저장합니다.",
            @"\서버공유작업명yyyy-MM-ddHH-mm-ss"), 0, 0);
        page.Controls.Add(CreateSettingsCard("공유 폴더 접근",
            "현재 Windows 계정에 네트워크 공유 권한과 폴더 쓰기 권한이 필요합니다.",
            "예약 작업은 현재 로그인한 계정으로 실행합니다."), 0, 1);
        page.Controls.Add(CreateSettingsCard("보존 정책",
            "오래된 백업은 자동 삭제하지 않습니다. 공유 폴더 공간을 확인하고 수동으로 정리할 수 있습니다.",
            "자동 정리: 사용 안 함"), 0, 2);
        return page;
    }

    private static Control CreateSettingsCard(string title, string description, string value)
    {
        var card = CreateCard();
        card.Padding = new Padding(18, 14, 18, 14);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heading = MakeLabel(title, 11, Palette.Text, FontStyle.Bold);
        var details = MakeLabel(description, 9.5f, Palette.Muted);
        var valueText = MakeLabel(value, 9.5f, Palette.Accent, FontStyle.Bold);
        heading.Dock = details.Dock = valueText.Dock = DockStyle.Fill;
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(details, 0, 1);
        layout.Controls.Add(valueText, 0, 2);
        card.Controls.Add(layout);
        return card;
    }

    private void CreateJob()
    {
        using var dialog = new BackupJobDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Job is null)
            return;
        if (_data.Jobs.Any(job => string.Equals(job.Name, dialog.Job.Name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowMessage("같은 이름의 백업 작업이 이미 있습니다. 다른 이름을 사용하세요.");
            return;
        }
        _data.Jobs.Add(dialog.Job);
        SaveAndRefresh(AppPage.Jobs, scheduleJob: dialog.Job);
    }

    private void EditSelectedJob()
    {
        var selected = SelectedJob();
        if (selected is null)
        {
            ShowMessage("수정할 백업 작업을 선택하세요.");
            return;
        }
        using var dialog = new BackupJobDialog(selected);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Job is null)
            return;
        if (_data.Jobs.Any(job => job.Id != selected.Id &&
                                  string.Equals(job.Name, dialog.Job.Name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowMessage("같은 이름의 백업 작업이 이미 있습니다. 다른 이름을 사용하세요.");
            return;
        }
        var index = _data.Jobs.FindIndex(job => job.Id == selected.Id);
        if (index >= 0)
            _data.Jobs[index] = dialog.Job;
        SaveAndRefresh(AppPage.Jobs, scheduleJob: dialog.Job);
    }

    private void DeleteSelectedJob()
    {
        var selected = SelectedJob();
        if (selected is null)
        {
            ShowMessage("삭제할 백업 작업을 선택하세요.");
            return;
        }
        if (MessageBox.Show(this, $"'{selected.Name}' 작업을 삭제할까요?\n기존 백업 파일은 삭제되지 않습니다.",
                "작업 삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _data.Jobs.RemoveAll(job => job.Id == selected.Id);
        SaveAndRefresh(AppPage.Jobs, removedScheduleId: selected.Id);
    }

    private void RunSelectedJob()
    {
        var selected = SelectedJob();
        if (selected is null)
        {
            ShowMessage("실행할 백업 작업을 선택하세요.");
            return;
        }

        if (_activeJobIds.Contains(selected.Id))
        {
            ShowMessage("이 백업 작업은 이미 실행 중입니다.");
            return;
        }

        var checkpoints = _store.LoadCheckpoints()
            .Where(item => item.JobId == selected.Id && item.HasBackupFolder())
            .Reverse()
            .ToArray();
        if (checkpoints.Length == 0)
        {
            ShowBackupRun(selected);
            return;
        }

        using var choice = new Form
        {
            Text = $"백업 실행 · {selected.Name}",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(520, 112 + Math.Min(checkpoints.Length, 6) * 30),
            Font = Font,
            BackColor = Palette.Canvas
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.Controls.Add(new Label
        {
            Text = "중단된 백업을 선택하거나 새로 시작하세요.",
            AutoSize = true
        }, 0, 0);
        var runs = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false, AutoGenerateColumns = false,
            BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
            RowTemplate = { Height = 30 }
        };
        runs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "시작 시각", Width = 150 });
        runs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "완성도", Width = 160 });
        runs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "상태", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        foreach (var item in checkpoints)
        {
            var progress = string.IsNullOrWhiteSpace(item.SnapshotPath)
                ? "파일 검색 전"
                : $"{(item.Files.Length == 0 ? 0 : 100 * item.CopiedFiles / item.Files.Length)}%  {item.CopiedFiles:N0}/{item.Files.Length:N0}개";
            var row = runs.Rows.Add(item.StartedAt.ToString("yy-MM-dd HH:mm:ss"), progress,
                item.HasBackupFolder() ? "이어서 가능" : "폴더 없음");
            runs.Rows[row].Tag = item;
            var colors = item.HasBackupFolder()
                ? (Color.FromArgb(231, 239, 255), Palette.Accent)
                : (Palette.Canvas, Palette.Muted);
            runs.Rows[row].Cells[2].Style.BackColor = colors.Item1;
            runs.Rows[row].Cells[2].Style.ForeColor = colors.Item2;
        }
        layout.Controls.Add(runs, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = CreateButton("취소", 64);
        cancel.DialogResult = DialogResult.Cancel;
        var start = CreateButton("새로 시작", 96);
        start.DialogResult = DialogResult.No;
        var resume = CreateButton("이어서 실행", 104, primary: true);
        resume.DialogResult = DialogResult.Yes;
        resume.Enabled = false;
        runs.SelectionChanged += (_, _) => resume.Enabled = runs.CurrentRow?.Tag is BackupRunCheckpoint item && item.HasBackupFolder();
        actions.Controls.AddRange([cancel, start, resume]);
        layout.Controls.Add(actions, 0, 2);
        choice.Controls.Add(layout);
        choice.CancelButton = cancel;

        var decision = choice.ShowDialog(this);
        if (decision == DialogResult.No)
            ShowBackupRun(selected);
        else if (decision == DialogResult.Yes && runs.CurrentRow?.Tag is BackupRunCheckpoint checkpoint)
            ShowBackupRun(selected, checkpoint);
    }

    private void ShowBackupRun(BackupJob selected, BackupRunCheckpoint? checkpoint = null)
    {
        var isResume = checkpoint is not null;
        if (!_activeJobIds.Add(selected.Id))
        {
            ShowMessage("이 백업 작업은 이미 실행 중입니다.");
            return;
        }

        try
        {
            if (checkpoint is null)
            {
                var startedAt = DateTime.Now;
                checkpoint = new BackupRunCheckpoint(
                    Guid.NewGuid(), selected.Id, startedAt, string.Empty, selected.SourcePath,
                    [], [], 0, []);
                _store.SaveCheckpoint(checkpoint);
                _data.Runs.Add(new BackupRun(
                    checkpoint.RunId, selected.Id, startedAt, null, string.Empty,
                    BackupRunStatus.Running, 0, 0, 0, []));
                _store.Save(_data);
            }
            else if (_data.Runs.All(run => run.Id != checkpoint.RunId))
            {
                _data.Runs.Add(new BackupRun(
                    checkpoint.RunId, selected.Id, checkpoint.StartedAt, null, checkpoint.SnapshotPath,
                    BackupRunStatus.Running, checkpoint.CopiedFiles, checkpoint.FailedFiles,
                    checkpoint.CopiedBytes, []));
                _store.Save(_data);
            }
            else
            {
                var runIndex = _data.Runs.FindIndex(run => run.Id == checkpoint.RunId);
                _data.Runs[runIndex] = _data.Runs[runIndex] with
                {
                    Status = BackupRunStatus.Running,
                    FinishedAt = null,
                    SnapshotPath = checkpoint.SnapshotPath,
                    CopiedFiles = checkpoint.CopiedFiles,
                    FailedFiles = checkpoint.FailedFiles,
                    CopiedBytes = checkpoint.CopiedBytes
                };
                _store.Save(_data);
            }
        }
        catch (Exception exception)
        {
            _activeJobIds.Remove(selected.Id);
            MessageBox.Show(this, $"실행 기록과 이어하기 정보를 저장하지 못했습니다.\n{exception.Message}",
                "백업 준비 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var dialog = new BackupRunDialog(selected, _runner, checkpoint, isResume)
        {
            StartPosition = FormStartPosition.Manual
        };
        var workingArea = Screen.FromControl(this).WorkingArea;
        var left = Left + (Width - dialog.Width) / 2;
        var top = Top + (Height - dialog.Height) / 2;
        dialog.Location = new Point(
            Math.Clamp(left, workingArea.Left, workingArea.Right - dialog.Width),
            Math.Clamp(top, workingArea.Top, workingArea.Bottom - dialog.Height));
        dialog.FormClosed += async (_, _) =>
        {
            _activeJobIds.Remove(selected.Id);
            await SaveRunResultAsync(selected, dialog.Result);
        };
        dialog.Show();
    }

    private void ResumeRun(BackupRun run)
    {
        var checkpoint = _store.LoadCheckpoints().FirstOrDefault(item => item.RunId == run.Id);
        if (checkpoint is null)
        {
            ShowMessage("선택한 기록에 이어하기 체크포인트가 없습니다.");
            return;
        }
        if (!checkpoint.HasBackupFolder())
        {
            ShowMessage("기존 백업 폴더가 없거나 접근할 수 없습니다. 백업 작업에서 새로 시작하세요.");
            return;
        }
        var job = _data.Jobs.FirstOrDefault(item => item.Id == run.JobId);
        if (job is null)
        {
            ShowMessage("기록에 연결된 백업 작업을 찾을 수 없습니다.");
            return;
        }
        ShowBackupRun(job, checkpoint);
    }

    private void DeleteRun(BackupRun run)
    {
        if (_activeJobIds.Contains(run.JobId))
        {
            ShowMessage("실행 중인 작업의 기록은 삭제할 수 없습니다.");
            return;
        }
        if (MessageBox.Show(this, "선택한 실행 기록과 이어하기 정보를 삭제할까요?\n백업 파일과 로그는 그대로 남습니다.",
                "실행 기록 삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        var previousRuns = _data.Runs;
        try
        {
            _data.Runs = previousRuns.Where(item => item.Id != run.Id).ToList();
            _store.Save(_data);
            try
            {
                _store.DeleteCheckpoint(run.Id);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _data.Runs = previousRuns;
                _store.Save(_data);
                throw;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _data.Runs = previousRuns;
            ShowMessage($"실행 기록을 삭제하지 못했습니다.\n{error.Message}");
        }
        Navigate(AppPage.History);
    }

    private void MinimizeWindow()
    {
        WindowState = FormWindowState.Minimized;
        NativeMethods.ShowWindow(Handle, NativeMethods.SwMinimize);
    }

    private static class NativeMethods
    {
        public const int SwMinimize = 6;

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr windowHandle, int command);
    }

    private async Task SaveRunResultAsync(BackupJob selected, BackupRun? result)
    {
        if (result is null)
            return;

        var existingRunIndex = _data.Runs.FindIndex(run => run.Id == result.Id);
        if (existingRunIndex < 0)
            _data.Runs.Add(result);
        else
            _data.Runs[existingRunIndex] = result;
        var index = _data.Jobs.FindIndex(job => job.Id == selected.Id);
        if (index >= 0)
        {
            _data.Jobs[index] = _data.Jobs[index] with
            {
                LastRunAt = result.StartedAt,
                LastRunStatus = result.Status,
                NextRunAt = GetNextRun(selected.ScheduleEnabled, selected.DailyRunTime, DateTime.Now)
            };
        }
        try
        {
            await Task.Run(() => _store.Save(_data));
            Navigate(_currentPage);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"백업은 끝났지만 실행 기록을 저장하지 못했습니다.\n{exception.Message}",
                "기록 저장 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenSelectedSnapshot()
    {
        if (_historyGrid?.CurrentRow?.Tag is not BackupRun run || string.IsNullOrWhiteSpace(run.SnapshotPath))
        {
            ShowMessage("열 백업 폴더가 있는 실행 기록을 선택하세요.");
            return;
        }
        if (!Directory.Exists(run.SnapshotPath))
        {
            ShowMessage("백업 폴더에 접근할 수 없습니다. 공유 폴더 연결과 권한을 확인하세요.");
            return;
        }
        Process.Start(new ProcessStartInfo { FileName = run.SnapshotPath, UseShellExecute = true });
    }

    private void OpenSelectedLog()
    {
        if (_historyGrid?.CurrentRow?.Tag is not BackupRun run)
        {
            ShowMessage("상세 로그를 확인할 실행 기록을 선택하세요.");
            return;
        }

        var jobName = _data.Jobs.FirstOrDefault(job => job.Id == run.JobId)?.Name ?? "삭제된 작업";
        using var dialog = new BackupLogDialog(run, jobName);
        dialog.ShowDialog(this);
    }

    private BackupJob? SelectedJob() => _jobsGrid?.CurrentRow?.Tag as BackupJob;

    private void SaveAndRefresh(AppPage page, BackupJob? scheduleJob = null, Guid? removedScheduleId = null)
    {
        try
        {
            _store.Save(_data);
            string? scheduleError = null;
            try
            {
                if (removedScheduleId is { } removedId)
                    _taskScheduler.Remove(removedId);
                else if (scheduleJob is not null)
                    _taskScheduler.Sync(scheduleJob);
            }
            catch (Exception exception)
            {
                scheduleError = exception.Message;
            }

            Navigate(page);
            if (scheduleError is not null)
            {
                MessageBox.Show(this,
                    $"작업 설정은 저장했지만 예약을 Windows 작업 스케줄러에 반영하지 못했습니다.\n{scheduleError}",
                    "예약 설정 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"설정을 저장하지 못했습니다.\n{exception.Message}",
                "저장 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static TableLayoutPanel CreateFillPage(int rowCount, int firstRowHeight) => new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        RowCount = rowCount,
        BackColor = Palette.Canvas,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
        RowStyles =
        {
            new RowStyle(SizeType.Absolute, firstRowHeight),
            new RowStyle(SizeType.Percent, 100)
        }
    };

    private static Control CreateEmptyState(string title, string detail)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        var heading = MakeLabel(title, 11, Palette.Text, FontStyle.Bold);
        heading.Dock = DockStyle.Fill;
        heading.TextAlign = ContentAlignment.MiddleCenter;
        var body = MakeLabel(detail, 9.5f, Palette.Muted);
        body.Dock = DockStyle.Fill;
        body.TextAlign = ContentAlignment.MiddleCenter;
        panel.Controls.Add(heading, 0, 0);
        panel.Controls.Add(body, 0, 1);
        return panel;
    }

    private static DataGridView CreateGrid() => new()
    {
        Dock = DockStyle.Fill,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.None,
        GridColor = Palette.Border,
        RowHeadersVisible = false,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        ReadOnly = true,
        MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
        RowTemplate = { Height = 36 },
        ColumnHeadersHeight = 40,
        EnableHeadersVisualStyles = false,
        ColumnHeadersDefaultCellStyle =
        {
            BackColor = Palette.TableHeader,
            ForeColor = Palette.Muted,
            Font = new Font("맑은 고딕", 9, FontStyle.Bold),
            SelectionBackColor = Palette.TableHeader,
            SelectionForeColor = Palette.Muted,
            Padding = new Padding(8, 0, 0, 0)
        },
        DefaultCellStyle =
        {
            BackColor = Color.White,
            ForeColor = Palette.Text,
            Font = new Font("맑은 고딕", 9),
            SelectionBackColor = Palette.SoftAccent,
            SelectionForeColor = Palette.Text,
            Padding = new Padding(8, 0, 4, 0)
        },
        AlternatingRowsDefaultCellStyle = { BackColor = Color.FromArgb(249, 251, 253) }
    };

    private static DataGridViewTextBoxColumn CreateTextColumn(string name, string header, float fillWeight) => new()
    {
        Name = name,
        HeaderText = header,
        FillWeight = fillWeight,
        SortMode = DataGridViewColumnSortMode.NotSortable
    };

    private static Control CreateMetricCard(string title, string value, string caption)
    {
        var card = CreateCard();
        card.Margin = new Padding(0, 0, 12, 0);
        card.Padding = new Padding(13, 9, 12, 8);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heading = MakeLabel(title, 9.5f, Palette.Muted);
        var metric = MakeLabel(value, 16, Palette.Text, FontStyle.Bold);
        var details = MakeLabel(caption, 8.5f, Palette.Muted);
        heading.Dock = metric.Dock = details.Dock = DockStyle.Fill;
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(metric, 0, 1);
        layout.Controls.Add(details, 0, 2);
        card.Controls.Add(layout);
        return card;
    }

    private static Panel CreateCard() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        Margin = new Padding(0),
        Padding = new Padding(0),
        BorderStyle = BorderStyle.FixedSingle
    };

    private static Button CreateButton(string text, int width, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(width, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Palette.Accent : Color.White,
            ForeColor = primary ? Color.White : danger ? Palette.Danger : Palette.Text,
            Font = new Font("맑은 고딕", 9, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 8, 0)
        };
        button.FlatAppearance.BorderColor = Palette.Border;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(31, 77, 145) : Palette.SoftAccent;
        return button;
    }

    private static Label MakeLabel(string text, float size, Color color,
        FontStyle style = FontStyle.Regular) => new()
    {
        Text = text,
        Font = new Font("맑은 고딕", size, style),
        ForeColor = color,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        Margin = Padding.Empty
    };

    private static string StatusText(BackupRunStatus status) => status switch
    {
        BackupRunStatus.None => "실행 전",
        BackupRunStatus.Waiting => "대기",
        BackupRunStatus.Running => "실행 중",
        BackupRunStatus.Paused => "일시 중지",
        BackupRunStatus.Completed => "완료",
        BackupRunStatus.CompletedWithErrors => "일부 실패",
        BackupRunStatus.Failed => "실패",
        BackupRunStatus.Stopped => "중지됨",
        _ => "—"
    };

    private static string FormatDate(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm") ?? "—";

    private static DateTime? GetNextRun(bool scheduleEnabled, TimeOnly? dailyRunTime, DateTime now)
    {
        if (!scheduleEnabled || dailyRunTime is null)
            return null;
        var nextRun = now.Date.Add(dailyRunTime.Value.ToTimeSpan());
        return nextRun > now ? nextRun : nextRun.AddDays(1);
    }

    private void ShowMessage(string message) => MessageBox.Show(
        this, message, "로컬 백업", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private enum AppPage
    {
        Dashboard,
        Jobs,
        History,
        Settings
    }
}
