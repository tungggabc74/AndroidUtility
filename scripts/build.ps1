[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64",
    [switch]$UseMsBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$sln = Join-Path $repoRoot "AndroidUtility.sln"

if ($UseMsBuild) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $msbuild = $null
    if (Test-Path $vswhere) {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
    }
    if (-not $msbuild) {
        $cmd = Get-Command msbuild -ErrorAction SilentlyContinue
        if ($cmd) { $msbuild = $cmd.Source }
    }
    if (-not $msbuild) {
        throw "MSBuild.exe was not found. Install Visual Studio Build Tools or run without -UseMsBuild."
    }

    Write-Host "Building solution with MSBuild ($Configuration|$Platform)..." -ForegroundColor Cyan
    & $msbuild $sln /t:Restore,Build /p:Configuration=$Configuration /p:Platform=$Platform /m
}
else {
    Write-Host "Building solution with dotnet build ($Configuration|$Platform)..." -ForegroundColor Cyan
    & dotnet build $sln -c $Configuration -p:Platform=$Platform
}

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

Write-Host "Build completed successfully." -ForegroundColor Green
