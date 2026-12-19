using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Parsing
{
    public sealed class PackageDumpsysMetadata
    {
        public string PackageName { get; set; } = string.Empty;
        public string VersionName { get; set; } = AppConstants.Unavailable;
        public string VersionCode { get; set; } = AppConstants.Unavailable;
        public string MinSdk { get; set; } = AppConstants.Unavailable;
        public string TargetSdk { get; set; } = AppConstants.Unavailable;
        public string CodePath { get; set; } = AppConstants.Unavailable;
        public string FirstInstallTime { get; set; } = AppConstants.Unavailable;
        public string LastUpdateTime { get; set; } = AppConstants.Unavailable;
        public string InstallerPackageName { get; set; } = AppConstants.Unavailable;
        public string UserId { get; set; } = AppConstants.Unavailable;
        public bool? IsSystemFlag { get; set; }
        public bool? IsEnabledFlag { get; set; }
    }

    public static class PackageInfoParser
    {
        private static readonly Regex PackageHeaderRegex = new Regex(@"^\s*Package\s+\[([^\]]+)\]", RegexOptions.Compiled);
        private static readonly Regex VersionCodeRegex = new Regex(@"versionCode=(\d+)", RegexOptions.Compiled);
        private static readonly Regex MinSdkRegex = new Regex(@"minSdk=(\d+)", RegexOptions.Compiled);
        private static readonly Regex TargetSdkRegex = new Regex(@"targetSdk=(\d+)", RegexOptions.Compiled);
        private static readonly Regex ComponentRegex = new Regex(@"([a-zA-Z0-9_\.]+/[a-zA-Z0-9_\.\$]+)", RegexOptions.Compiled);

        public static Dictionary<string, string> ParsePackagesWithPaths(string pmListFOutput)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(pmListFOutput))
            {
                return result;
            }

            var lines = pmListFOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("package:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var body = line.Substring("package:".Length);
                var eqIndex = body.LastIndexOf('=');
                if (eqIndex > 0 && eqIndex < body.Length - 1)
                {
                    var apkPath = body.Substring(0, eqIndex).Trim();
                    var packageName = body.Substring(eqIndex + 1).Trim();
                    if (!string.IsNullOrEmpty(packageName))
                    {
                        result[packageName] = apkPath;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(body))
                {
                    result[body.Trim()] = AppConstants.Unavailable;
                }
            }

            return result;
        }

        public static HashSet<string> ParsePackageNames(string pmListOutput)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(pmListOutput))
            {
                return set;
            }

            var lines = pmListOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("package:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var body = line.Substring("package:".Length).Trim();
                var eqIndex = body.LastIndexOf('=');
                var pkg = eqIndex >= 0 && eqIndex < body.Length - 1 ? body.Substring(eqIndex + 1).Trim() : body;
                if (!string.IsNullOrEmpty(pkg))
                {
                    set.Add(pkg);
                }
            }

            return set;
        }

        public static Dictionary<string, PackageDumpsysMetadata> ParseDumpsysPackages(string dumpsysOutput)
        {
            var map = new Dictionary<string, PackageDumpsysMetadata>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(dumpsysOutput))
            {
                return map;
            }

            PackageDumpsysMetadata current = null;
            var lines = dumpsysOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var rawLine in lines)
            {
                var headerMatch = PackageHeaderRegex.Match(rawLine);
                if (headerMatch.Success)
                {
                    var pkgName = headerMatch.Groups[1].Value.Trim();
                    if (!map.TryGetValue(pkgName, out current))
                    {
                        current = new PackageDumpsysMetadata { PackageName = pkgName };
                        map[pkgName] = current;
                    }
                    continue;
                }

                if (current == null)
                {
                    continue;
                }

                var trimmed = rawLine.Trim();
                if (trimmed.StartsWith("versionName=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("versionName=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v)) current.VersionName = v;
                }
                else if (trimmed.StartsWith("versionCode=", StringComparison.Ordinal))
                {
                    var vc = VersionCodeRegex.Match(trimmed);
                    if (vc.Success) current.VersionCode = vc.Groups[1].Value;

                    var min = MinSdkRegex.Match(trimmed);
                    if (min.Success) current.MinSdk = min.Groups[1].Value;

                    var tgt = TargetSdkRegex.Match(trimmed);
                    if (tgt.Success) current.TargetSdk = tgt.Groups[1].Value;
                }
                else if (trimmed.StartsWith("codePath=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("codePath=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v)) current.CodePath = v;
                }
                else if (trimmed.StartsWith("firstInstallTime=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("firstInstallTime=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v)) current.FirstInstallTime = v;
                }
                else if (trimmed.StartsWith("lastUpdateTime=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("lastUpdateTime=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v)) current.LastUpdateTime = v;
                }
                else if (trimmed.StartsWith("installerPackageName=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("installerPackageName=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v) && !string.Equals(v, "null", StringComparison.OrdinalIgnoreCase))
                    {
                        current.InstallerPackageName = v;
                    }
                }
                else if (trimmed.StartsWith("userId=", StringComparison.Ordinal))
                {
                    var v = trimmed.Substring("userId=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(v)) current.UserId = v;
                }
                else if (trimmed.StartsWith("flags=[", StringComparison.Ordinal) ||
                         trimmed.StartsWith("pkgFlags=[", StringComparison.Ordinal))
                {
                    if (trimmed.IndexOf("SYSTEM", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        current.IsSystemFlag = true;
                    }
                }
                else if (trimmed.StartsWith("User 0:", StringComparison.Ordinal) &&
                         trimmed.IndexOf("enabled=", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // enabled=0 (DEFAULT) or 1 (ENABLED) -> enabled; 2/3/4 -> disabled
                    var m = Regex.Match(trimmed, @"enabled=(\d+)");
                    int state;
                    if (m.Success && int.TryParse(m.Groups[1].Value, out state))
                    {
                        current.IsEnabledFlag = state == 0 || state == 1;
                    }
                }
            }

            return map;
        }

        public static string ParseResolvedActivity(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
            {
                return AppConstants.Unavailable;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                              .Select(l => l.Trim())
                              .Reverse();

            foreach (var line in lines)
            {
                if (line.IndexOf("No activity found", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return AppConstants.Unavailable;
                }

                var match = ComponentRegex.Match(line);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }

            return AppConstants.Unavailable;
        }

        public static string InferInstallLocation(string apkPath, bool isSystemApp)
        {
            if (string.IsNullOrWhiteSpace(apkPath) || apkPath == AppConstants.Unavailable)
            {
                return isSystemApp ? "System" : AppConstants.Unavailable;
            }

            if (apkPath.StartsWith("/data/", StringComparison.OrdinalIgnoreCase))
            {
                return "Internal Storage";
            }

            if (apkPath.StartsWith("/mnt/asec", StringComparison.OrdinalIgnoreCase) ||
                apkPath.StartsWith("/mnt/expand", StringComparison.OrdinalIgnoreCase) ||
                apkPath.StartsWith("/storage/", StringComparison.OrdinalIgnoreCase))
            {
                return "External Storage";
            }

            if (apkPath.StartsWith("/system/", StringComparison.OrdinalIgnoreCase) ||
                apkPath.StartsWith("/system_ext/", StringComparison.OrdinalIgnoreCase))
            {
                return "System Partition";
            }

            if (apkPath.StartsWith("/product/", StringComparison.OrdinalIgnoreCase))
            {
                return "Product Partition";
            }

            if (apkPath.StartsWith("/vendor/", StringComparison.OrdinalIgnoreCase))
            {
                return "Vendor Partition";
            }

            if (apkPath.StartsWith("/apex/", StringComparison.OrdinalIgnoreCase))
            {
                return "APEX Module";
            }

            return isSystemApp ? "System Partition" : "Internal Storage";
        }

        public static string TranslateAdbError(string rawOutput, string fallbackMessage)
        {
            if (string.IsNullOrWhiteSpace(rawOutput))
            {
                return fallbackMessage;
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: The APK signature does not match the currently installed version (INSTALL_FAILED_UPDATE_INCOMPATIBLE).";
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_VERSION_DOWNGRADE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: A newer version of this app is already installed. Enable 'Allow downgrade' if appropriate (INSTALL_FAILED_VERSION_DOWNGRADE).";
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_INSUFFICIENT_STORAGE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: The device does not have enough free storage space (INSTALL_FAILED_INSUFFICIENT_STORAGE).";
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_OLDER_SDK", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: This APK requires a newer Android API level than this device runs (INSTALL_FAILED_OLDER_SDK).";
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_NO_MATCHING_ABIS", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: This APK's native libraries do not match the device's CPU ABI (INSTALL_FAILED_NO_MATCHING_ABIS).";
            }

            if (rawOutput.IndexOf("INSTALL_FAILED_USER_RESTRICTED", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation blocked on device: Allow 'Install via USB' in Developer Options (INSTALL_FAILED_USER_RESTRICTED).";
            }

            if (rawOutput.IndexOf("INSTALL_PARSE_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Installation failed: The APK file appears invalid, corrupted, or unsigned (INSTALL_PARSE_FAILED).";
            }

            if (rawOutput.IndexOf("DELETE_FAILED_INTERNAL_ERROR", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Uninstall failed: System applications or device-administrator apps cannot be uninstalled normally (DELETE_FAILED_INTERNAL_ERROR).";
            }

            if (rawOutput.IndexOf("DELETE_FAILED_DEVICE_POLICY_MANAGER", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Uninstall failed: This application is an active device administrator and must be deactivated on the device first.";
            }

            if (rawOutput.IndexOf("device offline", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "The selected device is offline. Reconnect the device and refresh.";
            }

            if (rawOutput.IndexOf("device unauthorized", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "The selected device is unauthorized. Approve USB debugging on the device screen.";
            }

            if (rawOutput.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0 &&
                rawOutput.IndexOf("device", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "The selected device is no longer connected.";
            }

            return rawOutput.Trim();
        }
    }
}
