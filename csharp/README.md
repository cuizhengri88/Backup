# Local Share Backup

Windows desktop backup application built with C# and .NET 10 WinForms.

## Requirements

- Windows 10 or later, x64
- .NET 10 SDK to build

## Run from source

Run this script from the project folder:

```powershell
.\run-local.ps1
```

Or run the .NET command directly:

```powershell
dotnet run --project .\src\LocalShareBackup\LocalShareBackup.csproj
```

The separate Python implementation is in [../python/README.md](../python/README.md). It uses Python 3 and Tkinter and shares backup job and run history data with this app.

## Publish a single-file executable

Run the PowerShell script from the project root:

```powershell
.\build-exe.ps1
```

The default output is `publish\LocalShareBackup.exe` for x64 Windows. To publish for ARM64, run `.\build-exe.ps1 -Runtime win-arm64`. The script requires the .NET 10 SDK.

The executable uses the installed .NET 10 Desktop Runtime. If the runtime is missing, the .NET launch dialog provides a download link. Install the x64 .NET 10 Desktop Runtime on the target PC before running the app.

### If the executable appears to do nothing on another PC

The current publish target is **Windows x64**. Confirm that the target is Windows 10/11 or a supported Windows Server release and is 64-bit. If .NET 10 Desktop Runtime is missing, the app host displays a .NET download link.

1. Copy the exe to a local folder such as `C:\Apps\LocalShareBackup` and run it there, rather than launching it directly from a network share or email/download preview.
2. If Windows shows SmartScreen, select **More info** and verify the publisher/file before choosing **Run anyway**. If the file came from the internet, use Properties → **Unblock** only after confirming the file is trusted.
3. Check Windows Security or the organization's endpoint protection for a blocked or quarantined `LocalShareBackup.exe`. Some managed PCs also block unsigned applications or execution from temporary folders.
4. Compare SHA-256 hashes on the build PC and target PC to confirm that the file copied completely:

   ```powershell
   Get-FileHash .\LocalShareBackup.exe -Algorithm SHA256
   ```

5. After an attempted launch, check `%LOCALAPPDATA%\LocalShareBackup\Logs\application.log`. Startup exceptions and UI errors are recorded there. If that log is not created, Windows may have blocked the executable before the app started; check Windows Security protection history and Event Viewer → Windows Logs → Application for the matching time.

The app does not yet have a code-signing certificate, so SmartScreen or organization policy can treat the exe as unknown. A code signature can improve publisher identification, but it does not override an organization's execution policy.

You can also publish directly with the .NET CLI:

```powershell
dotnet publish .\src\LocalShareBackup\LocalShareBackup.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish
```

## Build a Windows installer

Install [Inno Setup 6](https://jrsoftware.org/isinfo.php), then run:

```powershell
.\build-installer.ps1
```

The script publishes the app and creates `installer-output\LocalShareBackup-Setup-0.2.0-win-x64.exe`. The installer is per-user, creates a Start menu shortcut, optionally creates a desktop shortcut, and removes this app's scheduled tasks when uninstalled. It does not require administrator rights. The target PC needs the x64 .NET 10 Desktop Runtime; the .NET launch dialog links to the download page if it is missing.

## Current features

- Compact dashboard and navigation for jobs, history, and settings
- Create, edit, and delete backup jobs
- Save job settings and run history under `%LOCALAPPDATA%\LocalShareBackup`
- Manually copy a local folder to a network share
- Store each run as a full snapshot in `share\job-name\yyyy-MM-dd\HH-mm-ss`
- Pause, resume, and stop a running backup
- Retry inaccessible or changing files and record files that still fail
- Register a daily run time with Windows Task Scheduler; the user must be logged in and the PC must be on and awake. Missed runs are skipped until the next day.
- Show live progress, file counts, bytes copied, transfer speed, current file, and recent details
- Save per-run detailed logs and view them later from run history
- Write startup and unexpected error diagnostics to `%LOCALAPPDATA%\LocalShareBackup\Logs\application.log`

See [개발_현황.md](./개발_현황.md) for implemented features, current limitations, data locations, and next development candidates.




