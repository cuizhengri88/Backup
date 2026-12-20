"""Tkinter dashboard, job editor, live run window, and log viewer."""

from __future__ import annotations

import os
import queue
import tempfile
import threading
import tkinter as tk
from datetime import datetime, time
from pathlib import Path
from tkinter import filedialog, messagebox, ttk
from uuid import UUID, uuid4

from .backup import RunControl, io_path, run_backup
from .models import BackupJob, BackupRun, next_daily_run
from .scheduler import WindowsTaskScheduler
from .storage import BackupDataStore, log_directory

BG = "#f4f6f9"
SIDEBAR = "#18273d"
SIDEBAR_HOVER = "#273952"
TEXT = "#222d3d"
MUTED = "#647387"
ACCENT = "#275dad"
BORDER = "#d8dfe8"
SUCCESS = "#1e754c"
DANGER = "#ab3939"

PAGE_COPY = {
    "대시보드": "백업 작업과 최근 실행 현황을 관리합니다.",
    "백업 작업": "작업을 만들고 실행 상태를 관리합니다.",
    "실행 기록": "백업 시점과 결과를 확인합니다.",
    "설정": "백업 저장 방식과 접근 권한을 확인합니다.",
}
STATUS_TEXT = {
    "None": "실행 전", "Waiting": "대기 중", "Running": "실행 중", "Paused": "일시 중지",
    "Completed": "완료", "CompletedWithErrors": "일부 실패", "Failed": "실패", "Stopped": "중지됨",
}
HISTORY_COLORS = {
    "Completed": ("#e5f5ec", "#17633f"),
    "CompletedWithErrors": ("#fff1db", "#8b5108"),
    "Failed": ("#fce9e9", "#a52b38"),
    "Running": ("#e7efff", "#2358a4"),
    "Paused": ("#fff1db", "#8b5108"),
    "Stopped": ("#edf0f4", "#475569"),
}


