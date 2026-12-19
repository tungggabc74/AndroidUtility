[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0",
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
$packageRoot = Join-Path $stageRoot "package"
$appRootDir = Join-Path $packageRoot "AndroidUtility"
$binDir = Join-Path $appRootDir "bin"
$buildTmpDir = Join-Path $stageRoot "launcher-obj"

if (Test-Path $stageRoot) {
    Remove-Item $stageRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $binDir, $buildTmpDir, $OutputDir | Out-Null

Write-Host "Publishing self-contained WinUI 3 app (.NET 10 + Windows App SDK, $RuntimeIdentifier) into bin/..." -ForegroundColor Cyan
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
    -o $binDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$binExe = Join-Path $binDir "AndroidUtility.exe"
if (-not (Test-Path $binExe)) {
    throw "Expected compiled executable not found in $binDir"
}

# Never bundle external adb or scrcpy binaries in the release archive
Get-ChildItem -Path $binDir -File | Where-Object {
    $_.Name -match "^(scrcpy|adb)\."
} | Remove-Item -Force -ErrorAction SilentlyContinue

function Build-RootLauncher {
    param(
        [string]$OutExePath,
        [string]$IconPath,
        [string]$TargetArch,
        [string]$AppVersion
    )

    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    $vsInstall = $null
    if (Test-Path $vswhere) {
        $vsInstall = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
    }

    if (-not [string]::IsNullOrWhiteSpace($vsInstall)) {
        $vcVars = Join-Path $vsInstall "VC\Auxiliary\Build\vcvarsall.bat"
        if (Test-Path $vcVars) {
            $vcArch = if ($TargetArch -eq "ARM64") { "amd64_arm64" } else { "amd64" }
            $cppPath = Join-Path $PSScriptRoot "launcher\launcher.cpp"
            $rcTemplatePath = Join-Path $PSScriptRoot "launcher\launcher.rc.in"
            $rcOutPath = Join-Path $buildTmpDir "launcher.rc"
            $resOutPath = Join-Path $buildTmpDir "launcher.res"

            $verParts = ($AppVersion -split '\.')
            while ($verParts.Count -lt 4) { $verParts += "0" }
            $verComma = ($verParts[0..3] -join ",")
            $escapedIcon = $IconPath.Replace("\", "\\")

            $rcContent = (Get-Content $rcTemplatePath -Raw)
            $rcContent = $rcContent.Replace("__ICON_PATH__", $escapedIcon)
            $rcContent = $rcContent.Replace("__VER_COMMA__", $verComma)
            $rcContent = $rcContent.Replace("__VER_STR__", "$AppVersion.0")
            Set-Content -Path $rcOutPath -Value $rcContent -Encoding ASCII

            Write-Host "Building native Win32 root launcher (AndroidUtility.exe) via MSVC..." -ForegroundColor Cyan
            $cmdScript = "call `"$vcVars`" $vcArch >nul && rc /nologo /fo `"$resOutPath`" `"$rcOutPath`" && cl /nologo /O2 /EHsc /MT /DUNICODE /D_UNICODE `"$cppPath`" `"$resOutPath`" /Fe:`"$OutExePath`" /Fo:`"$buildTmpDir\\`" /link /SUBSYSTEM:WINDOWS User32.lib"
            & cmd /c $cmdScript
            if ($LASTEXITCODE -eq 0 -and (Test-Path $OutExePath)) {
                return
            }
            Write-Warning "Native C++ launcher compilation fell back to .NET Framework csc.exe."
        }
    }

    # Built-in Windows fallback (.NET Framework 4.x csc.exe)
    $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) {
        throw "Neither MSVC build tools nor .NET Framework csc.exe were found to build the portable launcher."
    }

    $csLauncher = Join-Path $buildTmpDir "Launcher.cs"
    Set-Content -Path $csLauncher -Encoding UTF8 -Value @'
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class LauncherProgram
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var root = AppDomain.CurrentDomain.BaseDirectory;
            var binDir = Path.Combine(root, "bin");
            var exe = Path.Combine(binDir, "AndroidUtility.exe");
            if (!File.Exists(exe))
            {
                MessageBox.Show(
                    "Could not find bin\\AndroidUtility.exe. Please keep the 'bin' folder alongside AndroidUtility.exe.",
                    "Android Utility",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 2;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = binDir,
                UseShellExecute = false
            };
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0) psi.Arguments += " ";
                    psi.Arguments += "\"" + args[i].Replace("\"", "\\\"") + "\"";
                }
            }
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Failed to launch Android Utility: " + ex.Message, "Android Utility", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
'@

    Write-Host "Building root launcher (AndroidUtility.exe) via csc.exe..." -ForegroundColor Cyan
    $platFlag = if ($TargetArch -eq "ARM64") { "anycpu" } else { "x64" }
    & $csc /nologo /optimize+ /target:winexe /platform:$platFlag "/win32icon:$IconPath" "/out:$OutExePath" /r:System.Windows.Forms.dll $csLauncher
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $OutExePath)) {
        throw "Failed to build portable launcher executable."
    }
}

$rootExe = Join-Path $appRootDir "AndroidUtility.exe"
$iconPath = Join-Path $repoRoot "src\AndroidUtility.App\Assets\app.ico"
Build-RootLauncher -OutExePath $rootExe -IconPath $iconPath -TargetArch $platform -AppVersion $Version

# Place portable marker & README cleanly at the root beside AndroidUtility.exe
Set-Content -Path (Join-Path $appRootDir "portable.mode") -Value "Portable mode enabled. Settings and cache are stored in .\Data\" -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot "README-PORTABLE.txt") -Destination (Join-Path $appRootDir "README.txt") -Force

$zipPath = Join-Path $OutputDir "AndroidUtility-$Version-$RuntimeIdentifier-portable.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Host "Creating clean self-contained portable ZIP archive: $zipPath" -ForegroundColor Cyan
Compress-Archive -Path $appRootDir -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host "Portable ZIP created successfully: $zipPath" -ForegroundColor Green
Get-Item $zipPath | Select-Object FullName, Length
