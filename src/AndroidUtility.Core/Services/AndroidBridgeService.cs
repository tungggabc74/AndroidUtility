using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    /// <summary>
    /// Communicates with the optional Android Utility Companion Bridge APK on the selected Android device
    /// using Android's documented ContentProvider read stream over ADB (`adb -s serial shell content read`).
    /// No persistent network server is opened on the Android device.
    /// </summary>
    public sealed class AndroidBridgeService : IAndroidBridgeService
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly IAdbService _adbService;
        private readonly Func<string, bool> _fileExists;

        public AndroidBridgeService(IAdbService adbService, Func<string, bool> fileExists = null)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _fileExists = fileExists ?? File.Exists;
        }

        public string ResolveBridgeApkPath(string customApkPath = null)
        {
            if (!string.IsNullOrWhiteSpace(customApkPath) && _fileExists(customApkPath.Trim()))
            {
                return customApkPath.Trim();
            }

            var baseDir = AppContext.BaseDirectory ?? string.Empty;
            var candidates = new[]
            {
                Path.Combine(baseDir, "Assets", "Bridge", "android-utility-bridge.apk"),
                Path.Combine(baseDir, "tools", "bridge", "android-utility-bridge.apk"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "android-bridge", "build", "outputs", "apk", "android-utility-bridge.apk")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "android-bridge", "build", "outputs", "apk", "android-utility-bridge.apk"))
            };

            foreach (var c in candidates)
            {
                if (_fileExists(c))
                {
                    return c;
                }
            }

            return string.Empty;
        }

        public async Task<BridgeStatusInfo> GetStatusAsync(
            string deviceSerial,
            int userId = 0,
            string customApkPath = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var apkPath = ResolveBridgeApkPath(customApkPath);
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return new BridgeStatusInfo
                {
                    State = BridgeState.Unavailable,
                    ApkSourcePath = apkPath,
                    Message = "Select a connected Android device to check bridge status."
                };
            }

            // 1. Check whether companion package is installed on this device
            var pmPathRes = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "path", AppConstants.BridgePackageName },
                TimeSpan.FromSeconds(8),
                cancellationToken).ConfigureAwait(false);

            if (pmPathRes.StartFailed || pmPathRes.TimedOut || pmPathRes.Cancelled)
            {
                return new BridgeStatusInfo
                {
                    State = BridgeState.Unavailable,
                    ApkSourcePath = apkPath,
                    Message = "Unable to query device for Android Bridge: " + pmPathRes.CombinedError
                };
            }

            var isInstalled = !string.IsNullOrWhiteSpace(pmPathRes.StandardOutput) &&
                              pmPathRes.StandardOutput.IndexOf("package:", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isInstalled)
            {
                return new BridgeStatusInfo
                {
                    State = BridgeState.NotInstalled,
                    ApkSourcePath = apkPath,
                    Message = "Optional Android Metadata Bridge is not installed on this device. Install it in Settings to resolve real localized app names and icons."
                };
            }

            // 2. Query /v1/status via documented Android ContentProvider read over ADB
            var uri = "content://" + AppConstants.BridgeAuthority + "/v1/status";
            var statusArgs = BuildContentReadArgs(uri, userId);

            var statusRes = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                statusArgs,
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);

            var rawJson = ExtractJsonObject(statusRes.StandardOutput);
            if (!statusRes.IsSuccess || string.IsNullOrWhiteSpace(rawJson))
            {
                var detail = !string.IsNullOrWhiteSpace(statusRes.StandardError)
                    ? statusRes.StandardError.Trim()
                    : statusRes.CombinedError;

                return new BridgeStatusInfo
                {
                    State = BridgeState.Installed,
                    ApkSourcePath = apkPath,
                    Message = "Bridge APK is installed, but did not respond to status query. Try refreshing or reinstalling the bridge. " + detail
                };
            }

            try
            {
                var dto = JsonSerializer.Deserialize<BridgeStatusResponseDto>(rawJson, JsonOptions);
                if (dto == null)
                {
                    return new BridgeStatusInfo
                    {
                        State = BridgeState.Unavailable,
                        ApkSourcePath = apkPath,
                        Message = "Bridge returned an empty status payload."
                    };
                }

                if (!string.IsNullOrWhiteSpace(dto.Error))
                {
                    return new BridgeStatusInfo
                    {
                        State = BridgeState.Unavailable,
                        ProtocolVersion = dto.ProtocolVersion,
                        CompanionVersion = dto.CompanionVersion,
                        CompanionVersionCode = dto.CompanionVersionCode,
                        ApkSourcePath = apkPath,
                        Message = "Bridge error: " + dto.Error
                    };
                }

                var compatible = dto.ProtocolVersion == AppConstants.BridgeProtocolVersion &&
                                 dto.CompanionVersionCode >= AppConstants.MinSupportedBridgeVersionCode;

                return new BridgeStatusInfo
                {
                    State = compatible ? BridgeState.Ready : BridgeState.Incompatible,
                    ProtocolVersion = dto.ProtocolVersion,
                    CompanionVersion = string.IsNullOrWhiteSpace(dto.CompanionVersion) ? AppConstants.Unavailable : dto.CompanionVersion,
                    CompanionVersionCode = dto.CompanionVersionCode,
                    AndroidApi = dto.AndroidApi,
                    Locale = dto.Locale ?? string.Empty,
                    UserId = dto.UserId,
                    HasQueryAllPackages = dto.HasQueryAllPackages,
                    ApkSourcePath = apkPath,
                    Message = compatible
                        ? "Bridge v" + dto.CompanionVersion + " (protocol v" + dto.ProtocolVersion + ") ready."
                        : "Incompatible bridge protocol v" + dto.ProtocolVersion + " (expected v" + AppConstants.BridgeProtocolVersion + "). Reinstall or update the companion APK."
                };
            }
            catch (Exception ex)
            {
                return new BridgeStatusInfo
                {
                    State = BridgeState.Unavailable,
                    ApkSourcePath = apkPath,
                    Message = "Failed to parse bridge status response: " + ex.Message
                };
            }
        }

        public async Task<AppOperationResult> InstallBridgeAsync(
            string deviceSerial,
            string explicitApkPath = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var apkPath = ResolveBridgeApkPath(explicitApkPath);
            if (string.IsNullOrWhiteSpace(apkPath) || !_fileExists(apkPath))
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Bridge APK file was not found.",
                    Details = "Build android-bridge/build-apk.ps1 or select a built android-utility-bridge.apk in Settings.",
                    ExitCode = -1
                };
            }

            var installRes = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "install", "-r", "-g", apkPath },
                TimeSpan.FromMinutes(2),
                cancellationToken).ConfigureAwait(false);

            var combined = ((installRes.StandardOutput ?? string.Empty) + "\n" + (installRes.StandardError ?? string.Empty)).Trim();
            if (!installRes.IsSuccess || combined.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Failed to install Android Metadata Bridge.",
                    Details = PackageInfoParser.TranslateAdbError(combined, installRes.CombinedError),
                    ExitCode = installRes.ExitCode
                };
            }

            return new AppOperationResult
            {
                Success = true,
                Summary = "Installed Android Metadata Bridge successfully.",
                Details = combined,
                ExitCode = installRes.ExitCode
            };
        }

        public async Task<BridgeMetadataFetchResult> FetchPackagesMetadataAsync(
            string deviceSerial,
            int userId = 0,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var uri = "content://" + AppConstants.BridgeAuthority + "/v1/packages" + (forceRefresh ? "?refresh=1" : string.Empty);
            var args = BuildContentReadArgs(uri, userId);

            var res = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                args,
                TimeSpan.FromSeconds(30),
                cancellationToken).ConfigureAwait(false);

            var rawJson = ExtractJsonObject(res.StandardOutput);
            if (!res.IsSuccess || string.IsNullOrWhiteSpace(rawJson))
            {
                return new BridgeMetadataFetchResult
                {
                    Success = false,
                    ErrorMessage = "Failed to read package metadata from Android Bridge: " + res.CombinedError
                };
            }

            try
            {
                var dto = JsonSerializer.Deserialize<BridgePackagesResponseDto>(rawJson, JsonOptions);
                if (dto == null)
                {
                    return new BridgeMetadataFetchResult
                    {
                        Success = false,
                        ErrorMessage = "Android Bridge returned an empty package list."
                    };
                }

                if (dto.ProtocolVersion != AppConstants.BridgeProtocolVersion)
                {
                    return new BridgeMetadataFetchResult
                    {
                        Success = false,
                        ErrorMessage = "Bridge protocol mismatch: device reported v" + dto.ProtocolVersion +
                                       ", expected v" + AppConstants.BridgeProtocolVersion + "."
                    };
                }

                if (!string.IsNullOrWhiteSpace(dto.Error))
                {
                    return new BridgeMetadataFetchResult
                    {
                        Success = false,
                        ErrorMessage = dto.Error
                    };
                }

                var apps = new List<InstalledApplication>(dto.Packages != null ? dto.Packages.Count : 0);
                if (dto.Packages != null)
                {
                    foreach (var item in dto.Packages)
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.PackageName))
                        {
                            continue;
                        }

                        // Strict label integrity: use resolved Android label if present, otherwise exact PackageName (never fabricate!)
                        var hasLabel = item.HasLabel && !string.IsNullOrWhiteSpace(item.Label);
                        var displayName = hasLabel ? item.Label.Trim() : item.PackageName;
                        var labelSource = hasLabel ? AppLabelSource.AndroidBridge : AppLabelSource.PackageIdentifierFallback;

                        var launchers = new List<LauncherActivityInfo>();
                        if (item.Launchers != null)
                        {
                            foreach (var l in item.Launchers)
                            {
                                if (l != null && !string.IsNullOrWhiteSpace(l.Component))
                                {
                                    launchers.Add(new LauncherActivityInfo
                                    {
                                        ComponentName = l.Component.Trim(),
                                        Label = l.Label != null ? l.Label.Trim() : string.Empty
                                    });
                                }
                            }
                        }

                        var primaryLauncher = launchers.FirstOrDefault();
                        var apkPath = !string.IsNullOrWhiteSpace(item.SourceDir) ? item.SourceDir.Trim() : AppConstants.Unavailable;

                        apps.Add(new InstalledApplication
                        {
                            PackageName = item.PackageName.Trim(),
                            ApplicationName = displayName,
                            LabelSource = labelSource,
                            MetadataAvailability = hasLabel ? AppMetadataAvailability.FullBridge : AppMetadataAvailability.Partial,
                            VersionName = !string.IsNullOrWhiteSpace(item.VersionName) ? item.VersionName : AppConstants.Unavailable,
                            VersionCode = item.VersionCode > 0 ? item.VersionCode.ToString(CultureInfo.InvariantCulture) : AppConstants.Unavailable,
                            IsSystemApp = item.IsSystem,
                            IsEnabled = item.IsEnabled,
                            ApkPath = apkPath,
                            SplitApkPaths = item.SplitSourceDirs != null ? item.SplitSourceDirs.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() : new List<string>(),
                            InstallLocation = PackageInfoParser.InferInstallLocation(apkPath, item.IsSystem),
                            TargetSdk = item.TargetSdk > 0 ? item.TargetSdk.ToString(CultureInfo.InvariantCulture) : AppConstants.Unavailable,
                            MinSdk = item.MinSdk > 0 ? item.MinSdk.ToString(CultureInfo.InvariantCulture) : AppConstants.Unavailable,
                            FirstInstallTime = FormatEpochMs(item.FirstInstallTimeMs),
                            LastUpdateTime = FormatEpochMs(item.LastUpdateTimeMs),
                            InstallerPackageName = !string.IsNullOrWhiteSpace(item.InstallerPackage) ? item.InstallerPackage : AppConstants.Unavailable,
                            LaunchableActivity = primaryLauncher != null ? primaryLauncher.ComponentName : AppConstants.Unavailable,
                            LauncherLabel = primaryLauncher != null ? primaryLauncher.Label : string.Empty,
                            LauncherActivities = launchers,
                            AndroidUserId = dto.UserId,
                            ResolvedLocale = dto.Locale ?? string.Empty
                        });
                    }
                }

                return new BridgeMetadataFetchResult
                {
                    Success = true,
                    IsPartial = dto.Partial,
                    Locale = dto.Locale ?? string.Empty,
                    UserId = dto.UserId,
                    Applications = apps,
                    Warnings = dto.Warnings ?? new List<string>()
                };
            }
            catch (Exception ex)
            {
                return new BridgeMetadataFetchResult
                {
                    Success = false,
                    ErrorMessage = "Failed to parse bridge packages metadata: " + ex.Message
                };
            }
        }

        public async Task<IDictionary<string, byte[]>> FetchIconsBatchAsync(
            string deviceSerial,
            IReadOnlyList<string> packageNames,
            int userId = 0,
            int iconSizePx = 48,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(deviceSerial) || packageNames == null || packageNames.Count == 0)
            {
                return result;
            }

            // Keep batches bounded (max 25 packages per query) to stay well within Android URI & memory limits
            const int batchSize = 25;
            for (var i = 0; i < packageNames.Count; i += batchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var batch = packageNames.Skip(i).Take(batchSize).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
                if (batch.Count == 0) continue;

                var encodedPackages = Uri.EscapeDataString(string.Join(",", batch));
                var uri = "content://" + AppConstants.BridgeAuthority + "/v1/icons/" + iconSizePx + "?packages=" + encodedPackages;
                var args = BuildContentReadArgs(uri, userId);

                var res = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    args,
                    TimeSpan.FromSeconds(20),
                    cancellationToken).ConfigureAwait(false);

                var rawJson = ExtractJsonObject(res.StandardOutput);
                if (!res.IsSuccess || string.IsNullOrWhiteSpace(rawJson))
                {
                    continue;
                }

                try
                {
                    var dto = JsonSerializer.Deserialize<BridgeIconsResponseDto>(rawJson, JsonOptions);
                    if (dto?.Icons == null) continue;

                    foreach (var kvp in dto.Icons)
                    {
                        if (string.IsNullOrWhiteSpace(kvp.Key) || string.IsNullOrWhiteSpace(kvp.Value)) continue;
                        try
                        {
                            result[kvp.Key] = Convert.FromBase64String(kvp.Value);
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                    // Partial batch failure should not abort remaining icon batches
                }
            }

            return result;
        }

        private static IReadOnlyList<string> BuildContentReadArgs(string uri, int userId)
        {
            var args = new List<string> { "shell", "content", "read" };
            if (userId > 0)
            {
                args.Add("--user");
                args.Add(userId.ToString(CultureInfo.InvariantCulture));
            }
            args.Add("--uri");
            args.Add(uri);
            return args;
        }

        private static string ExtractJsonObject(string rawOutput)
        {
            if (string.IsNullOrWhiteSpace(rawOutput))
            {
                return string.Empty;
            }

            var start = rawOutput.IndexOf('{');
            var end = rawOutput.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                return string.Empty;
            }

            return rawOutput.Substring(start, end - start + 1);
        }

        private static string FormatEpochMs(long epochMs)
        {
            if (epochMs <= 0)
            {
                return AppConstants.Unavailable;
            }

            try
            {
                var dt = DateTimeOffset.FromUnixTimeMilliseconds(epochMs).LocalDateTime;
                return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            catch
            {
                return AppConstants.Unavailable;
            }
        }
    }
}
