"""JSON persistence and per-run text logs in the shared LocalAppData folder."""

from __future__ import annotations

import json
import os
import sys
from datetime import datetime
from pathlib import Path

from .models import BackupData


def data_directory() -> Path:
    local_app_data = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
    return local_app_data / "LocalShareBackup"


def log_directory() -> Path:
    """Store logs beside the installed app or source tree, not in user data."""
    if getattr(sys, "frozen", False):
        application_directory = Path(sys.executable).resolve().parent
    else:
        application_directory = Path(__file__).resolve().parents[1]
    return application_directory / "Logs"


def daily_log_path(prefix: str, timestamp: datetime | None = None) -> Path:
    """Return ``Logs/YYYY/MM/prefix-YYYY-MM-DD.log`` and create its folders."""
    current = timestamp or datetime.now()
    directory = log_directory() / f"{current:%Y}" / f"{current:%m}"
    directory.mkdir(parents=True, exist_ok=True)
    return directory / f"{prefix}-{current:%Y-%m-%d}.log"


class BackupDataStore:
    """Read and atomically replace the data file used by both app versions."""

    def __init__(self) -> None:
        self.directory = data_directory()
        self.directory.mkdir(parents=True, exist_ok=True)
        self.path = self.directory / "backup-data.json"

    def load(self) -> BackupData:
        if not self.path.exists():
            return BackupData()
        try:
            with self.path.open("r", encoding="utf-8-sig") as stream:
                return BackupData.from_json(json.load(stream))
        except (json.JSONDecodeError, ValueError, TypeError):
            # Keep malformed data for recovery instead of silently overwriting it.
            damaged_path = self.path.with_name(
                f"{self.path.name}.corrupt-{datetime.now():%Y%m%d-%H%M%S}"
            )
            self.path.replace(damaged_path)
            return BackupData()

    def save(self, data: BackupData) -> None:
        # Write in the same directory so replace stays atomic on the local volume.
        temporary_path = self.path.with_suffix(".json.tmp")
        payload = {
            "Jobs": [
                {
                    "Id": str(job.id),
                    "Name": job.name,
                    "SourcePath": job.source_path,
                    "SharePath": job.share_path,
                    "IsEnabled": job.is_enabled,
                    "ScheduleEnabled": job.schedule_enabled,
                    "DailyRunTime": job.daily_run_time.isoformat() if job.daily_run_time else None,
                    "NextRunAt": _format_datetime(job.next_run_at),
                    "LastRunAt": _format_datetime(job.last_run_at),
                    "LastRunStatus": job.last_run_status,
                }
                for job in data.jobs
            ],
            "Runs": [
                {
                    "Id": str(run.id),
                    "JobId": str(run.job_id),
                    "StartedAt": _format_datetime(run.started_at),
                    "FinishedAt": _format_datetime(run.finished_at),
                    "SnapshotPath": run.snapshot_path,
                    "Status": run.status,
                    "CopiedFiles": run.copied_files,
                    "FailedFiles": run.failed_files,
                    "CopiedBytes": run.copied_bytes,
                    "Errors": run.errors,
                    "LogPath": run.log_path,
                }
                for run in data.runs
            ],
        }
        with temporary_path.open("w", encoding="utf-8", newline="\n") as stream:
            json.dump(payload, stream, ensure_ascii=False, indent=2)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary_path, self.path)


class BackupRunLogger:
    """Append one run's entries to the daily backup log."""

    def __init__(self, job_id: str, started_at: datetime) -> None:
        self.path = daily_log_path("backup", started_at)
        self._stream = self.path.open("a", encoding="utf-8", newline="\n")
        self.write("INFO", f"실행 ID: {job_id}")

    def write(self, level: str, message: str) -> None:
        self._stream.write(f"{datetime.now():%Y-%m-%d %H:%M:%S.%f}\t{level}\t{message}\n")
        self._stream.flush()

    def close(self) -> None:
        self._stream.close()


def _format_datetime(value: datetime | None) -> str | None:
    return value.isoformat(timespec="microseconds") if value else None

