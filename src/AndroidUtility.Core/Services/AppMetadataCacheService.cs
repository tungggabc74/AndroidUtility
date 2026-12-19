using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Services
{
    /// <summary>
    /// Persistent per-device, per-Android-user, and locale-aware application metadata and icon cache.
    /// Ensures cached data from one device or Android profile can never leak onto another.
    /// </summary>
    public sealed class AppMetadataCacheService : IAppMetadataCacheService
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly string _cacheRoot;
        private readonly object _lock = new object();

        public AppMetadataCacheService(string cacheDirectory)
        {
            if (string.IsNullOrWhiteSpace(cacheDirectory))
            {
                throw new ArgumentException("Cache directory is required.", nameof(cacheDirectory));
            }

            _cacheRoot = Path.Combine(cacheDirectory, "app-metadata");
        }

        public DeviceAppMetadataCache Load(string deviceSerial, int userId, string currentLocale)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return null;
            }

            var path = GetMetadataFilePath(deviceSerial, userId);
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        return null;
                    }

                    var json = File.ReadAllText(path, Encoding.UTF8);
                    var cache = JsonSerializer.Deserialize<DeviceAppMetadataCache>(json, JsonOptions);
                    if (cache == null || cache.Entries == null)
                    {
                        return null;
                    }

                    // Strict isolation & compatibility checks
                    if (!string.Equals(cache.DeviceSerial, deviceSerial, StringComparison.Ordinal) ||
                        cache.UserId != userId ||
                        cache.ProtocolVersion != AppConstants.BridgeProtocolVersion)
                    {
                        return null;
                    }

                    // Invalidate localized labels automatically if device language changed
                    if (!string.IsNullOrWhiteSpace(currentLocale) &&
                        !string.IsNullOrWhiteSpace(cache.Locale) &&
                        !string.Equals(cache.Locale, currentLocale, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(path);
                        return null;
                    }

                    // Re-key dictionary case-insensitively after deserialization
                    var normalized = new Dictionary<string, CachedAppMetadataEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in cache.Entries)
                    {
                        if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null)
                        {
                            normalized[kvp.Key] = kvp.Value;
                        }
                    }
                    cache.Entries = normalized;
                    return cache;
                }
                catch
                {
                    return null;
                }
            }
        }

        public void Save(string deviceSerial, int userId, string locale, IEnumerable<InstalledApplication> applications)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial) || applications == null)
            {
                return;
            }

            var cache = new DeviceAppMetadataCache
            {
                DeviceSerial = deviceSerial,
                UserId = userId,
                Locale = locale ?? string.Empty,
                ProtocolVersion = AppConstants.BridgeProtocolVersion,
                SavedAtUtc = DateTime.UtcNow
            };

            foreach (var app in applications)
            {
                if (app == null || string.IsNullOrWhiteSpace(app.PackageName)) continue;
                cache.Entries[app.PackageName] = new CachedAppMetadataEntry
                {
                    PackageName = app.PackageName,
                    ApplicationName = app.ApplicationName,
                    LabelSource = app.LabelSource,
                    MetadataAvailability = app.MetadataAvailability,
                    VersionName = app.VersionName,
                    VersionCode = app.VersionCode,
                    LauncherLabel = app.LauncherLabel,
                    LaunchableActivity = app.LaunchableActivity,
                    LauncherActivities = app.LauncherActivities ?? new List<LauncherActivityInfo>(),
                    SplitApkPaths = app.SplitApkPaths ?? new List<string>(),
                    FirstInstallTime = app.FirstInstallTime,
                    LastUpdateTime = app.LastUpdateTime,
                    InstallerPackageName = app.InstallerPackageName,
                    TargetSdk = app.TargetSdk,
                    MinSdk = app.MinSdk
                };
            }

            var path = GetMetadataFilePath(deviceSerial, userId);
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var tmp = path + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(cache, JsonOptions), new UTF8Encoding(false));
                    File.Move(tmp, path, overwrite: true);
                }
                catch
                {
                }
            }
        }

        public void SaveIcons(string deviceSerial, int userId, IDictionary<string, byte[]> icons)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial) || icons == null || icons.Count == 0)
            {
                return;
            }

            var iconDir = GetIconsDirectory(deviceSerial, userId);
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(iconDir);
                    foreach (var kvp in icons)
                    {
                        if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null || kvp.Value.Length == 0)
                        {
                            continue;
                        }

                        var file = Path.Combine(iconDir, ComputeSafeFileHash(kvp.Key) + ".png");
                        File.WriteAllBytes(file, kvp.Value);
                    }
                }
                catch
                {
                }
            }
        }

        public IDictionary<string, byte[]> LoadIcons(string deviceSerial, int userId, IEnumerable<string> packageNames)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(deviceSerial) || packageNames == null)
            {
                return result;
            }

            var iconDir = GetIconsDirectory(deviceSerial, userId);
            lock (_lock)
            {
                if (!Directory.Exists(iconDir))
                {
                    return result;
                }

                foreach (var pkg in packageNames)
                {
                    if (string.IsNullOrWhiteSpace(pkg)) continue;
                    var file = Path.Combine(iconDir, ComputeSafeFileHash(pkg) + ".png");
                    try
                    {
                        if (File.Exists(file))
                        {
                            result[pkg] = File.ReadAllBytes(file);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return result;
        }

        public void InvalidatePackage(string deviceSerial, int userId, string packageName)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial) || string.IsNullOrWhiteSpace(packageName))
            {
                return;
            }

            var path = GetMetadataFilePath(deviceSerial, userId);
            var iconFile = Path.Combine(GetIconsDirectory(deviceSerial, userId), ComputeSafeFileHash(packageName) + ".png");

            lock (_lock)
            {
                TryDeleteFile(iconFile);

                try
                {
                    if (!File.Exists(path)) return;
                    var json = File.ReadAllText(path, Encoding.UTF8);
                    var cache = JsonSerializer.Deserialize<DeviceAppMetadataCache>(json, JsonOptions);
                    if (cache?.Entries == null) return;

                    var keysToRemove = cache.Entries.Keys
                        .Where(k => string.Equals(k, packageName, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (keysToRemove.Count > 0)
                    {
                        foreach (var k in keysToRemove)
                        {
                            cache.Entries.Remove(k);
                        }

                        var tmp = path + ".tmp";
                        File.WriteAllText(tmp, JsonSerializer.Serialize(cache, JsonOptions), new UTF8Encoding(false));
                        File.Move(tmp, path, overwrite: true);
                    }
                }
                catch
                {
                }
            }
        }

        public void InvalidateDevice(string deviceSerial, int? userId = null)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return;
            }

            lock (_lock)
            {
                if (userId.HasValue)
                {
                    TryDeleteFile(GetMetadataFilePath(deviceSerial, userId.Value));
                    TryDeleteDirectory(GetIconsDirectory(deviceSerial, userId.Value));
                }
                else
                {
                    var deviceDir = Path.Combine(_cacheRoot, ComputeSafeFileHash(deviceSerial));
                    TryDeleteDirectory(deviceDir);
                }
            }
        }

        private string GetMetadataFilePath(string deviceSerial, int userId)
        {
            return Path.Combine(_cacheRoot, ComputeSafeFileHash(deviceSerial), "u" + userId + "_metadata.json");
        }

        private string GetIconsDirectory(string deviceSerial, int userId)
        {
            return Path.Combine(_cacheRoot, ComputeSafeFileHash(deviceSerial), "u" + userId + "_icons");
        }

        private static string ComputeSafeFileHash(string input)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input ?? string.Empty));
            return Convert.ToHexString(bytes).Substring(0, 24).ToLowerInvariant();
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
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
