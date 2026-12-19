[CmdletBinding()]
param(
    [string]$AndroidSdkPath = "",
    [string]$JavaHome = ""
)

$ErrorActionPreference = "Stop"

$bridgeRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $bridgeRoot "..")).Path

if ([string]::IsNullOrWhiteSpace($AndroidSdkPath)) {
    $candidates = @(
        $env:ANDROID_HOME,
        $env:ANDROID_SDK_ROOT,
        (Join-Path $env:LOCALAPPDATA "Android\Sdk"),
        "C:\Android\Sdk"
    )
    foreach ($c in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($c) -and (Test-Path $c)) {
            $AndroidSdkPath = $c
            break
        }
    }
}

if ([string]::IsNullOrWhiteSpace($AndroidSdkPath) -or -not (Test-Path $AndroidSdkPath)) {
    throw "Android SDK not found. Set ANDROID_HOME or pass -AndroidSdkPath."
}

$buildToolsRoot = Join-Path $AndroidSdkPath "build-tools"
$buildToolsDir = Get-ChildItem $buildToolsRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $buildToolsDir) { throw "No Android build-tools installed under $buildToolsRoot" }

$platformsRoot = Join-Path $AndroidSdkPath "platforms"
$platformDir = Get-ChildItem $platformsRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $platformDir) { throw "No Android platform installed under $platformsRoot" }

$androidJar = Join-Path $platformDir.FullName "android.jar"
$aapt2 = Join-Path $buildToolsDir.FullName "aapt2.exe"
$d8 = Join-Path $buildToolsDir.FullName "d8.bat"
$zipalign = Join-Path $buildToolsDir.FullName "zipalign.exe"
$apksigner = Join-Path $buildToolsDir.FullName "apksigner.bat"

$javac = "javac"
$keytool = "keytool"
if (-not [string]::IsNullOrWhiteSpace($JavaHome)) {
    $javac = Join-Path $JavaHome "bin\javac.exe"
    $keytool = Join-Path $JavaHome "bin\keytool.exe"
} elseif (-not [string]::IsNullOrWhiteSpace($env:JAVA_HOME)) {
    $javac = Join-Path $env:JAVA_HOME "bin\javac.exe"
    $keytool = Join-Path $env:JAVA_HOME "bin\keytool.exe"
}

$workDir = Join-Path $bridgeRoot "build\intermediates"
$classesDir = Join-Path $workDir "classes"
$dexDir = Join-Path $workDir "dex"
$outDir = Join-Path $bridgeRoot "build\outputs\apk"

if (Test-Path $workDir) { Remove-Item $workDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $classesDir, $dexDir, $outDir | Out-Null

$manifest = Join-Path $bridgeRoot "app\src\main\AndroidManifest.xml"
$javaFiles = Get-ChildItem (Join-Path $bridgeRoot "app\src\main\java") -Recurse -Filter "*.java" | ForEach-Object { $_.FullName }

Write-Host "1. Compiling Java sources against $($platformDir.Name)..." -ForegroundColor Cyan
& $javac -source 11 -target 11 -classpath $androidJar -d $classesDir $javaFiles
if ($LASTEXITCODE -ne 0) { throw "javac failed with exit code $LASTEXITCODE" }

Write-Host "2. Converting bytecode to DEX via d8..." -ForegroundColor Cyan
$classFiles = Get-ChildItem $classesDir -Recurse -Filter "*.class" | ForEach-Object { $_.FullName }
& $d8 --min-api 24 --lib $androidJar --output $dexDir $classFiles
if ($LASTEXITCODE -ne 0) { throw "d8 failed with exit code $LASTEXITCODE" }

Write-Host "3. Linking manifest & packaging APK via aapt2..." -ForegroundColor Cyan
$unalignedApk = Join-Path $workDir "unaligned.apk"
& $aapt2 link -I $androidJar --manifest $manifest --min-sdk-version 24 --target-sdk-version 35 -o $unalignedApk
if ($LASTEXITCODE -ne 0) { throw "aapt2 link failed with exit code $LASTEXITCODE" }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($unalignedApk, [System.IO.Compression.ZipArchiveMode]::Update)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $dexDir "classes.dex"), "classes.dex", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
finally {
    $zip.Dispose()
}

Write-Host "4. Aligning APK via zipalign..." -ForegroundColor Cyan
$alignedApk = Join-Path $workDir "aligned.apk"
& $zipalign -f -p 4 $unalignedApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw "zipalign failed with exit code $LASTEXITCODE" }

Write-Host "5. Signing APK via apksigner..." -ForegroundColor Cyan
$keystore = Join-Path $bridgeRoot "build\bridge-debug.jks"
if (-not (Test-Path $keystore)) {
    & $keytool -genkeypair -v -keystore $keystore -storepass androidutility -keypass androidutility `
        -alias bridge -keyalg RSA -keysize 2048 -validity 10000 `
        -dname "CN=Android Utility Bridge, OU=Dev, O=Android Utility, L=Local, ST=NA, C=US" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "keytool failed with exit code $LASTEXITCODE" }
}

$finalApk = Join-Path $outDir "android-utility-bridge.apk"
& $apksigner sign --ks $keystore --ks-pass pass:androidutility --key-pass pass:androidutility --ks-key-alias bridge --out $finalApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw "apksigner failed with exit code $LASTEXITCODE" }

# Also copy to Windows app Assets\Bridge so explicit user-initiated Install Bridge works out-of-the-box
$appBridgeDir = Join-Path $repoRoot "src\AndroidUtility.App\Assets\Bridge"
New-Item -ItemType Directory -Force -Path $appBridgeDir | Out-Null
Copy-Item $finalApk -Destination (Join-Path $appBridgeDir "android-utility-bridge.apk") -Force

Write-Host "Built and signed Android Utility Bridge APK successfully:" -ForegroundColor Green
Get-Item $finalApk | Select-Object FullName, Length
