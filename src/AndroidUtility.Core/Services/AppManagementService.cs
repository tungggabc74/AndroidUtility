using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    public sealed class AppManagementService : IAppManagementService
    {
        private readonly IAdbService _adbService;
        private readonly IAndroidBridgeService _bridgeService;
        private readonly IAppMetadataCacheService _cacheService;

        public AppManagementService(
            IAdbService adbService,
            IAndroidBridgeService bridgeService = null,
            IAppMetadataCacheService cacheService = null)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _bridgeService = bridgeService;
            _cacheService = cacheService;
        }

        public async Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await LoadApplicationsAsync(deviceSerial, false, 0, null, cancellationToken).ConfigureAwait(false);
            return result.Applications;
        }

        public async Task<AppListLoadResult> LoadApplicationsAsync(
            string deviceSerial,
            bool forceRefreshMetadata = false,
            int userId = 0,
            string deviceLocale = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new ArgumentException("Device serial is required.", nameof(deviceSerial));
            }

            var loadResult = new AppListLoadResult
            {
                AndroidUserId = userId,
                DeviceLocale = deviceLocale ?? string.Empty
            };

            if (forceRefreshMetadata && _cacheService != null)
            {
                _cacheService.InvalidateDevice(deviceSerial, userId);
            }

            // 1. Check optional Android Metadata Bridge status if configured
            BridgeStatusInfo bridgeStatus = null;
            if (_bridgeService != null)
            {
                bridgeStatus = await _bridgeService.GetStatusAsync(deviceSerial, userId, null, cancellationToken).ConfigureAwait(false);
                loadResult.BridgeStatus = bridgeStatus;
                if (!string.IsNullOrWhiteSpace(bridgeStatus.Locale))
                {
                    loadResult.DeviceLocale = bridgeStatus.Locale;
                }
            }
            else
            {
                loadResult.BridgeStatus = new BridgeStatusInfo
                {
                    State = BridgeState.Unavailable,
                    Message = "Android Metadata Bridge service is not configured."
                };
            }

            // 2. Load base ADB package list (authoritative list of installed packages, paths, system/enabled flags)
            var adbApps = await LoadBasicAdbPackagesAsync(deviceSerial, userId, cancellationToken).ConfigureAwait(false);
            var appByPkg = adbApps.ToDictionary(a => a.PackageName, StringComparer.OrdinalIgnoreCase);

            // 3. Apply valid cached metadata when not forcing refresh (strictly scoped to device + userId + locale)
            var cache = !forceRefreshMetadata && _cacheService != null
                ? _cacheService.Load(deviceSerial, userId, loadResult.DeviceLocale)
                : null;

            var allCachedAndFresh = false;
            if (cache != null && cache.Entries.Count > 0 && bridgeStatus != null && bridgeStatus.IsReady)
            {
                var missingOrChanged = 0;
                foreach (var app in adbApps)
                {
                    if (cache.Entries.TryGetValue(app.PackageName, out var entry) &&
                        string.Equals(entry.VersionCode, app.VersionCode, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(entry.VersionName, app.VersionName, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyCachedEntry(app, entry);
                    }
                    else
                    {
                        missingOrChanged++;
                    }
                }

                if (missingOrChanged == 0)
                {
                    allCachedAndFresh = true;
                    loadResult.UsedCache = true;
                }
            }

            // 4. Query Android Metadata Bridge for authoritative PackageManager labels & metadata when ready and needed
            if (bridgeStatus != null && bridgeStatus.IsReady && !allCachedAndFresh)
            {
                var bridgeFetch = await _bridgeService.FetchPackagesMetadataAsync(
                    deviceSerial,
                    userId,
                    forceRefreshMetadata,
                    cancellationToken).ConfigureAwait(false);

                if (bridgeFetch.Success)
                {
                    loadResult.IsPartialResult = bridgeFetch.IsPartial;
                    if (!string.IsNullOrWhiteSpace(bridgeFetch.Locale))
                    {
                        loadResult.DeviceLocale = bridgeFetch.Locale;
                    }

                    if (bridgeFetch.Warnings != null && bridgeFetch.Warnings.Count > 0)
                    {
                        loadResult.WarningMessage = string.Join(" ", bridgeFetch.Warnings);
                    }

                    foreach (var bridgeApp in bridgeFetch.Applications)
                    {
                        if (appByPkg.TryGetValue(bridgeApp.PackageName, out var target))
                        {
                            MergeBridgeMetadata(target, bridgeApp);
                        }
                        else
                        {
                            appByPkg[bridgeApp.PackageName] = bridgeApp;
                            adbApps.Add(bridgeApp);
                        }
                    }

                    if (_cacheService != null)
                    {
                        _cacheService.Save(deviceSerial, userId, loadResult.DeviceLocale, adbApps);
                    }
                }
                else
                {
                    loadResult.IsPartialResult = true;
                    loadResult.WarningMessage = bridgeFetch.ErrorMessage;
                }
            }

            // 5. Hydrate any cached icons immediately from disk (device + user scoped)
            if (_cacheService != null && adbApps.Count > 0)
            {
                var cachedIcons = _cacheService.LoadIcons(deviceSerial, userId, adbApps.Select(a => a.PackageName));
                foreach (var app in adbApps)
                {
                    if (cachedIcons.TryGetValue(app.PackageName, out var iconBytes))
                    {
                        app.IconBytes = iconBytes;
                    }
                }
            }

            loadResult.Applications = adbApps
                .OrderBy(a => a.IsSystemApp)
                .ThenBy(a => a.ApplicationName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return loadResult;
        }

        public async Task<IDictionary<string, byte[]>> LoadApplicationIconsBatchAsync(
            string deviceSerial,
            IReadOnlyList<string> packageNames,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (_bridgeService == null || string.IsNullOrWhiteSpace(deviceSerial) || packageNames == null || packageNames.Count == 0)
            {
                return new Dictionary<string, byte[]>();
            }

            var fetched = await _bridgeService.FetchIconsBatchAsync(deviceSerial, packageNames, userId, 48, cancellationToken)
                .ConfigureAwait(false);

            if (_cacheService != null && fetched.Count > 0)
            {
                _cacheService.SaveIcons(deviceSerial, userId, fetched);
            }

            return fetched;
        }

        private async Task<List<InstalledApplication>> LoadBasicAdbPackagesAsync(
            string deviceSerial,
            int userId,
            CancellationToken cancellationToken)
        {
            var timeout = TimeSpan.FromSeconds(25);
            var userArgs = userId > 0 ? new[] { "--user", userId.ToString() } : Array.Empty<string>();

            var allArgs = new List<string> { "shell", "pm", "list", "packages", "-f" };
            allArgs.AddRange(userArgs);
            var sysArgs = new List<string> { "shell", "pm", "list", "packages", "-s" };
            sysArgs.AddRange(userArgs);
            var disArgs = new List<string> { "shell", "pm", "list", "packages", "-d" };
            disArgs.AddRange(userArgs);

            var allTask = _adbService.ExecuteDeviceCommandAsync(deviceSerial, allArgs, timeout, cancellationToken);
            var systemTask = _adbService.ExecuteDeviceCommandAsync(deviceSerial, sysArgs, timeout, cancellationToken);
            var disabledTask = _adbService.ExecuteDeviceCommandAsync(deviceSerial, disArgs, timeout, cancellationToken);
            var dumpsysTask = _adbService.ExecuteDeviceCommandAsync(
                deviceSerial, new[] { "shell", "dumpsys", "package", "packages" }, TimeSpan.FromSeconds(35), cancellationToken);

            await Task.WhenAll(allTask, systemTask, disabledTask, dumpsysTask).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (!allTask.Result.IsSuccess)
            {
                throw new InvalidOperationException(
                    PackageInfoParser.TranslateAdbError(
                        allTask.Result.CombinedError,
                        "Failed to list installed packages on device " + deviceSerial + "."));
            }

            var pathMap = PackageInfoParser.ParsePackagesWithPaths(allTask.Result.StandardOutput);
            var systemSet = systemTask.Result.IsSuccess
                ? PackageInfoParser.ParsePackageNames(systemTask.Result.StandardOutput)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var disabledSet = disabledTask.Result.IsSuccess
                ? PackageInfoParser.ParsePackageNames(disabledTask.Result.StandardOutput)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dumpsysMap = dumpsysTask.Result.IsSuccess
                ? PackageInfoParser.ParseDumpsysPackages(dumpsysTask.Result.StandardOutput)
                : new Dictionary<string, PackageDumpsysMetadata>(StringComparer.OrdinalIgnoreCase);

            var apps = new List<InstalledApplication>(pathMap.Count);
            foreach (var kvp in pathMap)
            {
                var packageName = kvp.Key;
                var apkPath = kvp.Value;

                dumpsysMap.TryGetValue(packageName, out var meta);

                var isSystem = systemSet.Contains(packageName) || (meta != null && meta.IsSystemFlag == true);
                var isEnabled = !disabledSet.Contains(packageName);
                if (meta != null && meta.IsEnabledFlag.HasValue && disabledSet.Count == 0)
                {
                    isEnabled = meta.IsEnabledFlag.Value;
                }

                var effectiveApkPath = !string.IsNullOrWhiteSpace(apkPath) && apkPath != AppConstants.Unavailable
                    ? apkPath
                    : (meta != null ? meta.CodePath : AppConstants.Unavailable);

                // NEVER fabricate display names from package segments: fallback is the exact package identifier!
                apps.Add(new InstalledApplication
                {
                    PackageName = packageName,
                    ApplicationName = packageName,
                    LabelSource = AppLabelSource.PackageIdentifierFallback,
                    MetadataAvailability = AppMetadataAvailability.BasicAdbOnly,
                    ApkPath = effectiveApkPath,
                    InstallLocation = PackageInfoParser.InferInstallLocation(effectiveApkPath, isSystem),
                    IsSystemApp = isSystem,
                    IsEnabled = isEnabled,
                    VersionName = meta != null ? meta.VersionName : AppConstants.Unavailable,
                    VersionCode = meta != null ? meta.VersionCode : AppConstants.Unavailable,
                    TargetSdk = meta != null ? meta.TargetSdk : AppConstants.Unavailable,
                    MinSdk = meta != null ? meta.MinSdk : AppConstants.Unavailable,
                    FirstInstallTime = meta != null ? meta.FirstInstallTime : AppConstants.Unavailable,
                    LastUpdateTime = meta != null ? meta.LastUpdateTime : AppConstants.Unavailable,
                    InstallerPackageName = meta != null ? meta.InstallerPackageName : AppConstants.Unavailable,
                    UserId = meta != null ? meta.UserId : AppConstants.Unavailable,
                    AndroidUserId = userId
                });
            }

            return apps;
        }

        private static void ApplyCachedEntry(InstalledApplication target, CachedAppMetadataEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.ApplicationName))
            {
                target.ApplicationName = entry.ApplicationName;
                target.LabelSource = entry.LabelSource == AppLabelSource.AndroidBridge
                    ? AppLabelSource.CachedBridge
                    : entry.LabelSource;
                target.MetadataAvailability = entry.MetadataAvailability;
            }

            if (!string.IsNullOrWhiteSpace(entry.LauncherLabel)) target.LauncherLabel = entry.LauncherLabel;
            if (!string.IsNullOrWhiteSpace(entry.LaunchableActivity) && entry.LaunchableActivity != AppConstants.Unavailable)
                target.LaunchableActivity = entry.LaunchableActivity;
            if (entry.LauncherActivities != null && entry.LauncherActivities.Count > 0)
                target.LauncherActivities = entry.LauncherActivities;
            if (entry.SplitApkPaths != null && entry.SplitApkPaths.Count > 0)
                target.SplitApkPaths = entry.SplitApkPaths;
        }

        private static void MergeBridgeMetadata(InstalledApplication target, InstalledApplication bridgeApp)
        {
            // Never overwrite a real PackageName; only enrich metadata for the exact matching package
            target.ApplicationName = bridgeApp.ApplicationName;
            target.LabelSource = bridgeApp.LabelSource;
            target.MetadataAvailability = bridgeApp.MetadataAvailability;
            target.ResolvedLocale = bridgeApp.ResolvedLocale;

            if (bridgeApp.VersionName != AppConstants.Unavailable) target.VersionName = bridgeApp.VersionName;
            if (bridgeApp.VersionCode != AppConstants.Unavailable) target.VersionCode = bridgeApp.VersionCode;
            if (bridgeApp.ApkPath != AppConstants.Unavailable) target.ApkPath = bridgeApp.ApkPath;
            if (bridgeApp.SplitApkPaths != null && bridgeApp.SplitApkPaths.Count > 0) target.SplitApkPaths = bridgeApp.SplitApkPaths;
            if (bridgeApp.TargetSdk != AppConstants.Unavailable) target.TargetSdk = bridgeApp.TargetSdk;
            if (bridgeApp.MinSdk != AppConstants.Unavailable) target.MinSdk = bridgeApp.MinSdk;
            if (bridgeApp.FirstInstallTime != AppConstants.Unavailable) target.FirstInstallTime = bridgeApp.FirstInstallTime;
            if (bridgeApp.LastUpdateTime != AppConstants.Unavailable) target.LastUpdateTime = bridgeApp.LastUpdateTime;
            if (bridgeApp.InstallerPackageName != AppConstants.Unavailable) target.InstallerPackageName = bridgeApp.InstallerPackageName;
            if (bridgeApp.LaunchableActivity != AppConstants.Unavailable) target.LaunchableActivity = bridgeApp.LaunchableActivity;
            if (!string.IsNullOrWhiteSpace(bridgeApp.LauncherLabel)) target.LauncherLabel = bridgeApp.LauncherLabel;
            if (bridgeApp.LauncherActivities != null && bridgeApp.LauncherActivities.Count > 0)
                target.LauncherActivities = bridgeApp.LauncherActivities;
        }

        public async Task<InstalledApplication> GetApplicationDetailsAsync(
            string deviceSerial,
            InstalledApplication application,
            bool tryExtractIcon = true,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (application == null)
            {
                throw new ArgumentNullException(nameof(application));
            }

            var dumpsysTask = _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "dumpsys", "package", application.PackageName },
                TimeSpan.FromSeconds(12),
                cancellationToken);

            var resolveTask = _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "cmd", "package", "resolve-activity", "--brief", application.PackageName },
                TimeSpan.FromSeconds(8),
                cancellationToken);

            await Task.WhenAll(dumpsysTask, resolveTask).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (dumpsysTask.Result.IsSuccess)
            {
                var parsed = PackageInfoParser.ParseDumpsysPackages(dumpsysTask.Result.StandardOutput);
                if (parsed.TryGetValue(application.PackageName, out var meta))
                {
                    if (meta.VersionName != AppConstants.Unavailable) application.VersionName = meta.VersionName;
                    if (meta.VersionCode != AppConstants.Unavailable) application.VersionCode = meta.VersionCode;
                    if (meta.TargetSdk != AppConstants.Unavailable) application.TargetSdk = meta.TargetSdk;
                    if (meta.MinSdk != AppConstants.Unavailable) application.MinSdk = meta.MinSdk;
                    if (meta.FirstInstallTime != AppConstants.Unavailable) application.FirstInstallTime = meta.FirstInstallTime;
                    if (meta.LastUpdateTime != AppConstants.Unavailable) application.LastUpdateTime = meta.LastUpdateTime;
                    if (meta.InstallerPackageName != AppConstants.Unavailable) application.InstallerPackageName = meta.InstallerPackageName;
                    if (meta.UserId != AppConstants.Unavailable) application.UserId = meta.UserId;
                }
            }

            if (resolveTask.Result.IsSuccess && application.LaunchableActivity == AppConstants.Unavailable)
            {
                application.LaunchableActivity = PackageInfoParser.ParseResolvedActivity(resolveTask.Result.StandardOutput);
            }

            if (tryExtractIcon && application.IconBytes == null)
            {
                // Prefer bridge icon if available, otherwise fall back to APK PNG extraction
                if (_bridgeService != null)
                {
                    var icons = await LoadApplicationIconsBatchAsync(
                        deviceSerial,
                        new[] { application.PackageName },
                        application.AndroidUserId,
                        cancellationToken).ConfigureAwait(false);

                    if (icons.TryGetValue(application.PackageName, out var bridgeIcon))
                    {
                        application.IconBytes = bridgeIcon;
                    }
                }

                if (application.IconBytes == null &&
                    !string.IsNullOrWhiteSpace(application.ApkPath) &&
                    application.ApkPath != AppConstants.Unavailable &&
                    application.ApkPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    application.IconBytes = await TryExtractApkIconAsync(deviceSerial, application.ApkPath, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return application;
        }

        private async Task<byte[]> TryExtractApkIconAsync(
            string deviceSerial,
            string remoteApkPath,
            CancellationToken cancellationToken)
        {
            var tempApk = Path.Combine(Path.GetTempPath(), "AndroidUtility_icon_" + Guid.NewGuid().ToString("N") + ".apk");
            try
            {
                var pullRes = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "pull", remoteApkPath, tempApk },
                    TimeSpan.FromSeconds(12),
                    cancellationToken).ConfigureAwait(false);

                if (!pullRes.IsSuccess || !File.Exists(tempApk))
                {
                    return null;
                }

                return ExtractBestLauncherPngFromApk(tempApk);
            }
            catch
            {
                return null;
            }
            finally
            {
                try { if (File.Exists(tempApk)) File.Delete(tempApk); } catch { }
            }
        }

        public static byte[] ExtractBestLauncherPngFromApk(string apkFilePath)
        {
            if (string.IsNullOrWhiteSpace(apkFilePath) || !File.Exists(apkFilePath))
            {
                return null;
            }

            try
            {
                using (var archive = ZipFile.OpenRead(apkFilePath))
                {
                    var candidates = archive.Entries
                        .Where(e =>
                            e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                            (e.FullName.IndexOf("ic_launcher", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             e.FullName.IndexOf("app_icon", StringComparison.OrdinalIgnoreCase) >= 0) &&
                            e.FullName.IndexOf("foreground", StringComparison.OrdinalIgnoreCase) < 0 &&
                            e.FullName.IndexOf("background", StringComparison.OrdinalIgnoreCase) < 0 &&
                            e.Length > 0 &&
                            e.Length < 512 * 1024)
                        .OrderByDescending(ScoreIconEntry)
                        .ToList();

                    var best = candidates.FirstOrDefault();
                    if (best == null) return null;

                    using (var stream = best.Open())
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static int ScoreIconEntry(ZipArchiveEntry entry)
        {
            var name = entry.FullName.ToLowerInvariant();
            var score = 0;
            if (name.Contains("xxxhdpi")) score += 500;
            else if (name.Contains("xxhdpi")) score += 400;
            else if (name.Contains("xhdpi")) score += 300;
            else if (name.Contains("hdpi")) score += 200;
            else if (name.Contains("mdpi")) score += 100;

            if (name.Contains("mipmap")) score += 50;
            if (name.EndsWith("/ic_launcher.png")) score += 40;
            else if (name.EndsWith("/ic_launcher_round.png")) score += 35;

            return score;
        }

        public async Task<AppOperationResult> InstallApkAsync(
            string deviceSerial,
            string apkPath,
            ApkInstallOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(apkPath) || !File.Exists(apkPath))
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "APK file not found.",
                    Details = "The selected APK file does not exist: " + apkPath,
                    ExitCode = -1
                };
            }

            if (apkPath.EndsWith(".apks", StringComparison.OrdinalIgnoreCase))
            {
                return await InstallApksBundleAsync(deviceSerial, apkPath, options, cancellationToken)
                    .ConfigureAwait(false);
            }

            var opts = options ?? new ApkInstallOptions();
            var args = new List<string> { "install" };
            if (opts.ReplaceExisting) args.Add("-r");
            if (opts.AllowDowngrade) args.Add("-d");
            if (opts.GrantRuntimePermissions) args.Add("-g");
            args.Add(apkPath);

            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial, args, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);

            var opRes = BuildOperationResult(
                result,
                "Installed " + Path.GetFileName(apkPath) + " successfully.",
                "Failed to install " + Path.GetFileName(apkPath) + ".");

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidateDevice(deviceSerial);
            }

            return opRes;
        }

        public async Task<AppOperationResult> InstallMultipleApksAsync(
            string deviceSerial,
            IReadOnlyList<string> apkPaths,
            ApkInstallOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (apkPaths == null || apkPaths.Count == 0)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "No APK files selected.",
                    Details = "Select at least one APK file to install.",
                    ExitCode = -1
                };
            }

            if (apkPaths.Count == 1)
            {
                return await InstallApkAsync(deviceSerial, apkPaths[0], options, cancellationToken).ConfigureAwait(false);
            }

            var missing = apkPaths.FirstOrDefault(p => string.IsNullOrWhiteSpace(p) || !File.Exists(p));
            if (missing != null)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "One or more split APK files were not found.",
                    Details = "Missing file: " + missing,
                    ExitCode = -1
                };
            }

            var opts = options ?? new ApkInstallOptions();
            var args = new List<string> { "install-multiple" };
            if (opts.ReplaceExisting) args.Add("-r");
            if (opts.AllowDowngrade) args.Add("-d");
            if (opts.GrantRuntimePermissions) args.Add("-g");
            args.AddRange(apkPaths);

            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial, args, TimeSpan.FromMinutes(4), cancellationToken).ConfigureAwait(false);

            var opRes = BuildOperationResult(
                result,
                "Installed split APK bundle (" + apkPaths.Count + " files) successfully.",
                "Split APK installation failed.");

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidateDevice(deviceSerial);
            }

            return opRes;
        }

        private async Task<AppOperationResult> InstallApksBundleAsync(
            string deviceSerial,
            string apksBundlePath,
            ApkInstallOptions options,
            CancellationToken cancellationToken)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_apks_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var extractedApks = new List<string>();
                var rootFull = Path.GetFullPath(tempDir) + Path.DirectorySeparatorChar;

                using (var archive = ZipFile.OpenRead(apksBundlePath))
                {
                    var index = 0;
                    foreach (var entry in archive.Entries)
                    {
                        if (!entry.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) || entry.Length == 0)
                        {
                            continue;
                        }

                        var safeName = string.Format("{0:000}_{1}", index++, Path.GetFileName(entry.FullName));
                        var targetPath = Path.GetFullPath(Path.Combine(tempDir, safeName));
                        if (!targetPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        entry.ExtractToFile(targetPath, true);
                        extractedApks.Add(targetPath);
                    }
                }

                if (extractedApks.Count == 0)
                {
                    return new AppOperationResult
                    {
                        Success = false,
                        Summary = "No APK files found inside .apks archive.",
                        Details = "The archive did not contain any extractable .apk files.",
                        ExitCode = -1
                    };
                }

                return await InstallMultipleApksAsync(deviceSerial, extractedApks, options, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Failed to extract split APK bundle.",
                    Details = ex.Message,
                    ExitCode = -1
                };
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        public async Task<AppOperationResult> UninstallApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "uninstall", packageName },
                TimeSpan.FromSeconds(45),
                cancellationToken).ConfigureAwait(false);

            var opRes = BuildOperationResult(
                result,
                "Uninstalled " + packageName + ".",
                "Failed to uninstall " + packageName + ".");

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidatePackage(deviceSerial, 0, packageName);
            }

            return opRes;
        }

        public async Task<AppOperationResult> ForceUninstallForUserAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "uninstall", "--user", userId.ToString(), packageName },
                TimeSpan.FromSeconds(45),
                cancellationToken).ConfigureAwait(false);

            var opRes = BuildOperationResult(
                result,
                "Uninstalled " + packageName + " for user " + userId + " (restorable via Backups & Restore).",
                "Failed to uninstall " + packageName + " for user " + userId + ".");

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidatePackage(deviceSerial, userId, packageName);
            }

            return opRes;
        }

        public async Task<AppOperationResult> DisableApplicationAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "disable-user", "--user", userId.ToString(), packageName },
                TimeSpan.FromSeconds(20),
                cancellationToken).ConfigureAwait(false);

            var combined = ((result.StandardOutput ?? string.Empty) + "\n" + (result.StandardError ?? string.Empty)).Trim();
            var failed = !result.IsSuccess ||
                         combined.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         combined.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0;

            var opRes = new AppOperationResult
            {
                Success = !failed,
                Summary = !failed ? "Disabled " + packageName + "." : "Failed to disable " + packageName + ".",
                Details = !failed ? combined : PackageInfoParser.TranslateAdbError(combined, result.CombinedError),
                ExitCode = result.ExitCode
            };

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidatePackage(deviceSerial, userId, packageName);
            }

            return opRes;
        }

        public async Task<AppOperationResult> EnableApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "enable", packageName },
                TimeSpan.FromSeconds(20),
                cancellationToken).ConfigureAwait(false);

            var combined = ((result.StandardOutput ?? string.Empty) + "\n" + (result.StandardError ?? string.Empty)).Trim();
            var failed = !result.IsSuccess ||
                         combined.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         combined.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0;

            var opRes = new AppOperationResult
            {
                Success = !failed,
                Summary = !failed ? "Enabled " + packageName + "." : "Failed to enable " + packageName + ".",
                Details = !failed ? combined : PackageInfoParser.TranslateAdbError(combined, result.CombinedError),
                ExitCode = result.ExitCode
            };

            if (opRes.Success && _cacheService != null)
            {
                _cacheService.InvalidatePackage(deviceSerial, 0, packageName);
            }

            return opRes;
        }

        public async Task<AppOperationResult> RestoreExistingPackageAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            // Android 8+ supports `cmd package install-existing --user <id> <pkg>`
            var cmdRes = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "cmd", "package", "install-existing", "--user", userId.ToString(), packageName },
                TimeSpan.FromSeconds(30),
                cancellationToken).ConfigureAwait(false);

            var cmdCombined = ((cmdRes.StandardOutput ?? string.Empty) + "\n" + (cmdRes.StandardError ?? string.Empty)).Trim();
            var cmdOk = cmdRes.IsSuccess &&
                        cmdCombined.IndexOf("installed for user", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        cmdCombined.IndexOf("not found", StringComparison.OrdinalIgnoreCase) < 0 &&
                        cmdCombined.IndexOf("Unknown command", StringComparison.OrdinalIgnoreCase) < 0;

            if (!cmdOk)
            {
                // Fallback for older Android 7.x devices (`pm install-existing <pkg>`)
                var pmRes = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "shell", "pm", "install-existing", packageName },
                    TimeSpan.FromSeconds(30),
                    cancellationToken).ConfigureAwait(false);

                var pmCombined = ((pmRes.StandardOutput ?? string.Empty) + "\n" + (pmRes.StandardError ?? string.Empty)).Trim();
                var pmOk = pmRes.IsSuccess &&
                           pmCombined.IndexOf("installed", StringComparison.OrdinalIgnoreCase) >= 0 &&
                           pmCombined.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) < 0 &&
                           pmCombined.IndexOf("not found", StringComparison.OrdinalIgnoreCase) < 0 &&
                           pmCombined.IndexOf("Unknown command", StringComparison.OrdinalIgnoreCase) < 0;

                if (!pmOk)
                {
                    return new AppOperationResult
                    {
                        Success = false,
                        Summary = "Failed to restore " + packageName + ".",
                        Details = string.IsNullOrWhiteSpace(cmdCombined) ? pmCombined : cmdCombined,
                        ExitCode = pmRes.ExitCode != 0 ? pmRes.ExitCode : cmdRes.ExitCode
                    };
                }
            }

            if (_cacheService != null)
            {
                _cacheService.InvalidateDevice(deviceSerial, userId);
            }

            return new AppOperationResult
            {
                Success = true,
                Summary = "Restored " + packageName + " for user " + userId + ".",
                Details = "Re-attached existing system package via install-existing.",
                ExitCode = 0
            };
        }

        public async Task<IReadOnlyList<string>> GetUninstalledSystemPackagesAsync(
            string deviceSerial,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return Array.Empty<string>();
            }

            var userArgs = userId > 0 ? new[] { "--user", userId.ToString() } : Array.Empty<string>();
            var allSysIncludingUninstalledArgs = new List<string> { "shell", "pm", "list", "packages", "-u", "-s" };
            allSysIncludingUninstalledArgs.AddRange(userArgs);
            var activeSysArgs = new List<string> { "shell", "pm", "list", "packages", "-s" };
            activeSysArgs.AddRange(userArgs);

            var allTask = _adbService.ExecuteDeviceCommandAsync(deviceSerial, allSysIncludingUninstalledArgs, TimeSpan.FromSeconds(20), cancellationToken);
            var activeTask = _adbService.ExecuteDeviceCommandAsync(deviceSerial, activeSysArgs, TimeSpan.FromSeconds(20), cancellationToken);

            await Task.WhenAll(allTask, activeTask).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (!allTask.Result.IsSuccess || !activeTask.Result.IsSuccess)
            {
                return Array.Empty<string>();
            }

            var allSet = PackageInfoParser.ParsePackageNames(allTask.Result.StandardOutput);
            var activeSet = PackageInfoParser.ParsePackageNames(activeTask.Result.StandardOutput);

            return allSet
                .Where(p => !activeSet.Contains(p))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<AppOperationResult> LaunchApplicationAsync(
            string deviceSerial,
            string packageName,
            string knownLaunchableActivity = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var activity = knownLaunchableActivity;
            if (string.IsNullOrWhiteSpace(activity) || activity == AppConstants.Unavailable)
            {
                var resolve = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "shell", "cmd", "package", "resolve-activity", "--brief", packageName },
                    TimeSpan.FromSeconds(10),
                    cancellationToken).ConfigureAwait(false);

                if (resolve.IsSuccess)
                {
                    activity = PackageInfoParser.ParseResolvedActivity(resolve.StandardOutput);
                }
            }

            ProcessExecutionResult launchRes;
            if (!string.IsNullOrWhiteSpace(activity) && activity != AppConstants.Unavailable)
            {
                launchRes = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "shell", "am", "start", "-n", activity },
                    TimeSpan.FromSeconds(15),
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                launchRes = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "shell", "monkey", "-p", packageName, "-c", "android.intent.category.LAUNCHER", "1" },
                    TimeSpan.FromSeconds(15),
                    cancellationToken).ConfigureAwait(false);
            }

            var hasLaunchError = !launchRes.IsSuccess ||
                                 (launchRes.StandardOutput ?? string.Empty).IndexOf("No activities found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 (launchRes.StandardError ?? string.Empty).IndexOf("Error:", StringComparison.OrdinalIgnoreCase) >= 0;

            if (hasLaunchError)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Unable to launch " + packageName + ".",
                    Details = "This package may not expose a launchable main activity. " +
                              PackageInfoParser.TranslateAdbError(launchRes.CombinedError, launchRes.StandardOutput ?? string.Empty),
                    ExitCode = launchRes.ExitCode
                };
            }

            return new AppOperationResult
            {
                Success = true,
                Summary = "Launched " + packageName + ".",
                Details = (launchRes.StandardOutput ?? string.Empty).Trim(),
                ExitCode = launchRes.ExitCode
            };
        }

        public async Task<AppOperationResult> ForceStopApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "am", "force-stop", packageName },
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);

            return BuildOperationResult(
                result,
                "Force-stopped " + packageName + ".",
                "Failed to force-stop " + packageName + ".");
        }

        public async Task<AppOperationResult> ClearApplicationDataAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "clear", packageName },
                TimeSpan.FromSeconds(20),
                cancellationToken).ConfigureAwait(false);

            var succeeded = result.IsSuccess &&
                            (result.StandardOutput ?? string.Empty).IndexOf("Failed", StringComparison.OrdinalIgnoreCase) < 0;

            if (!succeeded)
            {
                var combined = string.IsNullOrWhiteSpace(result.CombinedError) ? result.StandardOutput : result.CombinedError;
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Failed to clear data for " + packageName + ".",
                    Details = PackageInfoParser.TranslateAdbError(combined, "Unable to clear application data."),
                    ExitCode = result.ExitCode
                };
            }

            return new AppOperationResult
            {
                Success = true,
                Summary = "Cleared application data for " + packageName + ".",
                Details = (result.StandardOutput ?? string.Empty).Trim(),
                ExitCode = result.ExitCode
            };
        }

        private static AppOperationResult BuildOperationResult(
            ProcessExecutionResult result,
            string successSummary,
            string failureSummary)
        {
            var combined = ((result.StandardOutput ?? string.Empty) + "\n" + (result.StandardError ?? string.Empty)).Trim();
            var explicitFailure = combined.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  combined.IndexOf("INSTALL_FAILED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  combined.IndexOf("DELETE_FAILED", StringComparison.OrdinalIgnoreCase) >= 0;

            if (result.IsSuccess && !explicitFailure)
            {
                return new AppOperationResult
                {
                    Success = true,
                    Summary = successSummary,
                    Details = combined,
                    ExitCode = result.ExitCode
                };
            }

            return new AppOperationResult
            {
                Success = false,
                Summary = failureSummary,
                Details = PackageInfoParser.TranslateAdbError(
                    string.IsNullOrWhiteSpace(combined) ? result.CombinedError : combined,
                    failureSummary),
                ExitCode = result.ExitCode
            };
        }
    }
}
