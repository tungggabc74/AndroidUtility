# Android Utility

A Windows 11 Fluent desktop utility built with **C#**, **.NET 10 LTS**, **WinUI 3**, and the **Windows App SDK** for managing Android devices through the official **Android Debug Bridge (ADB)** — without requiring Android Studio.

---

## Key Capabilities

- **Windows 11 Fluent UI (WinUI 3 + Mica)**
  - Native `NavigationView`, Mica backdrop, integrated title bar, Windows System Light/Dark themes and accent colors, `CommandBar`, `InfoBar`, and `ContentDialog`.
  - Persistent device selector and connection lifecycle controls accessible from every page.
- **Reliable Wireless & USB Connection Lifecycle**
  - Explicit connection states: `Connected`, `Connecting`, `Disconnecting`, `Disconnected`, `Offline`, `Unauthorized`, and `Connection failed`.
  - Dedicated **Connect Wi-Fi**, **Disconnect**, **Reconnect**, **Forget**, and **Refresh** controls.
  - **Android 11 / 12+ Wireless Debugging (Pairing Code + mDNS):** Supports `adb pair <ip>:<pairing_port> <code>` with automatic Wi-Fi mDNS discovery (`adb mdns services` for `_adb-tls-pairing._tcp`, `_adb-tls-connect._tcp`, and `_adb._tcp`), 1-click endpoint auto-fill, automatic post-pairing connection, and mDNS-aware reconnection when dynamic ports change.
  - Clicking **Disconnect** stops Logcat, any app-launched scrcpy session for that device, active console commands, and removes the device from the active session, then disconnects **only** that single network transport (`adb disconnect <endpoint>`) without affecting other connected devices or Android's wireless debugging setting.
  - Separates host-level ADB transport enumeration (`adb devices -l`) from per-device enrichment with bounded transient retries + exponential backoff, preventing endless retry loops against offline devices.
  - Accurately reflects shared ADB server changes (e.g., if ADB AppControl or Android Studio reconnects a transport while explicitly disconnected in Android Utility).
- **Accurate Application Names & Optional Android Metadata Bridge**
  - Never fabricates names from package segments. Displays authentic localized Android application labels (`PackageManager.getApplicationLabel`) and rendered native/adaptive icons (`PackageManager.getApplicationIcon`) when the optional **Android Metadata Bridge** (`android-bridge/`) is installed on the device.
  - Falls back cleanly to exact package identifiers (`PackageName`) and generic Fluent icons when the bridge is not installed.
  - Maintains separate fields for Package Name, Application Display Name, Label Source, Metadata Availability, Launcher Label, Split APKs, and Icon.
  - Per-device, per-Android-user, locale-aware disk cache with automatic invalidation on install/update/uninstall or device language changes.
  - Case-insensitive instant search across real display names, launcher labels, and exact package identifiers.
