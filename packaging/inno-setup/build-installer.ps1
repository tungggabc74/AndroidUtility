[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "1.1.0",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$IsccPath = "",
    [string]$PublishDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$appProject = Join-Path $repoRoot "src\AndroidUtility.App\AndroidUtility.App.csproj"
$issScript = Join-Path $PSScriptRoot "installer.iss"
$outputDir = Join-Path $repoRoot "artifacts\releases"
$iconFile = Join-Path $repoRoot "src\AndroidUtility.App\Assets\app.ico"
$platform = if ($RuntimeIdentifier -eq "win-arm64") { "ARM64" } else { "x64" }

if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $PublishDir = Join-Path $repoRoot "artifacts\staging\installer-$RuntimeIdentifier"
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

    Write-Host "Publishing self-contained WinUI 3 payload (.NET 10 + Windows App SDK, $RuntimeIdentifier)..." -ForegroundColor Cyan
    & dotnet publish $appProject `
        -c $Configuration `
        -r $RuntimeIdentifier `
        --self-contained true `
        -p:Platform=$platform `
        -p:Version=$Version `
        -p:WindowsPackageType=None `
        -p:WindowsAppSDKSelfContained=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $PublishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path (Join-Path $PublishDir "AndroidUtility.exe"))) {
    throw "Published binary not found at $PublishDir\AndroidUtility.exe"
}

function Find-Iscc {
    param([string]$ExplicitPath)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath) -and (Test-Path $ExplicitPath)) {
        return (Resolve-Path $ExplicitPath).Path
    }

    $onPath = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }

    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LocalAppData}\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 5\ISCC.exe"
    )

    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }

    return $null
}

$iscc = Find-Iscc -ExplicitPath $IsccPath
if (-not $iscc) {
    Write-Warning "Inno Setup compiler (ISCC.exe) was not found on this machine."
    Write-Host "To compile the Windows installer executable:" -ForegroundColor Yellow
    Write-Host "  1. Install Inno Setup 6 from https://jrsoftware.org/isinfo.php"
    Write-Host "     (or run: winget install JRSoftware.InnoSetup)"
    Write-Host "  2. Re-run: .\packaging\inno-setup\build-installer.ps1 -Version $Version"
    exit 2
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

Write-Host "Invoking Inno Setup compiler: $iscc" -ForegroundColor Cyan
& $iscc `
    "/DMyAppVersion=$Version" `
    "/DRuntimeId=$RuntimeIdentifier" `
    "/DPublishDir=$PublishDir" `
    "/DOutputDir=$outputDir" `
    "/DIconFile=$iconFile" `
    $issScript

if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

$setupExe = Join-Path $outputDir "AndroidUtility-$Version-$RuntimeIdentifier-setup.exe"
Write-Host "Installer created successfully: $setupExe" -ForegroundColor Green
if (Test-Path $setupExe) {
    Get-Item $setupExe | Select-Object FullName, Length
}
