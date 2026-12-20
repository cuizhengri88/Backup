"""JSON persistence and per-run text logs in the shared LocalAppData folder."""

from __future__ import annotations

import json
import os
from datetime import datetime
from pathlib import Path

from .models import BackupData


def data_directory() -> Path:
    local_app_data = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
    return local_app_data / "LocalShareBackup"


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
    """Append a timestamped detail log for one backup run."""

    def __init__(self, job_id: str, started_at: datetime) -> None:
        logs_directory = data_directory() / "Logs"
        logs_directory.mkdir(parents=True, exist_ok=True)
        base_name = f"{job_id.replace('-', '')}_{started_at:%Y%m%d_%H%M%S}"
        self.path = logs_directory / f"{base_name}.log"
        suffix = 1
        while self.path.exists():
            self.path = logs_directory / f"{base_name}_{suffix:02d}.log"
            suffix += 1
        self._stream = self.path.open("x", encoding="utf-8", newline="\n")

    def write(self, level: str, message: str) -> None:
        self._stream.write(f"{datetime.now():%Y-%m-%d %H:%M:%S.%f}\t{level}\t{message}\n")
        self._stream.flush()

    def close(self) -> None:
        self._stream.close()


def _format_datetime(value: datetime | None) -> str | None:
    return value.isoformat(timespec="microseconds") if value else None

