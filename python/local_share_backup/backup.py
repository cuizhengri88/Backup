"""Snapshot copying, retry handling, and cooperative pause/stop control."""

from __future__ import annotations

import os
import re
import stat
import threading
import time as time_module
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from uuid import UUID, uuid4

from .models import BackupJob, BackupRun
from .storage import BackupDataStore, BackupRunLogger

BUFFER_SIZE = 1024 * 1024
RETRY_COUNT = 3


@dataclass
class RunControl:
    """Thread-safe signals shared by the Tk UI and the copy worker."""

    stop_event: threading.Event
    condition: threading.Condition
    paused: bool = False

    @classmethod
    def create(cls) -> RunControl:
        return cls(threading.Event(), threading.Condition())

    def pause(self) -> None:
        with self.condition:
            self.paused = True

    def resume(self) -> None:
        with self.condition:
            self.paused = False
            self.condition.notify_all()

    def stop(self) -> None:
        self.stop_event.set()
        self.resume()

    def checkpoint(self) -> None:
        with self.condition:
            while self.paused and not self.stop_event.is_set():
                self.condition.wait(0.25)
        if self.stop_event.is_set():
            raise BackupStopped()


class BackupStopped(Exception):
    pass


def run_backup(job: BackupJob, control: RunControl, report, resume_checkpoint: dict | None = None) -> BackupRun:
    started_at = (
        datetime.fromisoformat(resume_checkpoint["started_at"])
        if resume_checkpoint else datetime.now()
    )
    run_id = UUID(resume_checkpoint["run_id"]) if resume_checkpoint else uuid4()
    copied_files = 0
    copied_bytes = 0
    errors: list[str] = []
    snapshot_path = ""
    total_files = None
    store = BackupDataStore()
    last_saved_at = time_module.monotonic()
    progress_pending = False

    def save_progress(force: bool = False) -> None:
        nonlocal last_saved_at, progress_pending
        now = time_module.monotonic()
        if progress_pending and (force or now - last_saved_at >= 1):
            store.save_checkpoint_progress(str(run_id), copied_files, len(errors), copied_bytes)
            last_saved_at = now
            progress_pending = False
    try:
        logger = BackupRunLogger(str(job.id), started_at)
    except OSError as exception:
        return BackupRun(
            id=run_id, job_id=job.id, started_at=started_at, finished_at=datetime.now(),
            snapshot_path="", status="Failed", failed_files=1,
            errors=[f"상세 로그를 만들지 못했습니다: {exception}"],
        )

    try:
        logger.write("INFO", f"백업 시작: {job.name}")
        source = Path(os.path.abspath(job.source_path))
        share = Path(os.path.abspath(job.share_path))
        if not os.path.isdir(_io_path(source)):
            raise NotADirectoryError(f"원본 폴더가 아닙니다: {source}")

        has_saved_snapshot = bool(resume_checkpoint and resume_checkpoint.get("snapshot_path"))
        if has_saved_snapshot:
            if str(job.id) != resume_checkpoint["job_id"]:
                raise ValueError("저장된 이어하기 정보와 백업 작업이 일치하지 않습니다.")
            snapshot = Path(resume_checkpoint["snapshot_path"])
            if not os.path.isdir(_io_path(snapshot)):
                raise FileNotFoundError(f"이어서 저장할 백업 폴더를 찾을 수 없습니다: {snapshot}")
            directories = [Path(item) for item in resume_checkpoint["directories"]]
            files = [Path(item) for item in resume_checkpoint["files"]]
            total_bytes = int(resume_checkpoint["total_bytes"])
            errors.extend(resume_checkpoint.get("scan_errors", []))
            logger.write("INFO", f"중단된 백업 이어하기: {snapshot}")
        else:
            job_folder = share / _safe_folder_name(job.name)
            date_folder = job_folder / started_at.strftime("%Y-%m-%d")
            os.makedirs(_io_path(date_folder), exist_ok=True)
            snapshot = _create_snapshot_folder(date_folder, started_at)
            os.mkdir(_io_path(snapshot))
            directories, files = [], []
            total_bytes = 0
        snapshot_path = str(snapshot)
        logger.write("INFO", f"백업 폴더: {snapshot}")

        if not has_saved_snapshot:
            # Save the source manifest so a restarted app can continue this snapshot.
            directories, files = _enumerate_source(source, errors, control)
            total_bytes = _get_total_bytes(files, errors)
            resume_checkpoint = {
                "job_id": str(job.id),
                "run_id": str(run_id),
                "started_at": started_at.isoformat(timespec="microseconds"),
                "snapshot_path": str(snapshot),
                "source_path": str(source),
                "directories": [str(item) for item in directories],
                "files": [str(item) for item in files],
                "total_bytes": total_bytes,
                "scan_errors": errors.copy(),
            }
            store.save_checkpoint(resume_checkpoint)
        total_files = len(files)
        for error in errors:
            logger.write("WARN", error)
        report({"phase": "scan", "files": len(files), "bytes": total_bytes, "errors": len(errors)})
        prepared_directories = {snapshot}
        for index, source_file in enumerate(files):
            control.checkpoint()
            relative_path = source_file.relative_to(source)
            target_file = snapshot / relative_path
            existing_bytes = _completed_copy_size(source_file, target_file) if has_saved_snapshot else None
            if existing_bytes is not None:
                copied_files += 1
                copied_bytes += existing_bytes
                progress_pending = True
                save_progress()
                report({
                    "phase": "file_done", "file": str(relative_path), "completed_files": index + 1,
                    "total_files": len(files), "copied_bytes": copied_bytes, "total_bytes": total_bytes,
                    "failed_files": len(errors), "success": True, "resumed": True,
                })
                continue
            if target_file.parent not in prepared_directories:
                os.makedirs(_io_path(target_file.parent), exist_ok=True)
                prepared_directories.add(target_file.parent)
            logger.write("INFO", f"파일 복사 시작: {relative_path}")
            copied = False
            for attempt in range(1, RETRY_COUNT + 1):
                control.checkpoint()
                try:
                    file_bytes = _copy_file(
                        source_file,
                        target_file,
                        control,
                        lambda current, rel=relative_path, idx=index: report({
                            "phase": "copy", "file": str(rel), "file_index": idx,
                            "completed_files": copied_files, "total_files": len(files),
                            "copied_bytes": copied_bytes + current, "total_bytes": total_bytes,
                            "failed_files": len(errors),
                        }),
                    )
                    copied_bytes += file_bytes
                    copied_files += 1
                    copied = True
                    logger.write("INFO", f"파일 복사 완료: {relative_path} ({file_bytes:,}바이트)")
                    break
                except BackupStopped:
                    raise
                except Exception as exception:
                    if attempt < RETRY_COUNT:
                        logger.write("WARN", f"복사 재시도 {attempt}/{RETRY_COUNT - 1}: {relative_path} — {exception}")
                        report({
                            "phase": "retry",
                            "file": str(relative_path),
                            "attempt": attempt,
                            "error": str(exception),
                        })
                        for _ in range(20):
                            control.checkpoint()
                            time_module.sleep(0.1)
                    else:
                        error = f"{relative_path}: {exception}"
                        errors.append(error)
                        logger.write("ERROR", f"파일 복사 실패: {error}")

            report({
                "phase": "file_done", "file": str(relative_path), "completed_files": index + 1,
                "total_files": len(files), "copied_bytes": copied_bytes, "total_bytes": total_bytes,
                "failed_files": len(errors), "success": copied,
            })
            progress_pending = True
            save_progress()

        # Preserve empty source folders without making copies wait for an upfront directory pass.
        for directory in directories:
            control.checkpoint()
            target_directory = snapshot / directory.relative_to(source)
            if target_directory not in prepared_directories:
                os.makedirs(_io_path(target_directory), exist_ok=True)

        status = "CompletedWithErrors" if errors else "Completed"
        logger.write("WARN" if errors else "INFO", f"백업 종료: {status}, 성공 {copied_files:,}개, 실패 {len(errors):,}개")
        if status in {"Completed", "CompletedWithErrors"}:
            store.delete_checkpoint(str(run_id))
    except BackupStopped:
        status = "Stopped"
        try:
            save_progress(force=True)
        except OSError as exception:
            errors.append(f"진행 기록 저장 실패: {exception}")
        logger.write("WARN", f"백업 중지: 성공 {copied_files:,}개, 실패 {len(errors):,}개")
    except Exception as exception:
        status = "Failed"
        errors.append(str(exception))
        logger.write("ERROR", f"백업 중단 오류: {exception}")
    finally:
        logger.close()

    return BackupRun(
        id=run_id, job_id=job.id, started_at=started_at, finished_at=datetime.now(),
        snapshot_path=snapshot_path, status=status, copied_files=copied_files,
        failed_files=len(errors), copied_bytes=copied_bytes, errors=errors, log_path=str(logger.path),
        total_files=total_files,
    )


