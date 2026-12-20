"""Build a standalone Windows executable and wrap it in a per-user installer."""

from __future__ import annotations

import os
import platform
import shutil
import subprocess
import sys
from pathlib import Path

APP_NAME = "LocalShareBackup"
APP_VERSION = "0.2.0"


def find_inno_compiler() -> Path | None:
    """Find Inno Setup 6 in PATH or its common Windows install folders."""
    command = shutil.which("ISCC.exe")
    if command:
        return Path(command)

    candidates = [
        Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("LOCALAPPDATA", "")) / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("ProgramFiles(x86)", "")) / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("ProgramFiles", "")) / "Inno Setup 6" / "ISCC.exe",
    ]
    return next((candidate for candidate in candidates if candidate.is_file()), None)


def ensure_pyinstaller() -> None:
    """Install the build-only packager for the current Python, when missing."""
    try:
        import PyInstaller  # noqa: F401
    except ImportError:
        command = [sys.executable, "-m", "pip", "install", "PyInstaller"]
        if sys.prefix == sys.base_prefix:
            command.append("--user")
        print("PyInstaller가 없어 현재 Python에 설치합니다.", flush=True)
        subprocess.run(command, check=True)


def quote_inno(value: str | Path) -> str:
    """Escape a filesystem path as an Inno Setup quoted string."""
    return str(value).replace('"', '""')


def write_installer_script(script_path: Path, executable_path: Path, icon_path: Path, output_path: Path) -> None:
    """Generate the temporary Inno Setup definition used for this build."""
    exe = quote_inno(executable_path.resolve())
    icon = quote_inno(icon_path.resolve())
    output = quote_inno(output_path.resolve())
    setup_script = f'''#define AppName "Local Share Backup"
#define AppExeName "{APP_NAME}.exe"
#define AppVersion "{APP_VERSION}"

[Setup]
AppId={{{{91BA9A4A-4D28-44B5-8326-5196BB4CB101}}}}
AppName={{#AppName}}
AppVersion={{#AppVersion}}
AppPublisher=Local Share Backup
DefaultDirName={{localappdata}}\\Programs\\LocalShareBackupPython
DefaultGroupName={{#AppName}} (Python)
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir="{output}"
OutputBaseFilename=LocalShareBackup-Python-Setup-{{#AppVersion}}-win-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile="{icon}"
UninstallDisplayIcon={{app}}\\{{#AppExeName}}
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "바탕 화면에 바로 가기 만들기"; GroupDescription: "추가 바로 가기:"; Flags: unchecked

[Files]
Source: "{exe}"; DestDir: "{{app}}"; Flags: ignoreversion

[Dirs]
Name: "{{app}}\\Logs"; Permissions: users-modify
Name: "{{app}}\\Data"; Permissions: users-modify; Flags: uninsneveruninstall

[Icons]
Name: "{{autoprograms}}\\{{#AppName}} (Python)"; Filename: "{{app}}\\{{#AppExeName}}"; IconFilename: "{{app}}\\{{#AppExeName}}"
Name: "{{autodesktop}}\\{{#AppName}} (Python)"; Filename: "{{app}}\\{{#AppExeName}}"; IconFilename: "{{app}}\\{{#AppExeName}}"; Tasks: desktopicon

[Run]
Filename: "{{app}}\\{{#AppExeName}}"; Description: "{{cm:LaunchProgram,{{#StringChange(AppName, '&', '&&')}}}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{{app}}\\{{#AppExeName}}"; Parameters: "--remove-scheduled-tasks"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveLocalShareBackupTasks"
'''
    script_path.write_text(setup_script, encoding="utf-8-sig", newline="\r\n")


def main() -> int:
    if sys.platform != "win32":
        print("이 설치 파일 빌더는 Windows에서 실행해야 합니다.", file=sys.stderr)
        return 1
    if sys.version_info < (3, 10):
        print("빌드에는 Python 3.10 이상이 필요합니다.", file=sys.stderr)
        return 1
    if platform.machine().casefold() not in {"amd64", "x86_64"}:
        print("현재 빌드 스크립트는 Windows x64용 설치 파일을 만듭니다.", file=sys.stderr)
        return 1

    project_directory = Path(__file__).resolve().parent
    package_directory = project_directory / "local_share_backup"
    entry_point = package_directory / "main.py"
    icon_path = project_directory / "app.ico"
    manifest_path = project_directory / "app.manifest"
    build_directory = project_directory / "build" / "pyinstaller"
    executable_directory = build_directory / "dist"
    distribution_directory = project_directory / "dist"
    installer_path = distribution_directory / f"LocalShareBackup-Python-Setup-{APP_VERSION}-win-x64.exe"
    inno_compiler = find_inno_compiler()

    if inno_compiler is None:
        print("Inno Setup 6의 ISCC.exe를 찾을 수 없습니다. 빌드 PC에 Inno Setup 6을 설치하세요.", file=sys.stderr)
        return 1

    ensure_pyinstaller()
    executable_path = executable_directory / f"{APP_NAME}.exe"
    executable_directory.mkdir(parents=True, exist_ok=True)
    distribution_directory.mkdir(parents=True, exist_ok=True)

    print("Python 앱을 독립 실행 파일로 묶습니다...", flush=True)
    subprocess.run([
        sys.executable,
        "-m",
        "PyInstaller",
        "--noconfirm",
        "--clean",
        "--onefile",
        "--windowed",
        "--name",
        APP_NAME,
        "--icon",
        str(icon_path),
        "--manifest",
        str(manifest_path),
        "--add-data",
        f"{icon_path};.",
        "--paths",
        str(project_directory),
        "--distpath",
        str(executable_directory),
        "--workpath",
        str(build_directory / "work"),
        "--specpath",
        str(build_directory),
        str(entry_point),
    ], cwd=project_directory, check=True)

    installer_definition = build_directory / "installer.iss"
    write_installer_script(installer_definition, executable_path, icon_path, distribution_directory)
    print("설치 프로그램을 만듭니다...", flush=True)
    subprocess.run([str(inno_compiler), str(installer_definition)], cwd=project_directory, check=True)

    print(f"\n설치 파일 생성 완료: {installer_path}")
    print(f"파일 크기: {installer_path.stat().st_size / 1024 / 1024:.1f} MB")
    print("설치 대상 PC에는 Python을 설치할 필요가 없습니다.")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except subprocess.CalledProcessError as exception:
        print(f"빌드 명령이 실패했습니다 (exit code {exception.returncode}).", file=sys.stderr)
        raise SystemExit(exception.returncode)