class BackupApplication(tk.Tk):
    """Main window; each navigation page is built from the same saved data."""

    def __init__(self) -> None:
        super().__init__()
        self.store = BackupDataStore()
        self.scheduler = WindowsTaskScheduler()
        self.data = self.store.load()
        self._restore_checkpoint_records()
        self.current_page = "대시보드"
        self.active_job_ids: set[UUID] = set()
        self.jobs_tree: ttk.Treeview | None = None
        self.nav_buttons: dict[str, tk.Button] = {}

        self.title("로컬 백업 관리")
        self.geometry("980x620")
        self.minsize(840, 520)
        self.configure(bg=BG)
        self.option_add("*Font", ("Malgun Gothic", 9))
        icon_path = Path(__file__).resolve().parents[1] / "app.ico"
        if icon_path.exists():
            try:
                self.iconbitmap(str(icon_path))
            except tk.TclError:
                pass
        self._configure_styles()
        self._build_shell()
        self.navigate("대시보드")

    def _restore_checkpoint_records(self) -> None:
        """Recreate visible Running history rows when a process exited abruptly."""
        existing_ids = {run.id for run in self.data.runs}
        restored = False
        for checkpoint in self.store.load_checkpoints():
            run_id = UUID(checkpoint["run_id"])
            existing_run = next((run for run in self.data.runs if run.id == run_id), None)
            if existing_run is not None:
                saved_snapshot = checkpoint.get("snapshot_path", "")
                if saved_snapshot:
                    existing_run.snapshot_path = saved_snapshot
                existing_run.copied_files = int(checkpoint.get("copied_files", existing_run.copied_files))
                existing_run.failed_files = int(checkpoint.get("failed_files", existing_run.failed_files))
                existing_run.copied_bytes = int(checkpoint.get("copied_bytes", existing_run.copied_bytes))
                if saved_snapshot or checkpoint.get("copied_files") is not None:
                    restored = True
                continue
            job_id = UUID(checkpoint["job_id"])
            if not any(job.id == job_id for job in self.data.jobs):
                continue
            self.data.runs.append(BackupRun(
                id=run_id,
                job_id=job_id,
                started_at=datetime.fromisoformat(checkpoint["started_at"]),
                finished_at=None,
                snapshot_path=checkpoint.get("snapshot_path", ""),
                status="Running",
                copied_files=int(checkpoint.get("copied_files", 0)),
                failed_files=int(checkpoint.get("failed_files", 0)),
                copied_bytes=int(checkpoint.get("copied_bytes", 0)),
            ))
            existing_ids.add(run_id)
            restored = True
        if restored:
            self.store.save(self.data)

    def _configure_styles(self) -> None:
        style = ttk.Style(self)
        style.theme_use("vista" if "vista" in style.theme_names() else "clam")
        style.configure("Treeview", rowheight=32, background="white", fieldbackground="white", foreground=TEXT,
                        borderwidth=0, relief="flat", font=("Malgun Gothic", 9))
        style.configure("Treeview.Heading", background="#e8eef6", foreground=TEXT,
                        font=("Malgun Gothic", 9, "bold"), relief="flat", padding=(7, 7))
        style.map("Treeview", background=[("selected", "#dce9f8")], foreground=[("selected", TEXT)])
        style.configure("Horizontal.TProgressbar", troughcolor="#e7edf4", background=ACCENT)

    def _build_shell(self) -> None:
        shell = tk.Frame(self, bg=BG)
        shell.pack(fill="both", expand=True)
        sidebar = tk.Frame(shell, bg=SIDEBAR, width=185)
        sidebar.pack(side="left", fill="y")
        sidebar.pack_propagate(False)
        brand = tk.Frame(sidebar, bg=SIDEBAR)
        brand.pack(fill="x", padx=13, pady=(14, 16))
        mark = tk.Label(brand, text="B", bg=ACCENT, fg="white", font=("Malgun Gothic", 16, "bold"), width=2, height=1)
        mark.pack(side="left", padx=(0, 10))
        labels = tk.Frame(brand, bg=SIDEBAR)
        labels.pack(side="left", fill="y")
        tk.Label(
            labels, text="BACKUP MANAGER", bg=SIDEBAR, fg="#e2e9f3",
            font=("Malgun Gothic", 8, "bold"),
        ).pack(anchor="w", pady=(4, 2))
        tk.Label(labels, text="로컬 폴더 백업", bg=SIDEBAR, fg="#9eaec3", font=("Malgun Gothic", 8)).pack(anchor="w")
        for text in ("작업 공간", "대시보드", "백업 작업", "실행 기록", "환경 설정", "설정"):
            if text in {"작업 공간", "환경 설정"}:
                tk.Label(
                    sidebar, text=text, bg=SIDEBAR, fg="#9eaec3",
                    font=("Malgun Gothic", 8, "bold"),
                ).pack(anchor="w", padx=18, pady=(9, 4))
            else:
                button = tk.Button(
                    sidebar, text="   " + text, anchor="w", relief="flat", bd=0,
                    bg=SIDEBAR, fg="#9eaec3", activebackground=SIDEBAR_HOVER,
                    activeforeground="white", padx=7, pady=6, cursor="hand2",
                    command=lambda page=text: self.navigate(page),
                )
                button.pack(fill="x", padx=12, pady=1)
                self.nav_buttons[text] = button
        tk.Frame(sidebar, bg="#38485e", height=1).pack(side="bottom", fill="x", padx=14, pady=(0, 12))
        tk.Label(
            sidebar, text="로컬 백업  ·  Python", bg=SIDEBAR, fg="#9eaec3",
            font=("Malgun Gothic", 8),
        ).pack(side="bottom", anchor="w", padx=16, pady=(0, 14))

        main = tk.Frame(shell, bg=BG)
        main.pack(side="left", fill="both", expand=True, padx=18)
        header = tk.Frame(main, bg=BG, height=68)
        header.pack(fill="x")
        header.pack_propagate(False)
        title_area = tk.Frame(header, bg=BG)
        title_area.pack(side="left", fill="y", pady=8)
        self.page_title = tk.Label(title_area, text="", bg=BG, fg=TEXT, font=("Malgun Gothic", 17, "bold"))
        self.page_title.pack(anchor="w")
        self.page_subtitle = tk.Label(title_area, text="", bg=BG, fg=MUTED)
        self.page_subtitle.pack(anchor="w", pady=(2, 0))
        self.minimize_button = tk.Button(
            header, text="최소화", bg="white", fg=TEXT, activebackground="#e9eff7",
            relief="flat", highlightbackground=BORDER, highlightthickness=1,
            padx=10, pady=5, cursor="hand2", command=lambda: self.after_idle(lambda: self.state("iconic")),
        )
        self.minimize_button.pack(side="right", pady=16, padx=(6, 0))
        self.new_job_button = tk.Button(
            header, text="+  새 백업 작업", bg=ACCENT, fg="white", activebackground="#1d4d91",
            activeforeground="white", relief="flat", padx=10, pady=5, cursor="hand2", command=self.create_job,
        )
        self.new_job_button.pack(side="right", pady=16)
        self.page_host = tk.Frame(main, bg=BG)
        self.page_host.pack(fill="both", expand=True, pady=(0, 12))

    def navigate(self, page: str) -> None:
        self.current_page = page
        self.page_title.configure(text={"설정": "환경 설정"}.get(page, page))
        self.page_subtitle.configure(text=PAGE_COPY[page])
        for name, button in self.nav_buttons.items():
            selected = name == page
            button.configure(bg=SIDEBAR_HOVER if selected else SIDEBAR, fg="white" if selected else "#9eaec3")
        self.new_job_button.pack_forget()
        if page in {"대시보드", "백업 작업"}:
            self.new_job_button.pack(side="right", pady=16)
        for child in self.page_host.winfo_children():
            child.destroy()
        self.jobs_tree = None
        {"대시보드": self._dashboard, "백업 작업": self._jobs_page,
         "실행 기록": self._history_page, "설정": self._settings_page}[page]()

    def _dashboard(self) -> None:
        """Show quick totals, recent jobs, and the current backup policy."""
        latest = max(self.data.runs, key=lambda run: run.started_at, default=None)
        today_count = sum(run.started_at.date() == datetime.now().date() for run in self.data.runs)
        metrics = tk.Frame(self.page_host, bg=BG)
        metrics.pack(fill="x", pady=(2, 8))
        values = [
            ("등록 작업", str(len(self.data.jobs)), "백업 작업 수"),
            ("오늘 실행", str(today_count), "오늘 시작한 백업"),
            ("최근 결과", STATUS_TEXT.get(latest.status, "—") if latest else "—", "마지막 실행"),
            ("저장 위치", "공유 폴더", "날짜 · 시간별 보관"),
        ]
        for column, (heading, value, detail) in enumerate(values):
            card = self._card(metrics, padding=(12, 10))
            card.grid(row=0, column=column, sticky="nsew", padx=(0 if column == 0 else 5, 5 if column < 3 else 0))
            tk.Label(card, text=heading, bg="white", fg=MUTED).pack(anchor="w")
            tk.Label(
                card, text=value, bg="white", fg=TEXT,
                font=("Malgun Gothic", 14, "bold"),
            ).pack(anchor="w", pady=(6, 2))
            tk.Label(card, text=detail, bg="white", fg=MUTED, font=("Malgun Gothic", 8)).pack(anchor="w")
            metrics.grid_columnconfigure(column, weight=1)

        lower = tk.Frame(self.page_host, bg=BG)
        lower.pack(fill="both", expand=True)
        recent = self._card(lower, padding=(14, 11))
        recent.pack(side="left", fill="both", expand=True, padx=(0, 6))
        tk.Label(
            recent, text="백업 작업", bg="white", fg=TEXT,
            font=("Malgun Gothic", 11, "bold"),
        ).pack(anchor="w", pady=(0, 8))
        if self.data.jobs:
            tree = self._tree(recent, ("name", "status", "last"), ("작업 이름", "최근 상태", "최근 실행"))
            for job in self.data.jobs[:8]:
                tree.insert("", "end", values=(
                    job.name,
                    STATUS_TEXT.get(job.last_run_status, job.last_run_status),
                    _format_date(job.last_run_at),
                ))
            tree.bind("<Double-1>", lambda _event: self.navigate("백업 작업"))
        else:
            self._empty(recent, "등록된 백업 작업이 없습니다", "새 작업을 추가하면 이곳에서 상태를 확인할 수 있습니다.")

        policy = self._card(lower, padding=(14, 11))
        policy.pack(side="left", fill="y", padx=(6, 0))
        tk.Label(
            policy, text="백업 정책", bg="white", fg=TEXT,
            font=("Malgun Gothic", 11, "bold"),
        ).pack(anchor="w", pady=(0, 8))
        for label, value in (("실행 방식", "실행마다 전체 스냅샷"), ("저장 구조", "날짜 폴더 / 시간 폴더"),
                             ("원본 삭제", "백업본은 보존"), ("예약 실행", "작업별 매일 지정 시각"), ("자동 정리", "사용 안 함")):
            tk.Label(policy, text=label, bg="white", fg=MUTED, font=("Malgun Gothic", 8)).pack(anchor="w", pady=(5, 0))
            tk.Label(policy, text=value, bg="white", fg=TEXT, font=("Malgun Gothic", 9, "bold")).pack(anchor="w")

    def _jobs_page(self) -> None:
        """Show registered jobs and their create, run, edit, and delete actions."""
        toolbar = tk.Frame(self.page_host, bg=BG)
        toolbar.pack(fill="x", pady=(2, 7))
        self._button(toolbar, "+ 새 작업", self.create_job, primary=True).pack(side="left", padx=(0, 5))
        self._button(toolbar, "실행", self.run_selected).pack(side="left", padx=5)
        self._button(toolbar, "편집", self.edit_selected).pack(side="left", padx=5)
        self._button(toolbar, "삭제", self.delete_selected, danger=True).pack(side="left", padx=5)
        card = self._card(self.page_host, padding=(14, 11))
        card.pack(fill="both", expand=True)
        if not self.data.jobs:
            self._empty(card, "백업 작업이 없습니다", "새 작업을 만들어 원본 폴더와 공유 대상 폴더를 지정하세요.")
            return
        tree = self._tree(card, ("name", "source", "share", "schedule", "status", "last"),
                          ("작업 이름", "로컬 원본 폴더", "공유 대상 폴더", "예약", "최근 상태", "최근 실행"))
        for status, (background, foreground) in HISTORY_COLORS.items():
            tree.tag_configure(status, background=background, foreground=foreground)
        self.jobs_tree = tree
        for job in self.data.jobs:
            schedule = f"매일 {job.daily_run_time:%H:%M}" if job.schedule_enabled and job.daily_run_time else "없음"
            tree.insert("", "end", iid=str(job.id), tags=(job.last_run_status,), values=(job.name, job.source_path, job.share_path,
                        schedule, STATUS_TEXT.get(job.last_run_status, job.last_run_status),
                        _format_date(job.last_run_at)))
        tree.bind("<Double-1>", lambda _event: self.edit_selected())

    def _history_page(self) -> None:
        card = self._card(self.page_host, padding=(0, 0))
        card.pack(fill="both", expand=True)
        if not self.data.runs:
            self._empty(card, "실행 기록이 없습니다", "백업을 실행하면 날짜, 결과, 저장 경로가 여기에 표시됩니다.")
            return

        canvas = tk.Canvas(card, bg="white", highlightthickness=0)
        scrollbar = ttk.Scrollbar(card, orient="vertical", command=canvas.yview)
        canvas.configure(yscrollcommand=scrollbar.set)
        scrollbar.pack(side="right", fill="y")
        canvas.pack(side="left", fill="both", expand=True)
        grid = tk.Frame(canvas, bg="#dce4ef")
        grid_window = canvas.create_window(0, 0, anchor="nw", window=grid)
        canvas.bind("<Configure>", lambda event: canvas.itemconfigure(grid_window, width=event.width))
        grid.bind("<Configure>", lambda _: canvas.configure(scrollregion=canvas.bbox("all")))

        def scroll(event) -> None:
            canvas.yview_scroll(-1 if event.delta > 0 else 1, "units")

        canvas.bind("<MouseWheel>", scroll)
        grid.bind("<MouseWheel>", scroll)
        for column, title in enumerate(("시작 시각", "작업", "상태", "완성도", "실패", "동작")):
            label = tk.Label(grid, text=title, bg="#e8eef6", fg=TEXT, padx=7, pady=8, anchor="w")
            label.grid(row=0, column=column, sticky="nsew", padx=(0, 1), pady=(0, 1))
            label.bind("<MouseWheel>", scroll)
        grid.columnconfigure(1, weight=1)
        grid.columnconfigure(3, weight=1)

        jobs = {job.id: job.name for job in self.data.jobs}
        checkpoints = {item["run_id"]: item for item in self.store.load_checkpoints()}
        for row, run in enumerate(sorted(self.data.runs, key=lambda item: item.started_at, reverse=True), 1):
            checkpoint = checkpoints.get(str(run.id))
            background = "white" if row % 2 else "#f7f9fc"
            status_bg, status_fg = HISTORY_COLORS.get(run.status, ("#edf0f4", MUTED))
            cells = (
                (0, run.started_at.strftime("%y-%m-%d %H:%M:%S"), background, TEXT),
                (1, jobs.get(run.job_id, "삭제된 작업"), background, TEXT),
                (2, STATUS_TEXT.get(run.status, run.status), status_bg, status_fg),
                (4, f"{run.failed_files:,}", background, DANGER if run.failed_files else MUTED),
            )
            for column, value, fill, color in cells:
                label = tk.Label(grid, text=value, width=14 if column == 1 else 0,
                                 bg=fill, fg=color, padx=7, pady=6, anchor="w")
                label.grid(row=row, column=column, sticky="nsew", padx=(0, 1), pady=(0, 1))
                label.bind("<MouseWheel>", scroll)

            total = len(checkpoint["files"]) if checkpoint and checkpoint.get("snapshot_path") else run.total_files
            copied = checkpoint.get("copied_files", run.copied_files) if checkpoint else run.copied_files
            percent = _history_percent(run.status, copied, total)
            meter = tk.Frame(grid, bg=background, padx=6)
            meter.grid(row=row, column=3, sticky="nsew", padx=(0, 1), pady=(0, 1))
            meter.bind("<MouseWheel>", scroll)
            bar = tk.Canvas(meter, width=55, height=6, bg="#e0e7ef", highlightthickness=0)
            bar.pack(side="left", fill="x", expand=True)
            bar.bind("<MouseWheel>", scroll)
            if percent is not None:
                fill = bar.create_rectangle(0, 0, 0, 6, fill=status_fg, width=0)
                bar.bind("<Configure>", lambda event, widget=bar, item=fill, value=percent:
                         widget.coords(item, 0, 0, event.width * value / 100, 6))
            caption = f"{percent}%   {copied:,}/{total:,}" if percent is not None and total is not None else (
                f"{percent}%   {copied:,}개" if percent is not None else f"—   {copied:,}개"
            )
            label = tk.Label(meter, text=caption, bg=background, fg=TEXT, padx=4)
            label.pack(side="left")
            label.bind("<MouseWheel>", scroll)

            actions = tk.Frame(grid, bg=background, padx=4, pady=3)
            actions.grid(row=row, column=5, sticky="nsew", pady=(0, 1))
            actions.bind("<MouseWheel>", scroll)
            idle = run.job_id not in self.active_job_ids
            can_resume = idle and run.job_id in jobs and checkpoint and _has_backup_folder(checkpoint)
            for name, callback, enabled in (
                ("이어하기", self.resume_run, can_resume),
                ("폴더", self.open_snapshot, bool(run.snapshot_path)),
                ("로그", self.open_log, True),
                ("삭제", self.delete_run, idle),
            ):
                button = tk.Button(
                    actions, text=name, command=lambda action=callback, item=run: action(item),
                    bg="white", fg=DANGER if name == "삭제" else ACCENT, relief="solid", bd=1,
                    padx=5, pady=2, state="normal" if enabled else "disabled",
                )
                button.pack(side="left", padx=2)
                button.bind("<MouseWheel>", scroll)

    def _settings_page(self) -> None:
        card = self._card(self.page_host, padding=(14, 11))
        card.pack(fill="x", pady=4)
        tk.Label(
            card, text="저장 및 실행", bg="white", fg=TEXT,
            font=("Malgun Gothic", 12, "bold"),
        ).pack(anchor="w", pady=(0, 8))
        for heading, detail in (
            ("저장 구조", "공유 폴더 아래 작업명 / yyyy-MM-dd / HH-mm-ss 경로에 전체 스냅샷을 저장합니다."),
            ("원본 처리", "원본 파일은 수정하거나 삭제하지 않습니다."),
            ("예약 실행", "Windows 작업 스케줄러에서 현재 로그인 계정으로 실행합니다."),
            ("작업 데이터", str(self.store.path)),
            ("상세 로그", str(log_directory() / "YYYY" / "MM")),
        ):
            tk.Label(
                card, text=heading, bg="white", fg=TEXT,
                font=("Malgun Gothic", 9, "bold"),
            ).pack(anchor="w", pady=(7, 2))
            tk.Label(card, text=detail, bg="white", fg=MUTED, wraplength=730, justify="left").pack(anchor="w")

    def create_job(self) -> None:
        self._show_job_dialog()

    def edit_selected(self) -> None:
        job = self._selected_job()
        if job:
            self._show_job_dialog(job)

    def _show_job_dialog(self, existing: BackupJob | None = None) -> None:
        dialog = JobDialog(self, existing)
        self.wait_window(dialog)
        if dialog.result is None:
            return
        if existing:
            index = self.data.jobs.index(existing)
            self.data.jobs[index] = dialog.result
        else:
            self.data.jobs.append(dialog.result)
        self._save_and_refresh("백업 작업", dialog.result)

    def delete_selected(self) -> None:
        job = self._selected_job()
        if job is None:
            messagebox.showinfo("작업 선택", "삭제할 백업 작업을 선택하세요.", parent=self)
            return
        if not messagebox.askyesno("작업 삭제", f"'{job.name}' 작업을 삭제할까요?\n기존 백업 파일과 실행 기록은 보존됩니다.", parent=self):
            return
        self.data.jobs.remove(job)
        self._save_and_refresh("백업 작업", removed_schedule_id=job.id)

    def run_selected(self) -> None:
        job = self._selected_job()
        if job is None:
            messagebox.showinfo("작업 선택", "실행할 백업 작업을 선택하세요.", parent=self)
            return
        if job.id in self.active_job_ids:
            messagebox.showinfo("백업 실행 중", "이 작업은 이미 실행 중입니다.", parent=self)
            return

        checkpoints = [
            item for item in reversed(self.store.load_checkpoints())
            if item["job_id"] == str(job.id) and _has_backup_folder(item)
        ]
        if not checkpoints:
            self._run_job(job)
            return

        dialog = BackupStartDialog(self, job, checkpoints)
        self.wait_window(dialog)
        if dialog.confirmed:
            self._run_job(job, dialog.checkpoint)

    def _run_job(self, job: BackupJob, resume_checkpoint: dict | None = None) -> None:
        if job.id in self.active_job_ids:
            messagebox.showinfo("백업 실행 중", "이 작업은 이미 실행 중입니다.", parent=self)
            return

        is_resume = resume_checkpoint is not None
        if not is_resume:
            run_id = uuid4()
            started_at = datetime.now()
            resume_checkpoint = {
                "run_id": str(run_id),
                "job_id": str(job.id),
                "started_at": started_at.isoformat(timespec="microseconds"),
                "snapshot_path": "",
                "source_path": job.source_path,
                "directories": [],
                "files": [],
                "total_bytes": 0,
                "scan_errors": [],
            }
            self.store.save_checkpoint(resume_checkpoint)
            self.data.runs.append(BackupRun(
                id=run_id, job_id=job.id, started_at=started_at, finished_at=None,
                snapshot_path="", status="Running",
            ))
            self.store.save(self.data)
        else:
            run_id = UUID(resume_checkpoint["run_id"])
            existing_run = next((run for run in self.data.runs if run.id == run_id), None)
            if existing_run is None:
                started_at = datetime.fromisoformat(resume_checkpoint["started_at"])
                self.data.runs.append(BackupRun(
                    id=run_id, job_id=job.id, started_at=started_at, finished_at=None,
                    snapshot_path=resume_checkpoint.get("snapshot_path", ""), status="Running",
                    copied_files=int(resume_checkpoint.get("copied_files", 0)),
                    failed_files=int(resume_checkpoint.get("failed_files", 0)),
                    copied_bytes=int(resume_checkpoint.get("copied_bytes", 0)),
                ))
            else:
                existing_run.status = "Running"
                existing_run.finished_at = None
                existing_run.snapshot_path = resume_checkpoint.get("snapshot_path", "")
                existing_run.copied_files = int(resume_checkpoint.get("copied_files", 0))
                existing_run.failed_files = int(resume_checkpoint.get("failed_files", 0))
                existing_run.copied_bytes = int(resume_checkpoint.get("copied_bytes", 0))
            self.store.save(self.data)
        self.active_job_ids.add(job.id)
        run_dialog = BackupRunDialog(self, job, resume_checkpoint, is_resume=is_resume)
        self.wait_window(run_dialog)
        self.active_job_ids.discard(job.id)
        if run_dialog.result:
            result = run_dialog.result
            existing_index = next(
                (index for index, run in enumerate(self.data.runs) if run.id == result.id),
                None,
            )
            if existing_index is None:
                self.data.runs.append(result)
            else:
                self.data.runs[existing_index] = result
            job.last_run_at = result.started_at
            job.last_run_status = result.status
            if job.schedule_enabled and job.daily_run_time:
                job.next_run_at = next_daily_run(job.daily_run_time)
            self._save_and_refresh(self.current_page)

    def resume_run(self, run: BackupRun) -> None:
        checkpoint = next(
            (item for item in self.store.load_checkpoints() if item.get("run_id") == str(run.id)),
            None,
        )
        if checkpoint is None:
            messagebox.showinfo("이어하기 불가", "이 기록에는 이어하기 체크포인트가 없습니다.", parent=self)
            return
        if not _has_backup_folder(checkpoint):
            messagebox.showinfo(
                "이어하기 불가", "기존 백업 폴더가 없거나 접근할 수 없습니다. 백업 작업에서 새로 시작하세요.",
                parent=self,
            )
            return
        job = next((item for item in self.data.jobs if item.id == run.job_id), None)
        if job is None:
            messagebox.showerror("작업 없음", "기록에 연결된 백업 작업을 찾을 수 없습니다.", parent=self)
            return
        self._run_job(job, checkpoint)

    def _selected_job(self) -> BackupJob | None:
        if self.jobs_tree is None or not self.jobs_tree.selection():
            return None
        selected_id = self.jobs_tree.selection()[0]
        return next((job for job in self.data.jobs if str(job.id) == selected_id), None)

    def open_snapshot(self, run: BackupRun) -> None:
        if not run.snapshot_path or not os.path.isdir(io_path(Path(run.snapshot_path))):
            messagebox.showerror("폴더 확인", "백업 폴더에 접근할 수 없습니다.", parent=self)
        else:
            os.startfile(run.snapshot_path)

    def open_log(self, run: BackupRun) -> None:
        LogDialog(self, run, next((job.name for job in self.data.jobs if job.id == run.job_id), "삭제된 작업"))

    def delete_run(self, run: BackupRun) -> None:
        if run.job_id in self.active_job_ids:
            messagebox.showinfo("백업 실행 중", "실행 중인 작업의 기록은 삭제할 수 없습니다.", parent=self)
            return
        if not messagebox.askyesno(
            "실행 기록 삭제", "선택한 실행 기록과 이어하기 정보를 삭제할까요?\n백업 파일과 로그는 그대로 남습니다.",
            parent=self,
        ):
            return

        old_runs = self.data.runs
        try:
            self.data.runs = [item for item in old_runs if item.id != run.id]
            self.store.save(self.data)
            try:
                self.store.delete_checkpoint(str(run.id))
            except OSError:
                self.data.runs = old_runs
                self.store.save(self.data)
                raise
        except OSError as error:
            self.data.runs = old_runs
            messagebox.showerror("삭제 오류", str(error), parent=self)
        self.navigate("실행 기록")

    def _save_and_refresh(
        self,
        page: str,
        schedule_job: BackupJob | None = None,
        removed_schedule_id: UUID | None = None,
    ) -> None:
        try:
            self.store.save(self.data)
        except Exception as exception:
            messagebox.showerror("저장 오류", f"변경 사항을 저장하지 못했습니다.\n{exception}", parent=self)
            return
        try:
            if removed_schedule_id:
                self.scheduler.remove(removed_schedule_id)
            elif schedule_job:
                self.scheduler.sync(schedule_job)
        except Exception as exception:
            messagebox.showerror("예약 등록 오류", f"작업 데이터는 저장했지만 예약 작업을 갱신하지 못했습니다.\n{exception}", parent=self)
        self.navigate(page)

    def _card(self, parent: tk.Widget, padding: tuple[int, int] = (14, 11)) -> tk.Frame:
        horizontal, vertical = padding
        return tk.Frame(
            parent, bg="white", highlightbackground=BORDER, highlightthickness=1,
            padx=horizontal, pady=vertical,
        )

    def _empty(self, parent: tk.Widget, title: str, detail: str) -> None:
        tk.Label(
            parent, text=title, bg="white", fg=TEXT,
            font=("Malgun Gothic", 11, "bold"),
        ).pack(anchor="center", pady=(24, 6))
        tk.Label(parent, text=detail, bg="white", fg=MUTED, wraplength=600).pack(anchor="center")

    def _tree(self, parent: tk.Widget, columns: tuple[str, ...], headings: tuple[str, ...]) -> ttk.Treeview:
        frame = tk.Frame(parent, bg="white")
        frame.pack(fill="both", expand=True)
        tree = ttk.Treeview(frame, columns=columns, show="headings", selectmode="browse")
        for column, heading in zip(columns, headings):
            tree.heading(column, text=heading)
            tree.column(column, width=130, minwidth=80, anchor="w", stretch=True)
        scrollbar = ttk.Scrollbar(frame, orient="vertical", command=tree.yview)
        tree.configure(yscrollcommand=scrollbar.set)
        tree.pack(side="left", fill="both", expand=True)
        scrollbar.pack(side="right", fill="y")
        return tree

    @staticmethod
    def _button(parent: tk.Widget, text: str, command, primary: bool = False, danger: bool = False) -> tk.Button:
        background = ACCENT if primary else "white"
        foreground = "white" if primary else DANGER if danger else TEXT
        return tk.Button(parent, text=text, command=command, bg=background, fg=foreground,
                         activebackground="#e9eff7", relief="flat", highlightbackground=BORDER,
                         highlightthickness=1, padx=10, pady=5, cursor="hand2")


