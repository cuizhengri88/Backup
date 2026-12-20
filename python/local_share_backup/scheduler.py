"""Register and run daily backups through the current Windows user session."""

from __future__ import annotations

import subprocess
import sys
from datetime import datetime
from pathlib import Path
from uuid import UUID, uuid4

from .models import BackupJob, BackupRun, next_daily_run
from .storage import BackupDataStore


class WindowsTaskScheduler:
    """Thin wrapper around schtasks.exe using the same logged-in user account."""

    def sync(self, job: BackupJob) -> None:
        if not job.schedule_enabled or job.daily_run_time is None:
            self.remove(job.id)
            return

        if getattr(sys, "frozen", False):
            # In a packaged build, the app executable is also the scheduled-job host.
            command = f'"{sys.executable}" --run-job {job.id}'
        else:
            python_path = Path(sys.executable)
            pythonw_path = python_path.with_name("pythonw.exe")
            interpreter = pythonw_path if pythonw_path.exists() else python_path
            entry_point = Path(__file__).resolve().with_name("main.py")
            command = f'"{interpreter}" "{entry_point}" --run-job {job.id}'
        task_name = self._task_name(job.id)
        self._run([
            "/Create", "/F", "/SC", "DAILY",
            "/ST", job.daily_run_time.strftime("%H:%M"),
            "/TN", task_name,
            "/TR", command,
            "/IT",
        ])

    def remove(self, job_id: UUID) -> None:
        task_name = self._task_name(job_id)
        query = self._run(["/Query", "/TN", task_name], allow_failure=True)
        if query.returncode == 0:
            self._run(["/Delete", "/F", "/TN", task_name])

    @staticmethod
    def _task_name(job_id: UUID) -> str:
        return "LocalShareBackup_" + str(job_id).replace("-", "")

    @staticmethod
    def _run(arguments: list[str], allow_failure: bool = False) -> subprocess.CompletedProcess[str]:
        result = subprocess.run(
            ["schtasks.exe", *arguments],
            capture_output=True,
            text=True,
            encoding="mbcs",
            errors="replace",
            timeout=25,
            check=False,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        if result.returncode != 0 and not allow_failure:
            details = result.stderr.strip() or result.stdout.strip() or "Windows 작업 스케줄러가 오류를 반환했습니다."
            raise RuntimeError(details)
        return result


def run_scheduled_job(data_store: BackupDataStore, job_id: UUID) -> int:
    """Execute one due job without opening the desktop UI and persist its result."""
    data = data_store.load()
    job = next((item for item in data.jobs if str(item.id) == str(job_id) and item.schedule_enabled), None)
    if job is None:
        return 0

    from .backup import RunControl, run_backup

    run_id = uuid4()
    started_at = datetime.now()
    checkpoint = {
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
    data_store.save_checkpoint(checkpoint)
    data.runs.append(BackupRun(
        id=run_id, job_id=job.id, started_at=started_at, finished_at=None,
        snapshot_path="", status="Running",
    ))
    data_store.save(data)
    result = run_backup(job, RunControl.create(), lambda _progress: None, checkpoint)
    existing_index = next((index for index, run in enumerate(data.runs) if run.id == result.id), None)
    if existing_index is None:
        data.runs.append(result)
    else:
        data.runs[existing_index] = result
    job.last_run_at = result.started_at
    job.last_run_status = result.status
    if job.daily_run_time:
        job.next_run_at = next_daily_run(job.daily_run_time, datetime.now())
    data_store.save(data)
    return 0 if result.status in {"Completed", "CompletedWithErrors"} else 1

