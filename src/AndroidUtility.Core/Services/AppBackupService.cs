using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Services
{
    /// <summary>
    /// Stores and restores APK backups and force-uninstalled system app records strictly partitioned per device
    /// so backups from one Android device can never collide with or be restored onto a different device.
    /// </summary>
    public sealed class AppBackupService : IAppBackupService
    {
        private const string ManifestFileName = "backup.json";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly IAdbService _adbService;
        private readonly IAppManagementService _appManagementService;

        public string BackupsRootDirectory { get; }

        public AppBackupService(
            IAdbService adbService,
            IAppManagementService appManagementService,
            string backupsRootDirectory)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _appManagementService = appManagementService ?? throw new ArgumentNullException(nameof(appManagementService));
            if (string.IsNullOrWhiteSpace(backupsRootDirectory))
            {
                throw new ArgumentException("Backups directory is required.", nameof(backupsRootDirectory));
            }

            BackupsRootDirectory = Path.GetFullPath(backupsRootDirectory);
        }

        public string ComputeDeviceKey(string deviceStableId)
        {
            var normalized = (deviceStableId ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                var sb = new StringBuilder(24);
                for (var i = 0; i < 12; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public IReadOnlyList<AppBackupRecord> GetBackupsForDevice(string deviceStableId)
        {
            var results = new List<AppBackupRecord>();
            var deviceKey = ComputeDeviceKey(deviceStableId);
            if (string.IsNullOrEmpty(deviceKey))
            {
                return results;
            }

            var deviceDir = Path.Combine(BackupsRootDirectory, deviceKey);
            if (!Directory.Exists(deviceDir))
            {
                return results;
            }

            try
            {
                foreach (var manifestPath in Directory.EnumerateFiles(deviceDir, ManifestFileName, SearchOption.AllDirectories))
                {
                    try
                    {
                        var json = File.ReadAllText(manifestPath, Encoding.UTF8);
                        var record = JsonSerializer.Deserialize<AppBackupRecord>(json, JsonOptions);
                        if (record == null || string.IsNullOrWhiteSpace(record.PackageName))
                        {
                            continue;
                        }

                        // Strictly enforce device isolation even if files were manually moved
                        if (!string.Equals(record.DeviceKey, deviceKey, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        record.BackupDirectoryPath = Path.GetDirectoryName(manifestPath) ?? string.Empty;
                        results.Add(record);
                    }
                    catch
                    {
                        // Skip corrupt manifest without breaking other backups
                    }
                }
            }
            catch
            {
            }

            return results
                .OrderByDescending(r => r.BackedUpAtUtc)
                .ThenBy(r => r.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<AppBackupOperationResult> BackupApplicationAsync(
            string deviceSerial,
            string deviceStableId,
            string deviceDisplayName,
            InstalledApplication application,
            bool markAsForceUninstalledForUser0 = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial) || application == null || string.IsNullOrWhiteSpace(application.PackageName))
            {
                return new AppBackupOperationResult
                {
                    Success = false,
                    Summary = "Invalid backup target.",
                    Details = "An active connected device and valid application package are required."
                };
            }

            var effectiveStableId = string.IsNullOrWhiteSpace(deviceStableId) ? deviceSerial.Trim() : deviceStableId.Trim();
            var deviceKey = ComputeDeviceKey(effectiveStableId);
            var safePkg = SanitizePathSegment(application.PackageName);
            var backupId = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var targetDir = Path.Combine(BackupsRootDirectory, deviceKey, safePkg, backupId);

            // 1. Discover exact APK paths on device (handles single APK and split APKs cleanly)
            var remotePaths = await ResolveRemoteApkPathsAsync(deviceSerial, application, cancellationToken).ConfigureAwait(false);

            Directory.CreateDirectory(targetDir);
            var pulledFiles = new List<string>();
            long totalBytes = 0;
            var pullErrors = new List<string>();

            var index = 0;
            foreach (var remotePath in remotePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rawFileName = Path.GetFileName(remotePath.Replace('/', Path.DirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(rawFileName) || !rawFileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    rawFileName = (index == 0 ? "base" : "split_" + index) + ".apk";
                }

                var safeFileName = SanitizePathSegment(rawFileName);
                if (pulledFiles.Contains(safeFileName, StringComparer.OrdinalIgnoreCase))
                {
                    safeFileName = index.ToString(CultureInfo.InvariantCulture) + "_" + safeFileName;
                }
                index++;

                var localPath = Path.Combine(targetDir, safeFileName);
                var pullRes = await _adbService.ExecuteDeviceCommandAsync(
                    deviceSerial,
                    new[] { "pull", remotePath, localPath },
                    TimeSpan.FromMinutes(2),
                    cancellationToken).ConfigureAwait(false);

                if (pullRes.IsSuccess && File.Exists(localPath))
                {
                    var fi = new FileInfo(localPath);
                    totalBytes += fi.Length;
                    pulledFiles.Add(safeFileName);
                }
                else
                {
                    pullErrors.Add(remotePath + ": " + pullRes.CombinedError);
                }
            }

            // If a non-system app couldn't pull any APK at all, fail and clean up empty dir
            if (pulledFiles.Count == 0 && !(application.IsSystemApp && markAsForceUninstalledForUser0))
            {
                TryDeleteDirectory(targetDir);
                return new AppBackupOperationResult
                {
                    Success = false,
                    Summary = "Failed to back up " + application.ApplicationName + ".",
                    Details = pullErrors.Count > 0
                        ? string.Join("; ", pullErrors)
                        : "No readable APK files were reported by Android for " + application.PackageName + "."
                };
            }

            var record = new AppBackupRecord
            {
                BackupId = backupId,
                DeviceKey = deviceKey,
                DeviceStableId = effectiveStableId,
                DeviceDisplayName = string.IsNullOrWhiteSpace(deviceDisplayName) ? effectiveStableId : deviceDisplayName.Trim(),
                PackageName = application.PackageName,
                ApplicationName = application.ApplicationName,
                VersionName = application.VersionName,
                VersionCode = application.VersionCode,
                IsSystemApp = application.IsSystemApp,
                WasForceUninstalledForUser0 = markAsForceUninstalledForUser0,
                ApkFileNames = pulledFiles,
                TotalSizeBytes = totalBytes,
                BackedUpAtUtc = DateTime.UtcNow,
                BackupDirectoryPath = targetDir
            };

            var manifestPath = Path.Combine(targetDir, ManifestFileName);
            var json = JsonSerializer.Serialize(record, JsonOptions);
            File.WriteAllText(manifestPath, json, new UTF8Encoding(false));

            var summary = pulledFiles.Count > 0
                ? string.Format("Backed up {0} ({1} APK file(s), {2}) for {3}.",
                    record.DisplayTitle, pulledFiles.Count, record.SizeDisplay, record.DeviceDisplayName)
                : string.Format("Recorded system restore point for {0} on {1} (system APK pull restricted; restorable via install-existing).",
                    record.DisplayTitle, record.DeviceDisplayName);

            return new AppBackupOperationResult
            {
                Success = true,
                Record = record,
                Summary = summary,
                Details = targetDir
            };
        }

        public async Task<AppOperationResult> RestoreBackupAsync(
            string deviceSerial,
            string currentDeviceStableId,
            AppBackupRecord backup,
            ApkInstallOptions installOptions = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial) || backup == null)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Invalid restore request.",
                    Details = "A connected target device and backup entry are required.",
                    ExitCode = -1
                };
            }

            var effectiveStableId = string.IsNullOrWhiteSpace(currentDeviceStableId) ? deviceSerial.Trim() : currentDeviceStableId.Trim();
            var currentKey = ComputeDeviceKey(effectiveStableId);
            if (!string.Equals(backup.DeviceKey, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Backup belongs to a different device.",
                    Details = string.Format(
                        "This backup is bound to '{0}' ({1}) and cannot be restored to '{2}' to prevent cross-device conflicts.",
                        backup.DeviceDisplayName, backup.DeviceStableId, effectiveStableId),
                    ExitCode = -1
                };
            }

            // 1. For system apps (especially force-uninstalled for user 0), prefer Android's native install-existing restore first
            if (backup.IsSystemApp || backup.WasForceUninstalledForUser0)
            {
                var existingRes = await _appManagementService.RestoreExistingPackageAsync(
                    deviceSerial,
                    backup.PackageName,
                    0,
                    cancellationToken).ConfigureAwait(false);

                if (existingRes.Success)
                {
                    // Also ensure package is re-enabled in case it was disabled prior to removal
                    await _appManagementService.EnableApplicationAsync(deviceSerial, backup.PackageName, cancellationToken).ConfigureAwait(false);
                    return existingRes;
                }

                if (!backup.HasApkFiles)
                {
                    return existingRes;
                }
            }

            // 2. Restore from backed-up APK file(s) (single or split APKs)
            var apkPaths = new List<string>();
            if (backup.ApkFileNames != null && !string.IsNullOrWhiteSpace(backup.BackupDirectoryPath))
            {
                var dirFull = Path.GetFullPath(backup.BackupDirectoryPath);
                var dirPrefix = dirFull.EndsWith(Path.DirectorySeparatorChar.ToString()) ? dirFull : dirFull + Path.DirectorySeparatorChar;
                foreach (var name in backup.ApkFileNames)
                {
                    var full = Path.GetFullPath(Path.Combine(dirFull, name));
                    if (full.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
                    {
                        apkPaths.Add(full);
                    }
                }
            }

            if (apkPaths.Count == 0)
            {
                return new AppOperationResult
                {
                    Success = false,
                    Summary = "Backup APK files not found.",
                    Details = "Expected backup APK files are missing from: " + backup.BackupDirectoryPath,
                    ExitCode = -1
                };
            }

            var opts = installOptions ?? new ApkInstallOptions
            {
                ReplaceExisting = true,
                AllowDowngrade = true,
                GrantRuntimePermissions = false
            };

            return apkPaths.Count == 1
                ? await _appManagementService.InstallApkAsync(deviceSerial, apkPaths[0], opts, cancellationToken).ConfigureAwait(false)
                : await _appManagementService.InstallMultipleApksAsync(deviceSerial, apkPaths, opts, cancellationToken).ConfigureAwait(false);
        }

        public bool DeleteBackup(string currentDeviceStableId, AppBackupRecord backup)
        {
            if (backup == null || string.IsNullOrWhiteSpace(backup.BackupDirectoryPath))
            {
                return false;
            }

            var currentKey = ComputeDeviceKey(currentDeviceStableId);
            if (!string.Equals(backup.DeviceKey, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var deviceDir = Path.GetFullPath(Path.Combine(BackupsRootDirectory, currentKey));
            var devicePrefix = deviceDir.EndsWith(Path.DirectorySeparatorChar.ToString()) ? deviceDir : deviceDir + Path.DirectorySeparatorChar;
            var targetFull = Path.GetFullPath(backup.BackupDirectoryPath);

            if (!targetFull.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!Directory.Exists(targetFull))
            {
                return false;
            }

            Directory.Delete(targetFull, true);

            // Clean up empty parent package folder if no backups remain for that package
            try
            {
                var pkgDir = Path.GetDirectoryName(targetFull);
                if (!string.IsNullOrEmpty(pkgDir) &&
                    pkgDir.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(pkgDir) &&
                    !Directory.EnumerateFileSystemEntries(pkgDir).Any())
                {
                    Directory.Delete(pkgDir, false);
                }
            }
            catch
            {
            }

            return true;
        }

        private async Task<List<string>> ResolveRemoteApkPathsAsync(
            string deviceSerial,
            InstalledApplication app,
            CancellationToken cancellationToken)
        {
            var paths = new List<string>();
            var pmPathRes = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "pm", "path", app.PackageName },
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);

            if (pmPathRes.IsSuccess && !string.IsNullOrWhiteSpace(pmPathRes.StandardOutput))
            {
                foreach (var rawLine in pmPathRes.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("package:", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Substring("package:".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(p) && !paths.Contains(p, StringComparer.Ordinal))
                        {
                            paths.Add(p);
                        }
                    }
                }
            }

            if (paths.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(app.ApkPath) &&
                    app.ApkPath != AppConstants.Unavailable &&
                    app.ApkPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(app.ApkPath);
                }

                if (app.SplitApkPaths != null)
                {
                    foreach (var sp in app.SplitApkPaths)
                    {
                        if (!string.IsNullOrWhiteSpace(sp) && !paths.Contains(sp, StringComparer.Ordinal))
                        {
                            paths.Add(sp);
                        }
                    }
                }
            }

            return paths;
        }

        private static string SanitizePathSegment(string input)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var cleaned = new string((input ?? "unknown").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == "..")
            {
                return "pkg";
            }
            return cleaned;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
            catch
            {
            }
        }
    }
}