class BackupStartDialog(tk.Toplevel):
    """Choose an unfinished run or start a separate backup."""

    def __init__(self, parent: BackupApplication, job: BackupJob, checkpoints: list[dict]) -> None:
        super().__init__(parent)
        self.withdraw()
        self.title(f"백업 실행 · {job.name}")
        self.transient(parent)
        self.resizable(False, False)
        self.confirmed = False
        self.checkpoint = None

        body = tk.Frame(self, bg=BG, padx=14, pady=12)
        body.pack(fill="both", expand=True)
        tk.Label(body, text="중단된 백업을 선택하거나 새로 시작하세요.", bg=BG, fg=TEXT).pack(anchor="w")
        rows = tk.Frame(body)
        rows.pack(fill="x", pady=8)
        runs = ttk.Treeview(rows, columns=("started", "progress", "state"), show="headings", selectmode="browse", height=min(len(checkpoints), 6))
        for column, heading, width in (("started", "시작 시각", 145), ("progress", "완성도", 150), ("state", "상태", 105)):
            runs.heading(column, text=heading)
            runs.column(column, width=width, minwidth=80, anchor="w")
        scrollbar = ttk.Scrollbar(rows, orient="vertical", command=runs.yview)
        runs.configure(yscrollcommand=scrollbar.set)
        runs.pack(side="left", fill="both", expand=True)
        scrollbar.pack(side="right", fill="y")
        for item in checkpoints:
            started = datetime.fromisoformat(item["started_at"])
            total = len(item.get("files", []))
            copied = int(item.get("copied_files", 0))
            progress = f"{copied:,}/{total:,}개 ({copied * 100 // total if total else 0}%)" if total else "파일 검색 전"
            state = "이어서 가능" if _has_backup_folder(item) else "폴더 없음"
            runs.insert("", "end", iid=str(item["run_id"]), values=(started.strftime("%y-%m-%d %H:%M:%S"), progress, state))

        def choose(checkpoint: dict | None) -> None:
            self.checkpoint = checkpoint
            self.confirmed = True
            self.destroy()

        def resume() -> None:
            selection = runs.selection()
            if selection:
                choose(next(item for item in checkpoints if item["run_id"] == selection[0]))

        actions = tk.Frame(body, bg=BG)
        actions.pack(anchor="e")
        BackupApplication._button(actions, "취소", self.destroy).pack(side="right")
        BackupApplication._button(actions, "새로 시작", lambda: choose(None)).pack(side="right", padx=6)
        resume_button = BackupApplication._button(actions, "이어서 실행", resume, primary=True)
        resume_button.configure(state="disabled")
        resume_button.pack(side="right")
        runs.bind("<<TreeviewSelect>>", lambda _: resume_button.configure(
            state="normal" if runs.selection() and _has_backup_folder(next(item for item in checkpoints if item["run_id"] == runs.selection()[0])) else "disabled"
        ))
        self.bind("<Escape>", lambda _: self.destroy())
        self.update_idletasks()
        left = parent.winfo_rootx() + (parent.winfo_width() - self.winfo_reqwidth()) // 2
        top = parent.winfo_rooty() + (parent.winfo_height() - self.winfo_reqheight()) // 2
        self.geometry(f"+{left}+{top}")
        self.deiconify()
        self.grab_set()
        runs.focus_set()