def _enumerate_source(source: Path, errors: list[str], control: RunControl) -> tuple[list[Path], list[Path]]:
    directories: list[Path] = []
    files: list[Path] = []
    pending = [source]
    while pending:
        control.checkpoint()
        current = pending.pop()
        try:
            entries = list(os.scandir(_io_path(current)))
        except OSError as exception:
            if current == source:
                raise
            errors.append(f"{current.relative_to(source)}: {exception}")
            continue

        for entry in entries:
            control.checkpoint()
            path = _from_io_path(Path(entry.path))
            try:
                details = entry.stat(follow_symlinks=False)
                reparse_flag = getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0x400)
                if entry.is_symlink() or getattr(details, "st_file_attributes", 0) & reparse_flag:
                    errors.append(f"{path.relative_to(source)}: 링크 폴더/파일은 건너뛰었습니다.")
                elif entry.is_dir(follow_symlinks=False):
                    directories.append(path)
                    pending.append(path)
                elif entry.is_file(follow_symlinks=False):
                    files.append(path)
            except OSError as exception:
                errors.append(f"{path.relative_to(source)}: {exception}")

    sorted_directories = sorted(directories, key=lambda item: str(item).casefold())
    sorted_files = sorted(files, key=lambda item: str(item).casefold())
    return sorted_directories, sorted_files


