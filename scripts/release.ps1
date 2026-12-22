[CmdletBinding()]
param(
    [string]$Version = "1.1.0",
    [string]$RuntimeIdentifier = "win-x64",
    [switch]$SkipInstaller,
    [switch]$SkipBridgeBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

if (-not $SkipBridgeBuild) {
    Write-Host "=== 1. Building Optional Android Metadata Bridge APK ===" -ForegroundColor Cyan
    $bridgeScript = Join-Path $repoRoot "android-bridge\build-apk.ps1"
    try {
        & $bridgeScript
    }
    catch {
        Write-Warning "Android Bridge APK build skipped/failed (Android SDK or JDK may be missing): $_"
    }
}

Write-Host "`n=== 2. Running Automated Tests (Release, net10.0) ===" -ForegroundColor Cyan
& (Join-Path $repoRoot "scripts\test.ps1") -Configuration Release

Write-Host "`n=== 3. Publishing Self-Contained Portable ZIP ($RuntimeIdentifier) ===" -ForegroundColor Cyan
& (Join-Path $repoRoot "packaging\portable\build-portable.ps1") -Configuration Release -Version $Version -RuntimeIdentifier $RuntimeIdentifier

if (-not $SkipInstaller) {
    Write-Host "`n=== 4. Building Inno Setup Installer ===" -ForegroundColor Cyan
    $stagedPublish = Join-Path $repoRoot "artifacts\staging\portable-$RuntimeIdentifier\package\AndroidUtility\bin"
    & (Join-Path $repoRoot "packaging\inno-setup\build-installer.ps1") -Configuration Release -Version $Version -RuntimeIdentifier $RuntimeIdentifier -PublishDir $stagedPublish
    if ($LASTEXITCODE -eq 2) {
        Write-Warning "Portable ZIP succeeded, but Inno Setup (ISCC.exe) is not installed so the setup .exe was skipped."
        $global:LASTEXITCODE = 0
    }
    elseif ($LASTEXITCODE -ne 0) {
        throw "Installer build failed with exit code $LASTEXITCODE."
    }
}

Write-Host "`nRelease artifacts:" -ForegroundColor Green
Get-ChildItem (Join-Path $repoRoot "artifacts\releases") -File | Select-Object Name, Length, FullName