class JobDialog(tk.Toplevel):
    """Create or edit a job after validating the local source and UNC share."""

    def __init__(self, parent: BackupApplication, existing: BackupJob | None) -> None:
        super().__init__(parent)
        self.existing = existing
        self.result: BackupJob | None = None
        self.title("백업 작업 편집" if existing else "백업 작업 만들기")
        self.geometry("580x340")
        self.resizable(False, False)
        self.configure(bg=BG)
        self.transient(parent)
        self.grab_set()
        body = tk.Frame(self, bg=BG, padx=18, pady=12)
        body.pack(fill="both", expand=True)
        tk.Label(body, text="로컬 폴더를 대상 폴더의 날짜·시간별 백업 위치에 복사합니다.", bg=BG, fg=MUTED).pack(anchor="w", pady=(0, 8))
        self.name = tk.StringVar(value=existing.name if existing else "")
        self.source = tk.StringVar(value=existing.source_path if existing else "")
        self.share = tk.StringVar(value=existing.share_path if existing else "")
        self.schedule = tk.BooleanVar(value=existing.schedule_enabled if existing else False)
        default_time = existing.daily_run_time.strftime("%H:%M") if existing and existing.daily_run_time else "02:00"
        self.run_time = tk.StringVar(value=default_time)
        self._entry(body, "작업 이름", self.name)
        self._path_entry(body, "로컬 원본 폴더", self.source)
        self._path_entry(body, "대상 폴더", self.share)
        schedule_row = tk.Frame(body, bg=BG)
        schedule_row.pack(fill="x", pady=(6, 10))
        tk.Checkbutton(schedule_row, text="매일 지정 시각에 자동 백업", variable=self.schedule, bg=BG, fg=TEXT,
                       activebackground=BG, command=self._toggle_time).pack(side="left")
        tk.Label(schedule_row, text="실행 시각", bg=BG, fg=MUTED).pack(side="left", padx=(20, 8))
        self.time_entry = tk.Entry(schedule_row, textvariable=self.run_time, width=8)
        self.time_entry.pack(side="left")
        self._toggle_time()
        tk.Label(
            body,
            text="예약은 현재 로그인 계정으로 Windows 작업 스케줄러에 등록됩니다.",
            bg=BG,
            fg=MUTED,
            wraplength=600,
        ).pack(anchor="w", pady=(0, 10))
        buttons = tk.Frame(body, bg=BG)
        buttons.pack(side="bottom", anchor="e")
        BackupApplication._button(buttons, "취소", self.destroy).pack(side="right", padx=(8, 0))
        BackupApplication._button(buttons, "저장", self._save, primary=True).pack(side="right")
        self.bind("<Return>", lambda _event: self._save())
        self._center_over_parent(parent, 580, 340)

    def _center_over_parent(self, parent: BackupApplication, width: int, height: int) -> None:
        """Place this modal over its owner instead of at the screen's top-left."""
        parent.update_idletasks()
        self.update_idletasks()
        left = parent.winfo_rootx() + (parent.winfo_width() - width) // 2
        top = parent.winfo_rooty() + (parent.winfo_height() - height) // 2
        self.geometry(f"{width}x{height}+{left}+{top}")

    @staticmethod
    def _entry(parent: tk.Widget, label: str, value: tk.StringVar) -> None:
        tk.Label(parent, text=label, bg=BG, fg=TEXT, font=("Malgun Gothic", 9, "bold")).pack(anchor="w", pady=(5, 3))
        tk.Entry(parent, textvariable=value).pack(fill="x")

    def _path_entry(self, parent: tk.Widget, label: str, value: tk.StringVar) -> None:
        tk.Label(parent, text=label, bg=BG, fg=TEXT, font=("Malgun Gothic", 9, "bold")).pack(anchor="w", pady=(6, 3))
        row = tk.Frame(parent, bg=BG)
        row.pack(fill="x")
        tk.Entry(row, textvariable=value).pack(side="left", fill="x", expand=True, padx=(0, 8))
        tk.Button(row, text="찾아보기", command=lambda: self._browse(value), padx=9).pack(side="right")

    @staticmethod
    def _browse(value: tk.StringVar) -> None:
        selected = filedialog.askdirectory(title="폴더 선택", initialdir=value.get() or os.path.expanduser("~"))
        if selected:
            value.set(selected)

    def _toggle_time(self) -> None:
        self.time_entry.configure(state="normal" if self.schedule.get() else "disabled")

    def _save(self) -> None:
        name = self.name.get().strip()
        source_text = self.source.get().strip()
        share_text = self.share.get().strip()
        if not name or not source_text or not share_text:
            messagebox.showwarning("입력 확인", "작업 이름, 원본 폴더, 대상 폴더를 모두 입력하세요.", parent=self)
            return
        source = os.path.abspath(source_text)
        share = os.path.abspath(share_text)
        if source.startswith("\\\\") or not os.path.isdir(io_path(Path(source))):
            messagebox.showwarning("원본 폴더 확인", "원본은 존재하는 로컬 폴더를 선택하세요.", parent=self)
            return
        if not os.path.isdir(io_path(Path(share))):
            messagebox.showwarning(
                "대상 폴더 확인",
                "대상 폴더에 접근할 수 없습니다. 로컬 폴더 또는 인증된 네트워크 공유 경로와 권한을 확인하세요.",
                parent=self,
            )
            return
        try:
            with tempfile.NamedTemporaryFile(
                dir=io_path(Path(share)), prefix=".local-share-backup-check-", delete=False
            ) as probe:
                probe_path = probe.name
            os.unlink(io_path(Path(probe_path)))
        except OSError as exception:
            messagebox.showwarning(
                "대상 폴더 권한 확인",
                f"대상 폴더는 보이지만 백업 파일을 만들 권한이 없습니다.\n{exception}",
                parent=self,
            )
            return
        source_prefix = os.path.normcase(os.path.join(source, ""))
        if os.path.normcase(share) == os.path.normcase(source) or os.path.normcase(share).startswith(source_prefix):
            messagebox.showwarning("경로 확인", "백업 대상은 원본 폴더와 원본 내부 경로로 지정할 수 없습니다.", parent=self)
            return
        run_time = None
        if self.schedule.get():
            try:
                run_time = time.fromisoformat(self.run_time.get().strip())
            except ValueError:
                messagebox.showwarning("시각 확인", "실행 시각을 HH:MM 형식으로 입력하세요.", parent=self)
                return

        if self.existing:
            job = self.existing
            job.name = name
            job.source_path = source
            job.share_path = share
            job.schedule_enabled = self.schedule.get()
            job.daily_run_time = run_time
            job.next_run_at = next_daily_run(run_time) if run_time else None
        else:
            job = BackupJob(
                id=uuid4(), name=name, source_path=source, share_path=share,
                schedule_enabled=self.schedule.get(), daily_run_time=run_time,
                next_run_at=next_daily_run(run_time) if run_time else None,
            )
        self.result = job
        self.destroy()


