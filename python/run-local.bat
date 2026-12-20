@echo off
setlocal
cd /d "%~dp0"

where py >nul 2>nul
if errorlevel 1 (
    echo Python 3 was not found. Install Python 3.10 or later with Tcl/Tk enabled.
    pause
    exit /b 1
)

py -3 -c "import sys, tkinter; raise SystemExit(0 if sys.version_info >= (3, 10) else 1)" >nul 2>nul
if errorlevel 1 (
    echo Python 3.10 or later with Tkinter is required. Reinstall Python with Tcl/Tk support enabled.
    pause
    exit /b 1
)

py -3 -m local_share_backup.main
set "APP_EXIT=%errorlevel%"
if not "%APP_EXIT%"=="0" pause
exit /b %APP_EXIT%