- **Full Device Utility Suite**
  - **Dashboard & Device Information:** Full-width responsive layout; Device, Android, CPU, GPU, Memory, Storage (visual bars), Display, and Battery with `Unavailable` fallback, clipboard report export, and safe **Edit** controls for Display resolution/density (`wm size` / `wm density` + reset) and Device Name.
  - **Application Manager:** Virtualized list, Multi-Select batch operations (Backup, Disable, Enable, Uninstall), device-tied APK Backups & Restore (including force-uninstalled user-0 system apps via `install-existing`), single/split APK & `.apks` install, drag-and-drop install with confirmation dialog, Launch, Force Stop, Clear Data, and Uninstall.
  - **scrcpy Screen Mirroring:** User-supplied Windows ZIP or existing folder/`scrcpy.exe` import (always copied locally into managed storage so source deletion won't break mirroring), auto-snap Settings navigation, version/flag capability probing, configurable resolution/FPS/orientation/audio/recording/display options, consistent `ADB` environment variable forwarding, and session stop.
  - **Logcat Viewer:** High-volume virtualized `threadtime` streaming, coalesced UI batching, Start/Stop/Pause/Resume/Clear Display, search, severity/tag/PID/package filtering, copy, and `.txt` export.
  - **ADB Console:** Direct `adb.exe` execution (no `cmd.exe`), host vs device scope badges, Up/Down history, cancellation, copy/paste/save, and clear non-interactive TTY notices.

---

## Runtime & Platform Requirements

- **Operating System:** Windows 10 version 1809 (build 17763) or later, or **Windows 11** (x64 / ARM64).
- **Self-Contained Releases:** Portable ZIP and Inno Setup releases publish **self-contained** for both **.NET 10** and the **Windows App SDK**, so end users do not need to pre-install .NET 10 or the Windows App SDK Runtime.
- **ADB:** Official [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) (`adb.exe`). Android Studio is not required.
- **scrcpy (optional):** User-provided official Windows ZIP release from [Genymobile/scrcpy](https://github.com/Genymobile/scrcpy/releases).

---

## Project Layout

```text
AndroidUtility/
    AndroidUtility.sln
    src/
        AndroidUtility.Core/        # .NET 10 core library (ADB, connection manager, bridge client, cache, parsers)
        AndroidUtility.App/         # WinUI 3 / Windows App SDK 1.8 desktop application
    android-bridge/                 # Optional Android Metadata Bridge companion source & APK build script
    tests/
        AndroidUtility.Tests/       # .NET 10 MSTest automated test suite
    packaging/
        portable/                   # Self-contained WinUI 3 portable ZIP builder
        inno-setup/                 # Inno Setup 6 installer.iss & compiler script
    scripts/                        # build.ps1, test.ps1, release.ps1
    docs/                           # ARCHITECTURE.md, MANUAL_TESTING.md
```

---

## Building & Running from Source

### Prerequisites
- Windows 10/11 (x64)
- .NET 10 SDK (or .NET 11 SDK with .NET 10 targeting) + Windows 11 SDK (`10.0.26100.0`)
- Optional (for rebuilding the Android companion APK): JDK 11+ and Android SDK (`platforms/android-35` + `build-tools/35.x`)
- Optional (for compiling the Windows installer `.exe`): [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`)

### Build & Test Commands

```powershell
# Build the WinUI 3 solution (Release|x64)
.\scripts\build.ps1 -Configuration Release -Platform x64

# Run automated MSTest suite (.NET 10)
.\scripts\test.ps1 -Configuration Release

# Build the optional Android Metadata Bridge APK
.\android-bridge\build-apk.ps1

# Build full release (Bridge APK + Tests + Self-Contained Portable ZIP + Inno Setup if installed)
.\scripts\release.ps1 -Version 1.1.0
```

### Run Compiled Application
```powershell
.\src\AndroidUtility.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\AndroidUtility.exe
```

---

## Using the Optional Android Metadata Bridge

1. Connect your Android device and open **Settings → Android Metadata Bridge** (or click **Install Bridge** in the Applications banner).
2. Confirm installation when prompted — the companion is never installed automatically.
3. The companion opens **no network server** and requests **no network or personal data permissions**. It responds on-demand over ADB (`adb -s <serial> shell content read`) and rejects calls from all other Android apps via UID verification.
4. Click **Refresh Metadata** anytime to force a fresh `PackageManager` sync and clear cached labels for the active device.

---

## Distribution Releases

- **Self-Contained Portable ZIP:** `.\packaging\portable\build-portable.ps1 -Version 1.1.0` → `artifacts\releases\AndroidUtility-1.1.0-win-x64-portable.zip`
- **Inno Setup Windows Installer:** `.\packaging\inno-setup\build-installer.ps1 -Version 1.1.0` → `artifacts\releases\AndroidUtility-1.1.0-win-x64-setup.exe` (preserves `%LOCALAPPDATA%\AndroidUtility` settings and metadata caches across upgrades and by default on uninstall).

---

## Official References

- Android ADB: https://developer.android.com/tools/adb
- Android Logcat: https://developer.android.com/tools/logcat
- Android Package Visibility: https://developer.android.com/training/package-visibility
- scrcpy: https://github.com/Genymobile/scrcpy
- Windows App SDK / WinUI 3: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/
- Inno Setup: https://jrsoftware.org/isinfo.php
