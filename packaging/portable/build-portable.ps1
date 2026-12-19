[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "2.0.0",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$appProject = Join-Path $repoRoot "src\AndroidUtility.App\AndroidUtility.App.csproj"
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\releases"
}

$platform = if ($RuntimeIdentifier -eq "win-arm64") { "ARM64" } else { "x64" }
$stageRoot = Join-Path $repoRoot "artifacts\staging\portable-$RuntimeIdentifier"
$publishDir = Join-Path $stageRoot "publish"

if (Test-Path $stageRoot) {
    Remove-Item $stageRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir, $OutputDir | Out-Null

Write-Host "Publishing self-contained WinUI 3 app (.NET 10 + Windows App SDK, $RuntimeIdentifier)..." -ForegroundColor Cyan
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
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path (Join-Path $publishDir "AndroidUtility.exe"))) {
    throw "Expected compiled executable not found in $publishDir"
}

# Never bundle external adb or scrcpy binaries in the release archive
Get-ChildItem -Path $publishDir -File | Where-Object {
    $_.Name -match "^(scrcpy|adb)\."
} | Remove-Item -Force -ErrorAction SilentlyContinue

# Enable portable data storage (.\Data\ for settings, metadata cache, and user-imported scrcpy)
Set-Content -Path (Join-Path $publishDir "portable.mode") -Value "Portable mode enabled. Settings and cache are stored in .\Data\" -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot "README-PORTABLE.txt") -Destination (Join-Path $publishDir "README.txt") -Force

$zipPath = Join-Path $OutputDir "AndroidUtility-$Version-$RuntimeIdentifier-portable.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Host "Creating self-contained portable ZIP archive: $zipPath" -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host "Portable ZIP created successfully: $zipPath" -ForegroundColor Green
Get-Item $zipPath | Select-Object FullName, Length
