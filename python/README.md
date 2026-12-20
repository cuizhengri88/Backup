# Local Share Backup for Python

This folder contains a Python/Tkinter implementation of the Windows backup app. It uses only the Python standard library and can read and update the same `%LOCALAPPDATA%\LocalShareBackup\backup-data.json` file as the C# version.

## Requirements

- Windows 10/11 or Windows Server with Desktop Experience
- Python 3.10 or later from python.org, installed with Tcl/Tk
- Access to the source folder and destination network share

## Run

Double-click `run-local.bat`, or run:

```powershell
py -3 -m local_share_backup.main
```

The app supports job creation, editing and deletion; daily Windows Task Scheduler runs; full timestamped snapshots; live copy progress; pause, resume and stop; run history; and detailed logs. The dashboard and work pages use tighter spacing for smaller windows. The main and backup progress windows can be minimized while a backup continues in the background. Logs are saved in the installed app folder's `Logs\\YYYY\\MM\\` directory as daily `backup-YYYY-MM-DD.log` files.

The Python and C# versions share job and run data. Do not run backups from both versions at the same time, since both write to the same data file.

Backup I/O uses Windows extended-length paths for local and UNC paths, which lets it handle nested paths beyond the traditional `MAX_PATH` limit when the filesystem supports them. A source file that is moved or removed during the scan can still be reported as a failure.

## Build an installer

On the build PC, install Python 3.10 or later, Inno Setup 6, and then run:

```powershell
py -3 .\build-installer.py
```

The script installs the build-only PyInstaller package when needed, creates a single `LocalShareBackup.exe`, and creates `dist\LocalShareBackup-Python-Setup-0.2.0-win-x64.exe`. The installed PC does not need Python, PyInstaller, or any other Python package. The generated scheduled task calls the packaged exe directly.

## Code layout

- `local_share_backup/main.py`: interactive and scheduled entry points
- `local_share_backup/models.py`: jobs, run records, and schedule time calculations
- `local_share_backup/storage.py`: shared JSON data and detailed log files
- `local_share_backup/backup.py`: snapshot enumeration, copy, retry, pause, and stop
- `local_share_backup/scheduler.py`: Windows Task Scheduler integration
- `local_share_backup/ui.py`: dashboard, job editor, run progress, and history dialogs