class BackupRunDialog(tk.Toplevel):
    """Keep Tk widgets on the UI thread while the backup runs in a worker."""

    def __init__(
        self, parent: BackupApplication, job: BackupJob,
        resume_checkpoint: dict | None = None, *, is_resume: bool = False,
    ) -> None:
        super().__init__(parent)
        self.job = job
        self.resume_checkpoint = resume_checkpoint
        self.control = RunControl.create()
        self.events: queue.Queue[tuple[str, object]] = queue.Queue()
        self.result: BackupRun | None = None
        self.finished = False
        self.speed_clock = datetime.now()
        self.last_speed_bytes = 0
        self.bytes_per_second = 0.0
        self.title(f"백업 실행 · {job.name}")
        self.geometry("700x460")
        self.resizable(True, True)
        self.minsize(560, 350)
        self.configure(bg=BG)
        self.protocol("WM_DELETE_WINDOW", self._close)
        body = tk.Frame(self, bg=BG, padx=16, pady=12)
        body.pack(fill="both", expand=True)
        initial_status = "중단된 백업 이어서 실행 중..." if is_resume else "백업 준비 중..."
        self.status = tk.Label(body, text=initial_status, bg=BG, fg=TEXT, font=("Malgun Gothic", 11, "bold"))
        self.status.pack(anchor="w", pady=(0, 7))
        self.progress = ttk.Progressbar(body, mode="indeterminate", maximum=100)
        self.progress.pack(fill="x", pady=(0, 8))
        self.progress.start(12)
        self.counts = tk.Label(body, text="파일 목록을 확인하고 있습니다.", bg=BG, fg=MUTED)
        self.counts.pack(anchor="w", pady=(0, 8))
        self.current_file = tk.Label(body, text="현재 파일: 준비 중", bg=BG, fg=TEXT, anchor="w")
        self.current_file.pack(fill="x", pady=(0, 8))
        tk.Label(
            body, text="실시간 상세 로그", bg=BG, fg=MUTED,
            font=("Malgun Gothic", 8, "bold"),
        ).pack(anchor="w", pady=(0, 5))
        log_frame = tk.Frame(body, bg="white")
        log_frame.pack(fill="both", expand=True)
        self.log = tk.Text(log_frame, height=12, wrap="none", state="disabled", bg="white", fg=TEXT)
        scrollbar = ttk.Scrollbar(log_frame, orient="vertical", command=self.log.yview)
        self.log.configure(yscrollcommand=scrollbar.set)
        self.log.pack(side="left", fill="both", expand=True)
        scrollbar.pack(side="right", fill="y")
        footer = tk.Frame(body, bg=BG)
        footer.pack(fill="x", pady=(8, 0))
        self.minimize_button = BackupApplication._button(
            footer, "최소화", lambda: self.after_idle(lambda: self.state("iconic"))
        )
        self.minimize_button.pack(side="right", padx=(8, 0))
        self.stop_button = BackupApplication._button(footer, "중지", self.control.stop)
        self.stop_button.pack(side="right", padx=(8, 0))
        self.pause_button = BackupApplication._button(footer, "일시 중지", self._toggle_pause, primary=True)
        self.pause_button.pack(side="right")

        self._center_over_parent(parent)
        threading.Thread(target=self._worker, daemon=True).start()
        self.after(100, self._poll)

    def _center_over_parent(self, parent: BackupApplication) -> None:
        """Place the progress window in the visible area around its main window."""
        parent.update_idletasks()
        self.update_idletasks()
        width = self.winfo_width()
        height = self.winfo_height()
        screen_width = self.winfo_screenwidth()
        screen_height = self.winfo_screenheight()
        left = parent.winfo_rootx() + (parent.winfo_width() - width) // 2
        top = parent.winfo_rooty() + (parent.winfo_height() - height) // 2
        left = max(0, min(left, screen_width - width))
        top = max(0, min(top, screen_height - height))
        self.geometry(f"{width}x{height}+{left}+{top}")

    def _worker(self) -> None:
        # Queue events so the worker never touches Tk widgets directly.
        try:
            result = run_backup(
                self.job,
                self.control,
                lambda progress: self.events.put(("progress", progress)),
                self.resume_checkpoint,
            )
        except Exception as error:
            checkpoint = self.resume_checkpoint or {}
            now = datetime.now()
            result = BackupRun(
                id=UUID(checkpoint["run_id"]) if checkpoint else uuid4(),
                job_id=self.job.id,
                started_at=datetime.fromisoformat(checkpoint["started_at"]) if checkpoint else now,
                finished_at=now, status="Failed", snapshot_path=checkpoint.get("snapshot_path", ""),
                failed_files=1, errors=[str(error)],
            )
        self.events.put(("done", result))

    def _poll(self) -> None:
        for _ in range(200):
            try:
                kind, payload = self.events.get_nowait()
            except queue.Empty:
                break
            if kind == "progress":
                self._update_progress(payload)
            else:
                self._finish(payload)
                return
        self.after(25, self._poll)

    def _update_progress(self, progress: dict) -> None:
        phase = progress["phase"]
        if phase == "scan":
            self.progress.stop()
            self.progress.configure(mode="determinate", value=0)
            self.append_log("INFO", f"파일 검색 완료: {progress['files']:,}개 파일, {progress['bytes']:,}바이트")
            self.counts.configure(text="파일 검색 완료 · 백업 준비 중")
            return
        if phase == "retry":
            self.append_log("WARN", f"복사 재시도 {progress['attempt']}: {progress['file']} — {progress['error']}")
            self.current_file.configure(text=f"복사 재시도 중: {progress['file']}")
            self.status.configure(text="파일 복사 재시도 중...")
            return

        if progress["total_bytes"]:
            percent = progress["copied_bytes"] * 100 / progress["total_bytes"]
        elif progress["total_files"]:
            percent = progress["completed_files"] * 100 / progress["total_files"]
        else:
            percent = 0
        now = datetime.now()
        elapsed = (now - self.speed_clock).total_seconds()
        if elapsed >= 0.5:
            self.bytes_per_second = (progress["copied_bytes"] - self.last_speed_bytes) / elapsed
            self.last_speed_bytes = progress["copied_bytes"]
            self.speed_clock = now
        self.progress.configure(value=percent)
        counts_text = (
            f"{percent:.1f}%  ·  파일 {progress['completed_files']:,}/{progress['total_files']:,}  ·  "
            f"실패 {progress['failed_files']}  ·  {_format_size(progress['copied_bytes'])} / "
            f"{_format_size(progress['total_bytes'])}  ·  {_format_size(int(self.bytes_per_second))}/초"
        )
        self.counts.configure(text=counts_text)
        file_status = "복사본 확인 · 건너뜀" if progress.get("resumed") else "현재 파일"
        self.current_file.configure(text=f"{file_status}: {progress['file']}")
        self.status.configure(text="일시 중지됨" if self.control.paused else "백업 중...")
        if phase == "file_done":
            level = "INFO" if progress["success"] else "ERROR"
            detail = "완료" if progress["success"] else "실패"
            if progress.get("resumed"):
                detail = file_status
            self.append_log(level, f"{detail}: {progress['file']}")

    def _toggle_pause(self) -> None:
        if self.control.paused:
            self.control.resume()
            self.pause_button.configure(text="일시 중지")
            self.status.configure(text="백업 중...")
        else:
            self.control.pause()
            self.pause_button.configure(text="재개")
            self.status.configure(text="일시 중지됨 (현재 파일이 끝나면 멈춥니다)")

    def append_log(self, level: str, message: str) -> None:
        self.log.configure(state="normal")
        self.log.insert("end", f"{datetime.now():%H:%M:%S}  [{level}]  {message}\n")
        if int(self.log.index("end-1c").split(".")[0]) > 800:
            self.log.delete("1.0", "200.0")
        self.log.see("end")
        self.log.configure(state="disabled")

    def _finish(self, result: BackupRun) -> None:
        self.progress.stop()
        self.result = result
        self.finished = True
        self.pause_button.configure(state="disabled")
        self.stop_button.configure(text="닫기", command=self.destroy)
        status_messages = {
            "Completed": "백업이 완료되었습니다.",
            "CompletedWithErrors": "일부 파일을 복사하지 못했습니다.",
            "Stopped": "백업을 중지했습니다.",
            "Failed": "백업을 시작하지 못했습니다.",
        }
        status_color = (
            SUCCESS if result.status == "Completed"
            else DANGER if result.status in {"Failed", "CompletedWithErrors"}
            else MUTED
        )
        self.status.configure(text=status_messages.get(result.status, result.status), fg=status_color)
        if result.status in {"Completed", "CompletedWithErrors"}:
            self.progress.configure(value=100)
        location = f"백업 위치: {result.snapshot_path}" if result.snapshot_path else "백업 폴더를 만들지 못했습니다."
        self.current_file.configure(text=location)
        self.counts.configure(
            text=f"복사 {result.copied_files:,}개  ·  실패 {result.failed_files:,}개  ·  "
                 f"{_format_size(result.copied_bytes)}"
        )
        for error in result.errors[:100]:
            self.append_log("ERROR", error)
        self.append_log("INFO", f"상세 로그 저장 위치: {result.log_path}")

    def _close(self) -> None:
        if self.finished:
            self.destroy()
        else:
            self.control.stop()
            self.status.configure(text="현재 파일을 정리한 뒤 중지합니다...")


