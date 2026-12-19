[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$testProj = Join-Path $repoRoot "tests\AndroidUtility.Tests\AndroidUtility.Tests.csproj"

Write-Host "Running automated tests ($Configuration, net10.0)..." -ForegroundColor Cyan
& dotnet test $testProj -c $Configuration --logger "console;verbosity=normal"
if ($LASTEXITCODE -ne 0) {
    throw "Tests failed with exit code $LASTEXITCODE."
}

Write-Host "All tests passed." -ForegroundColor Green
