# Manual Testing Guide (Physical Devices & Emulators)

Automated tests in `AndroidUtility.Tests` verify parsing, session switching, targeting, settings persistence, scrcpy archive validation, and error handling without hardware. Use this checklist to verify end-to-end behavior against real Android hardware or Android Emulators.

## Prerequisites

- Official Android SDK Platform-Tools (`adb.exe`)
- At least one physical Android device (with USB debugging enabled) and/or Android Emulator
- Ideally two connected devices (e.g., 1 physical phone + 1 emulator) to test multi-device session switching
- An official Windows `scrcpy-win64-v*.zip` release archive
- Sample test `.apk` file(s) located in a folder whose path **contains spaces** (for example, `C:\Temp\My Test APKs\sample app.apk`)

---

## 1. Missing ADB & Configuration Flow

1. Temporarily clear or point `Settings → ADB` to a nonexistent path and restart the app.
2. Verify the **ADB Required** setup screen appears clearly without crashing.
3. Place `platform-tools` in a directory containing spaces (e.g. `C:\Temp\Platform Tools Test\platform-tools\adb.exe`), select it via **Select Platform Tools Folder...**, and verify ADB version is detected and saved across app restarts.

## 2. Device Discovery & Single Active Session

1. Connect **Device A** and **Device B** (or an emulator).
2. Verify both appear in the left sidebar with manufacturer/model, serial, Online status, Android version/API level, connection type (`USB` / `Wi-Fi` / `Emulator`), and battery %.
3. Disconnect USB debugging authorization (revoke authorizations on phone) and reconnect — verify the sidebar displays **Unauthorized** and the Dashboard shows clear authorization guidance instead of errors.
4. Re-authorize and verify the status transitions to **Online** automatically.

## 3. Device Switching While Logcat Is Active

1. Select **Device A**, navigate to **Logcat**, and click **Start**.
2. Confirm live log entries stream smoothly and auto-scroll works while filtering by level (`Warning` / `Error`), tag, PID, and package.
3. Click **Clear Display** and verify displayed rows clear while `adb -s <DeviceA> logcat -d` still has the device's buffer intact.
4. While Logcat is actively streaming on **Device A**, click **Device B** in the sidebar.
5. Verify:
   - Device A's Logcat stream stops immediately (`Logcat Live` badge disappears from bottom status bar).
   - Logcat, Dashboard, Device Info, and Applications views clear immediately and load **Device B**'s data.
   - No delayed entries from Device A appear under Device B.

## 4. Disconnection Mid-Operation

1. Start a Dashboard Refresh, Application list reload, or Logcat stream on a USB-connected device.
2. Physically unplug the USB cable mid-operation.
3. Verify the UI remains responsive, shows a clear error or disconnection notice, removes the disconnected device on next poll/refresh, and does not hang or crash.

## 5. Device Information Accuracy

1. Inspect **Dashboard** and **Device Info** on the connected device.
2. Verify Device, Android, CPU, GPU, Memory, Storage (visual usage bars), Display, and Battery cards match values from `adb shell getprop`, `dumpsys battery`, `wm size`, `df -k`, etc.
3. Confirm any unsupported manufacturer fields display `Unavailable`.
4. Test **Copy Section** and **Copy Full Report** buttons and paste into Notepad.

## 6. Application Manager & Spaces in Paths

1. Open **Applications** and verify search, column sorting, and `User Apps` / `System Apps` / `Enabled` / `Disabled` filters.
2. Select a user app and verify version metadata, APK path, launchable activity, and extracted icon (where available) appear in the detail panel.
3. Drag and drop an `.apk` from a folder with spaces in its path (`C:\Temp\My Test APKs\sample app.apk`) onto the Applications panel. Verify installation succeeds and the list refreshes.
4. Test **Install Split APKs...** by selecting multiple split `.apk` files (or an `.apks` bundle).
5. Test **Launch**, **Force Stop**, **Clear Data** (confirm warning dialog appears and Cancel aborts it), and **Uninstall** (confirm warning dialog appears).

## 7. scrcpy Import & Screen Mirroring

1. Open **Settings → scrcpy Integration** and attempt importing a non-scrcpy ZIP — verify it is rejected cleanly with a clear error message.
2. Import an official Windows `scrcpy-win64-v*.zip` archive. Verify the version is detected and extracted inside the managed tools folder.
3. Open **Screen Mirroring**, adjust resolution, FPS, orientation, audio, and window title, and click **Mirror Device**.
4. Verify scrcpy opens targeting ONLY the selected device serial (`-s <serial>`), check the output log confirms the configured `ADB` path was passed, and verify **Stop Session** terminates scrcpy cleanly.
5. Test **Replace from ZIP** and **Remove Managed Copy** in Settings.

## 8. ADB Console

1. Run a host command (`devices -l` or `version`) and verify the `[HOST]` scope indicator.
2. Run a device command (`shell getprop ro.product.model`) and verify it executes with `[DEVICE: <serial>] adb -s <serial> ...`.
3. Run a quoted path command with spaces (e.g., `shell ls "/sdcard/Download"`).
4. Enter bare `shell` and verify the console displays a clear explanation about non-interactive input limitations instead of hanging.
5. Run a long command (e.g., `logcat` or `shell ping 127.0.0.1`) and click **Cancel** to verify responsive cancellation.
6. Test Up/Down arrow history navigation, Copy Output, and Save Output.

## 9. Themes & Persistence

1. Open **Settings → Appearance & Android-Inspired Themes**.
2. Switch between `Default`, `Classic Android`, `Holo`, `Material`, and `Material You` in both `Light` and `Dark` modes; verify contrast, legibility, and keyboard navigation remain crisp.
3. Switch Theme Mode to `Automatic` and select devices with different Android API levels (e.g., API 19 vs API 29 vs API 34 emulator) to confirm automatic era theme switching.
4. Resize/move the window, close, and relaunch — verify window geometry, theme, ADB path, and preferences persist.
