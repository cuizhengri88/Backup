[CmdletBinding()]
param(
    [ValidateSet("win-x64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$workspaceRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$publishScript = Join-Path $workspaceRoot "build-exe.ps1"
$installerScript = Join-Path $workspaceRoot "installer\LocalShareBackup.iss"

$compilerCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path $env:LOCALAPPDATA "Inno Setup 6\ISCC.exe"),
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
)
$compilerCommand = Get-Command ISCC.exe -ErrorAction SilentlyContinue
$compilerPath = if ($compilerCommand) { $compilerCommand.Source } else {
    $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}

if (-not $compilerPath) {
    throw "Inno Setup 6 compiler (ISCC.exe) was not found. Install it, then run this script again."
}

try {
    & $publishScript -Runtime $Runtime
    if ($LASTEXITCODE -ne 0) {
        throw "The framework-dependent application publish failed."
    }

    $version = ([xml](Get-Content -LiteralPath (Join-Path $workspaceRoot "src\LocalShareBackup\LocalShareBackup.csproj") -Raw)).Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($version)) {
        $version = "0.2.0"
    }

    & $compilerPath "/DAppVersion=$version" $installerScript
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup failed to compile the installer."
    }

    $installerPath = Join-Path $workspaceRoot "installer-output\LocalShareBackup-Setup-$version-$Runtime.exe"
    if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw "Installer was not created at the expected path: $installerPath"
    }

    $installer = Get-Item -LiteralPath $installerPath
    Write-Host ""
    Write-Host "Installer created: $($installer.FullName)" -ForegroundColor Green
    Write-Host "File size: $([Math]::Round($installer.Length / 1MB, 1)) MB"
}
catch {
    Write-Error $_
    exit 1
}

