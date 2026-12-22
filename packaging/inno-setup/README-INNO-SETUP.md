# Building the Windows Installer with Inno Setup (WinUI 3 / .NET 10)

Android Utility uses **Inno Setup 6** to compile a versioned Windows Setup Wizard (`AndroidUtility-<version>-win-x64-setup.exe`) containing the self-contained `.NET 10` + `Windows App SDK` WinUI 3 payload.

## Highlights

- Requires Windows 10 version 1809 (build 17763) or Windows 11 (x64).
- Bundles both .NET 10 and Windows App SDK runtimes self-contained so end users do not need separate runtime downloads.
- Stable `AppId` ensures smooth upgrades from previous versions while preserving `%LOCALAPPDATA%\AndroidUtility` settings, saved wireless endpoints, metadata caches, and user-imported scrcpy copies.
- Prompts explicitly before removing user data on interactive uninstall.
- Never bundles external `adb` or `scrcpy` binaries.

## Compile Command

1. Install Inno Setup 6 (`winget install JRSoftware.InnoSetup` or from https://jrsoftware.org/isinfo.php).
2. Run:

```powershell
.\packaging\inno-setup\build-installer.ps1 -Version 1.1.0
```
