Android Utility (Portable Edition - WinUI 3 / .NET 10)
======================================================

Thank you for using Android Utility.

Folder Layout
-------------
AndroidUtility/
  bin/                  Application binaries and self-contained runtimes
  Data/                 Created on first run (settings, cache, imported scrcpy)
  AndroidUtility.exe    Double-click here to start Android Utility
  portable.mode         Keeps user data in .\Data\ instead of %LOCALAPPDATA%
  README.txt            This quick-start guide

Self-Contained Deployment
-------------------------
This portable package is self-contained for both .NET 10 and the Windows App SDK.
No separate .NET runtime or Windows App SDK installation is required on
Windows 10 (version 1809 / build 17763 or later) or Windows 11 (x64).

Running Portable Mode
---------------------
1. Extract the "AndroidUtility" folder into any writable location (for example,
   C:\Tools\AndroidUtility\).
2. Keep the included "portable.mode" file next to AndroidUtility.exe.
   While portable.mode is present, settings, per-device metadata caches, and
   any user-imported scrcpy copy are stored locally in the "Data" subfolder.
3. Run AndroidUtility.exe.

External Tool Requirements
--------------------------
- Official Android SDK Platform-Tools (ADB):
  https://developer.android.com/tools/releases/platform-tools
  Android Studio is NOT required.
- Optional scrcpy (Screen Mirroring):
  Not bundled or auto-downloaded. Download an official Windows ZIP release from
  https://github.com/Genymobile/scrcpy/releases and import it under Settings.
- Optional Android Metadata Bridge:
  Included under bin\Assets\Bridge\android-utility-bridge.apk for explicit user
  installation via Applications / Settings -> Install Bridge. Never installed
  automatically.