def _copy_file(source: Path, target: Path, control: RunControl, report) -> int:
    """Copy to a temporary sibling, validate the source, then publish atomically."""
    temporary = target.with_name(target.name + ".lbackup-partial")
    before = os.stat(_io_path(source))
    copied = 0
    last_reported_at = 0.0
    try:
        with open(_io_path(source), "rb") as source_stream, open(_io_path(temporary), "wb") as target_stream:
            while True:
                control.checkpoint()
                chunk = source_stream.read(BUFFER_SIZE)
                if not chunk:
                    break
                target_stream.write(chunk)
                copied += len(chunk)
                now = time_module.monotonic()
                if now - last_reported_at >= 0.1 or copied == before.st_size:
                    report(copied)
                    last_reported_at = now
            target_stream.flush()
            os.fsync(target_stream.fileno())

        after = os.stat(_io_path(source))
        if copied != before.st_size or after.st_size != before.st_size or after.st_mtime_ns != before.st_mtime_ns:
            raise OSError("복사하는 동안 원본 파일이 변경되었습니다.")
        os.utime(_io_path(temporary), ns=(before.st_atime_ns, before.st_mtime_ns))
        os.replace(_io_path(temporary), _io_path(target))
        return copied
    finally:
        temporary_io_path = _io_path(temporary)
        if os.path.exists(temporary_io_path):
            os.unlink(temporary_io_path)


def _get_total_bytes(files: list[Path], errors: list[str]) -> int:
    total = 0
    for file_path in files:
        try:
            total += os.stat(_io_path(file_path)).st_size
        except OSError as exception:
            errors.append(f"{file_path}: 파일 크기를 확인하지 못했습니다. {exception}")
    return total


def _completed_copy_size(source: Path, target: Path) -> int | None:
    """Return the size of a completed copy only when it still matches the source."""
    try:
        target_info = os.stat(_io_path(target))
        if not stat.S_ISREG(target_info.st_mode):
            return None
        source_info = os.stat(_io_path(source))
    except OSError:
        return None
    if (
        source_info.st_size == target_info.st_size
        and source_info.st_mtime_ns == target_info.st_mtime_ns
    ):
        return target_info.st_size
    return None


def _create_snapshot_folder(date_folder: Path, started_at: datetime) -> Path:
    name = started_at.strftime("%H-%M-%S")
    candidate = date_folder / name
    suffix = 1
    while os.path.exists(_io_path(candidate)):
        candidate = date_folder / f"{name}_{suffix:02d}"
        suffix += 1
    return candidate


def _safe_folder_name(name: str) -> str:
    cleaned = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", name).strip().rstrip(".")
    return cleaned or "백업"


def _io_path(path: Path) -> str:
    """Use Win32 extended-length paths for filesystem calls on Windows."""
    absolute = os.path.abspath(path)
    if os.name != "nt" or absolute.startswith("\\\\?\\"):
        return absolute
    if absolute.startswith("\\\\"):
        return "\\\\?\\UNC\\" + absolute.lstrip("\\")
    return "\\\\?\\" + absolute


def io_path(path: Path) -> str:
    """Return a Win32 extended-length path for GUI validation and copy I/O."""
    return _io_path(path)


def _from_io_path(path: Path) -> Path:
    """Keep enumerated paths in normal form for relative-path calculations."""
    value = str(path)
    if value.startswith("\\\\?\\UNC\\"):
        return Path("\\\\" + value[8:])
    if value.startswith("\\\\?\\"):
        return Path(value[4:])
    return path

