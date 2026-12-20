$ErrorActionPreference = 'Stop'

$workspaceRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $workspaceRoot "src\LocalShareBackup\LocalShareBackup.csproj"

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    Write-Host ('프로젝트 파일을 찾을 수 없습니다: {0}' -f $projectPath) -ForegroundColor Red
    Read-Host 'Enter 키를 누르면 종료합니다'
    exit 1
}

try {
    Push-Location $workspaceRoot
    Write-Host '로컬 백업 프로그램을 실행합니다...' -ForegroundColor Cyan
    & dotnet run --project $projectPath
    $exitCode = $LASTEXITCODE
}
catch {
    Write-Host ('실행하지 못했습니다: {0}' -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}
finally {
    Pop-Location -ErrorAction SilentlyContinue
}

if ($exitCode -ne 0) {
    Write-Host ('dotnet run이 오류 코드 {0}으로 종료되었습니다.' -f $exitCode) -ForegroundColor Red
    Read-Host '오류 내용을 확인한 뒤 Enter 키를 누르세요'
}

exit $exitCode
