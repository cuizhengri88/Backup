"""Data objects shared with the C# app through backup-data.json."""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from datetime import datetime, time, timedelta
from typing import Any
from uuid import UUID, uuid4


@dataclass
class BackupJob:
    """One source folder, network destination, and optional daily schedule."""

    id: UUID
    name: str
    source_path: str
    share_path: str
    is_enabled: bool = True
    schedule_enabled: bool = False
    daily_run_time: time | None = None
    next_run_at: datetime | None = None
    last_run_at: datetime | None = None
    last_run_status: str = "None"

    @classmethod
    def from_json(cls, value: dict[str, Any]) -> BackupJob:
        return cls(
            id=UUID(str(_get(value, "Id", "id", default=uuid4()))),
            name=str(_get(value, "Name", "name", default="")),
            source_path=str(_get(value, "SourcePath", "sourcePath", default="")),
            share_path=str(_get(value, "SharePath", "sharePath", default="")),
            is_enabled=bool(_get(value, "IsEnabled", "isEnabled", default=True)),
            schedule_enabled=bool(_get(value, "ScheduleEnabled", "scheduleEnabled", default=False)),
            daily_run_time=_parse_time(_get(value, "DailyRunTime", "dailyRunTime")),
            next_run_at=_parse_datetime(_get(value, "NextRunAt", "nextRunAt")),
            last_run_at=_parse_datetime(_get(value, "LastRunAt", "lastRunAt")),
            last_run_status=str(_get(value, "LastRunStatus", "lastRunStatus", default="None")),
        )


@dataclass
class BackupRun:
    """Summary of one full snapshot copy and its detailed log."""

    id: UUID
    job_id: UUID
    started_at: datetime
    finished_at: datetime | None
    snapshot_path: str
    status: str
    copied_files: int = 0
    failed_files: int = 0
    copied_bytes: int = 0
    errors: list[str] = field(default_factory=list)
    log_path: str = ""
    total_files: int | None = None

    @classmethod
    def from_json(cls, value: dict[str, Any]) -> BackupRun:
        return cls(
            id=UUID(str(_get(value, "Id", "id", default=uuid4()))),
            job_id=UUID(str(_get(value, "JobId", "jobId", default=uuid4()))),
            started_at=_parse_datetime(_get(value, "StartedAt", "startedAt")) or datetime.now(),
            finished_at=_parse_datetime(_get(value, "FinishedAt", "finishedAt")),
            snapshot_path=str(_get(value, "SnapshotPath", "snapshotPath", default="")),
            status=str(_get(value, "Status", "status", default="Failed")),
            copied_files=int(_get(value, "CopiedFiles", "copiedFiles", default=0)),
            failed_files=int(_get(value, "FailedFiles", "failedFiles", default=0)),
            copied_bytes=int(_get(value, "CopiedBytes", "copiedBytes", default=0)),
            errors=list(_get(value, "Errors", "errors", default=[]) or []),
            log_path=str(_get(value, "LogPath", "logPath", default="")),
            total_files=_get(value, "TotalFiles", "totalFiles"),
        )


@dataclass
class BackupData:
    jobs: list[BackupJob] = field(default_factory=list)
    runs: list[BackupRun] = field(default_factory=list)

    @classmethod
    def from_json(cls, value: dict[str, Any]) -> BackupData:
        if not isinstance(value, dict):
            raise TypeError("백업 데이터의 최상위 값은 객체여야 합니다.")
        jobs = _get(value, "Jobs", "jobs", default=[]) or []
        runs = _get(value, "Runs", "runs", default=[]) or []
        if not all(isinstance(item, dict) for item in [*jobs, *runs]):
            raise TypeError("작업과 실행 기록은 JSON 객체여야 합니다.")
        return cls(
            jobs=[BackupJob.from_json(item) for item in jobs],
            runs=[BackupRun.from_json(item) for item in runs],
        )


def _get(value: dict[str, Any], primary: str, alternate: str, default: Any = None) -> Any:
    return value.get(primary, value.get(alternate, default))


def _parse_datetime(value: Any) -> datetime | None:
    if not value:
        return None
    return datetime.fromisoformat(_trim_fractional_seconds(str(value).replace("Z", "+00:00"))).replace(tzinfo=None)


def _parse_time(value: Any) -> time | None:
    if not value:
        return None
    return time.fromisoformat(_trim_fractional_seconds(str(value)))


def _trim_fractional_seconds(value: str) -> str:
    """Normalize .NET's seven tick digits for Python versions accepting six."""
    match = re.search(r"\.(\d+)(?=Z|[+-]\d{2}:\d{2}|$)", value)
    if match is None or len(match.group(1)) <= 6:
        return value
    fraction = match.group(1)[:6]
    return value[:match.start(1)] + fraction + value[match.end(1):]


def next_daily_run(run_time: time, now: datetime | None = None) -> datetime:
    """Return the next local occurrence, always strictly after ``now``."""
    current = now or datetime.now()
    candidate = datetime.combine(current.date(), run_time)
    return candidate if candidate > current else candidate + timedelta(days=1)


