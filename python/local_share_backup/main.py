"""Application entry point for interactive runs and scheduled task runs."""

from __future__ import annotations

import sys
from pathlib import Path
from uuid import UUID

if __package__ in {None, ""}:
    # Scheduled tasks invoke this file by path, so add the package root explicitly.
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from local_share_backup.scheduler import WindowsTaskScheduler, run_scheduled_job
from local_share_backup.storage import BackupDataStore
from local_share_backup.ui import BackupApplication


def main(arguments: list[str] | None = None) -> int:
    args = list(sys.argv[1:] if arguments is None else arguments)
    if len(args) == 2 and args[0] == "--run-job":
        try:
            job_id = UUID(args[1])
        except ValueError:
            return 2
        return run_scheduled_job(BackupDataStore(), job_id)
    if len(args) == 1 and args[0] == "--remove-scheduled-tasks":
        store = BackupDataStore()
        scheduler = WindowsTaskScheduler()
        for job in store.load().jobs:
            scheduler.remove(job.id)
        return 0

    app = BackupApplication()
    app.mainloop()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
