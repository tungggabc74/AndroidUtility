# Android Utility Metadata Bridge

An optional, open-source Android companion APK (`com.androidutility.bridge`) that supplies authentic Android application metadata to **Android Utility** over ADB using Android's documented `PackageManager` and `ContentProvider` APIs.

## Privacy & Security Design

- **User opt-in only:** Never installed automatically. The user must click **Install Bridge** in Android Utility Settings.
- **No network server:** Requests **zero** network permissions (`INTERNET` is not declared) and opens no TCP/UDP ports.
- **On-demand execution:** Queried only when Android Utility calls `adb -s <serial> shell content read --uri content://com.androidutility.bridge.provider/v1/...`.
- **Caller isolation:** `MetadataProvider.enforceAdbCaller()` rejects calls from any UID other than `SHELL_UID (2000)`, `ROOT_UID (0)`, or self.
- **Package visibility (Android 11+ / API 30+):** Declares `android.permission.QUERY_ALL_PACKAGES` so `PackageManager.getInstalledPackages()` can resolve system and user application labels on Android 11–16. This permission is granted automatically at install time for ADB-sideloaded developer utilities (note: Google Play distribution would require Play policy review).

## Protocol v1

| Endpoint URI | Purpose |
| --- | --- |
| `content://com.androidutility.bridge.provider/v1/status` | Returns `protocolVersion`, `companionVersion`, `companionVersionCode`, `androidApi`, `locale`, `userId`, `hasQueryAllPackages`, and `status`. |
| `content://com.androidutility.bridge.provider/v1/packages` | Returns JSON array of all installed packages with `packageName`, `label`, `hasLabel`, `versionName`, `versionCode`, `isSystem`, `isEnabled`, `firstInstallTime`, `lastUpdateTime`, `sourceDir`, `splitSourceDirs`, `targetSdk`, `minSdk`, `installerPackage`, and `launchers[]` (component + launcher label). |
| `content://com.androidutility.bridge.provider/v1/icons?size=48&packages=pkg1,pkg2` | Returns bounded batches (max 40 per call) of Base64-encoded PNG icons rendered via `PackageManager.getApplicationIcon()`, supporting adaptive, vector, WebP, and split-APK icons. |

## Building the APK

### Option A: Direct Android SDK Build (Fast, No Gradle Download Required)

Requires JDK 11+ and Android SDK (`platforms/android-35` + `build-tools/35.x`):

```powershell
.\android-bridge\build-apk.ps1
```

Outputs `android-bridge\build\outputs\apk\android-utility-bridge.apk` and copies it into `src\AndroidUtility.App\Assets\Bridge\android-utility-bridge.apk`.

### Option B: Android Studio / Gradle

Open `android-bridge/` in Android Studio or run `gradle :app:assembleRelease`.