class LogDialog(tk.Toplevel):
    """Read-only view of a run's saved detail log and recorded errors."""

    def __init__(self, parent: BackupApplication, run: BackupRun, job_name: str) -> None:
        super().__init__(parent)
        self.title(f"상세 로그 · {job_name}")
        self.geometry("800x480")
        self.minsize(620, 360)
        self.configure(bg=BG)
        self.transient(parent)
        self.grab_set()
        heading = (
            f"{run.started_at:%Y-%m-%d %H:%M:%S}  ·  {STATUS_TEXT.get(run.status, run.status)}  ·  "
            f"복사 {run.copied_files:,}개 / 실패 {run.failed_files:,}개"
        )
        tk.Label(self, text=heading, bg=BG, fg=TEXT, anchor="w", padx=12, pady=7).pack(fill="x")
        frame = tk.Frame(self, bg=BG, padx=12)
        frame.pack(fill="both", expand=True)
        log = tk.Text(frame, wrap="none", state="normal", bg="white", fg=TEXT)
        scrollbar = ttk.Scrollbar(frame, orient="vertical", command=log.yview)
        log.configure(yscrollcommand=scrollbar.set)
        try:
            if run.log_path and os.path.isfile(run.log_path):
                with open(run.log_path, "r", encoding="utf-8-sig") as stream:
                    log.insert("1.0", stream.read())
            else:
                log.insert("1.0", "이 실행의 상세 로그 파일을 찾을 수 없습니다.\n")
        except OSError as exception:
            log.insert("1.0", f"상세 로그를 읽지 못했습니다: {exception}")
        if run.errors:
            log.insert("end", "\n--- 실행 기록의 오류 목록 ---\n" + "\n".join(run.errors))
        log.configure(state="disabled")
        log.pack(side="left", fill="both", expand=True)
        scrollbar.pack(side="right", fill="y")
        tk.Button(
            self, text="닫기", command=self.destroy, bg=ACCENT, fg="white",
            relief="flat", padx=18, pady=6,
        ).pack(anchor="e", padx=14, pady=12)


def _history_percent(status: str, copied: int, total: int | None) -> int | None:
    if status == "Completed":
        return 100
    return max(0, min(100, copied * 100 // total)) if total else None


def _has_backup_folder(checkpoint: dict) -> bool:
    path = checkpoint.get("snapshot_path")
    return bool(path and os.path.isdir(io_path(Path(path))))


def _format_date(value: datetime | None) -> str:
    return value.strftime("%Y-%m-%d %H:%M") if value else "—"


def _format_size(value: int) -> str:
    size = float(value)
    units = ("B", "KB", "MB", "GB", "TB")
    unit = 0
    while size >= 1024 and unit < len(units) - 1:
        size /= 1024
        unit += 1
    return f"{size:.2f} {units[unit]}".replace(".00", "")

