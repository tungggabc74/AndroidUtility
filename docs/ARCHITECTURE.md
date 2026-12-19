# Architecture Overview (v1.0 — WinUI 3 / .NET 10)

## Layers

1. **`AndroidUtility.Core` (`net10.0`)**
   - **`DeviceConnectionManager`**: Separates pure host ADB enumeration (`adb devices -l`) from targeted device enrichment, enforces explicit-disconnect isolation, bounded exponential backoff (`5s → 15s → 45s`), shared-ADB server awareness, and saved wireless endpoints.
   - **`DeviceSessionManager`**: Enforces a single active device working session with monotonic generation counters and per-session `CancellationTokenSource`.
   - **`AndroidBridgeService`**: Versioned Protocol v1 client querying the optional `com.androidutility.bridge` Android `ContentProvider` over ADB (`adb -s <serial> shell content read`), with bounded icon batches (max 25 per query) and compatibility verification.
   - **`AppMetadataCacheService`**: SHA-256 keyed per-device + per-Android-user + locale-validated metadata and PNG icon cache with per-package and full-device invalidation.
   - **`AppManagementService`**: Orchestrates ADB package enumeration + Bridge enrichment + Cache hydration without ever fabricating names from package identifiers.
2. **`AndroidUtility.App` (`net10.0-windows10.0.26100.0`, WinUI 3)**
   - Unpackaged WinUI 3 app with `WindowsAppSDKSelfContained=true` and native Windows 11 Fluent Design (`MicaBackdrop`, integrated TitleBar, `NavigationView`, `CommandBar`, `InfoBar`, `ContentDialog`).
3. **`android-bridge/` (Optional Android Companion APK)**
   - Java 11 / Android SDK 35 (`minSdk 24`), zero network permissions, exported `MetadataProvider` guarded by `Binder.getCallingUid()` (`SHELL_UID` / `ROOT_UID` / self only).
4. **`AndroidUtility.Tests` (`net10.0`, MSTest)**
   - Deterministic automated tests covering wireless lifecycle, backoff limits, shared-ADB transitions, bridge protocol, cache isolation/invalidation, and real application label search.
