# Local Share Backup for Python

This folder contains a Python/Tkinter implementation of the Windows backup app. It uses only the Python standard library. On first launch it imports settings and history from the older `%LOCALAPPDATA%\LocalShareBackup\backup-data.json` location when present. Its settings, history, and resume checkpoints are then stored under the installed app's `Data` folder and preserved by uninstall.

## Requirements

- Windows 10/11 or Windows Server with Desktop Experience
- Python 3.10 or later from python.org, installed with Tcl/Tk
- Access to the source folder and destination network share

## Run

Double-click `run-local.bat`, or run:

```powershell
py -3 -m local_share_backup.main
```

The app supports job creation, editing and deletion; daily Windows Task Scheduler runs; full timestamped snapshots; live copy progress; pause, resume and stop; run history; and detailed logs. The dashboard and work pages use tighter spacing for smaller windows. The main and backup progress windows can be minimized while a backup continues in the background. Every run is recorded when it starts. Select an interrupted run in History and choose `이어서 실행`; completed files that still match their source are skipped. Logs are saved in the installed app folder's `Logs\\YYYY\\MM\\` directory as daily `backup-YYYY-MM-DD.log` files.

The Python and C# versions keep separate settings and history in their own installation folders.

Backup I/O uses Windows extended-length paths for local and UNC paths, which lets it handle nested paths beyond the traditional `MAX_PATH` limit when the filesystem supports them. A source file that is moved or removed during the scan can still be reported as a failure.

## Build an installer

On the build PC, install Python 3.10 or later, Inno Setup 6, and then run:

```powershell
py -3 .\build-installer.py
```

The script installs the build-only PyInstaller package when needed, creates a single `LocalShareBackup.exe`, and creates `dist\LocalShareBackup-Python-Setup-0.2.0-win-x64.exe`. The installed PC does not need Python, PyInstaller, or any other Python package. The generated scheduled task calls the packaged exe directly.

## Current status

The Python build has the same user workflow as the C# version: compact dashboard, job grid, history grid with status colors and progress bars, row actions, and a styled resume choice dialog. Each run is recorded before copying starts. A missing snapshot disables resume, while a remaining snapshot is checked file by file and only missing or changed files are copied.

## Code layout

- `local_share_backup/main.py`: interactive and scheduled entry points
- `local_share_backup/models.py`: jobs, run records, and schedule time calculations
- `local_share_backup/storage.py`: installed-folder JSON data, restart checkpoints, and detailed log files
- `local_share_backup/backup.py`: snapshot enumeration, copy, retry, pause, and stop
- `local_share_backup/scheduler.py`: Windows Task Scheduler integration
- `local_share_backup/ui.py`: dashboard, job editor, run progress, and history dialogs
