# Local Share Backup

이 저장소에는 같은 백업 프로그램의 C# 버전과 Python 버전이 각각 별도 폴더에 있습니다.

## C# 버전

- 위치: [csharp/](./csharp/)
- 실행: `csharp\run-local.ps1`
- 게시 및 설치 프로그램 빌드 안내: [csharp/README.md](./csharp/README.md)

## Python 버전

- 위치: [python/](./python/)
- 실행: `python\run-local.bat`
- 설치 파일 빌드: `py -3 .\python\build-installer.py`
- 요구 사항과 기능 안내: [python/README.md](./python/README.md)

각 버전은 자체 설치 폴더의 `Data`에 작업 데이터, 실행 기록, 이어하기 체크포인트를 저장합니다. 이전 `%LOCALAPPDATA%\LocalShareBackup` 데이터가 있으면 첫 실행 때 가져옵니다.

백업 도중 프로그램이 종료되면 기록이 `실행 기록`에 남습니다. 해당 기록에서 `이어서 실행`을 누르거나, `백업 작업 → 실행`에서 미완료 기록을 선택해 이어갈 수 있습니다. `새로 시작`과 예약 실행은 이전 기록을 그대로 두고 새 백업을 시작합니다.

실행 상세 로그와 시작 오류 로그는 각 설치 폴더의 `Logs` 하위 폴더에 저장됩니다.
