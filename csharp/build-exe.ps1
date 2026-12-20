[CmdletBinding()]
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",

    [string]$OutputDirectory = "publish"
)

$ErrorActionPreference = "Stop"

$workspaceRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $workspaceRoot "src\LocalShareBackup\LocalShareBackup.csproj"
$outputPath = Join-Path $workspaceRoot $OutputDirectory

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "프로젝트 파일을 찾을 수 없습니다: $projectPath"
}

try {
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0) {
        throw ".NET SDK를 실행하지 못했습니다. .NET 10 SDK가 설치되어 있는지 확인하세요."
    }
    if (-not $sdkVersion.StartsWith("10.")) {
        throw ".NET 10 SDK가 필요합니다. 현재 SDK 버전: $sdkVersion"
    }

    Write-Host "Publishing Local Share Backup (requires .NET 10 Desktop Runtime)..." -ForegroundColor Cyan
    Write-Host "Runtime: $Runtime"
    Write-Host "Output: $outputPath"

    & dotnet publish $projectPath `
        --configuration Release `
        --runtime $Runtime `
        --self-contained false `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        --output $outputPath

    if ($LASTEXITCODE -ne 0) {
        throw "게시 작업이 실패했습니다. 위의 .NET 출력에서 오류를 확인하세요."
    }

    $executablePath = Join-Path $outputPath "LocalShareBackup.exe"
    if (-not (Test-Path -LiteralPath $executablePath -PathType Leaf)) {
        throw "게시 명령은 완료됐지만 exe 파일을 찾을 수 없습니다: $executablePath"
    }

    $symbolsPath = Join-Path $outputPath "LocalShareBackup.pdb"
    if (Test-Path -LiteralPath $symbolsPath -PathType Leaf) {
        Remove-Item -LiteralPath $symbolsPath -Force
    }

    $executable = Get-Item -LiteralPath $executablePath
    $sizeInMb = [Math]::Round($executable.Length / 1MB, 1)
    Write-Host ""
    Write-Host "Created: $($executable.FullName)" -ForegroundColor Green
    Write-Host "File size: $sizeInMb MB"
}
catch {
    Write-Error $_
    exit 1
}


