using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Core.Models
{
    public sealed class AppBackupRecord
    {
        public string BackupId { get; set; } = string.Empty;
        public string DeviceKey { get; set; } = string.Empty;
        public string DeviceStableId { get; set; } = string.Empty;
        public string DeviceDisplayName { get; set; } = string.Empty;

        public string PackageName { get; set; } = string.Empty;
        public string ApplicationName { get; set; } = string.Empty;
        public string VersionName { get; set; } = AppConstants.Unavailable;
        public string VersionCode { get; set; } = AppConstants.Unavailable;
        public bool IsSystemApp { get; set; }
        public bool WasForceUninstalledForUser0 { get; set; }
        public List<string> ApkFileNames { get; set; } = new List<string>();
        public long TotalSizeBytes { get; set; }
        public DateTime BackedUpAtUtc { get; set; }

        [JsonIgnore]
        public string BackupDirectoryPath { get; set; } = string.Empty;

        [JsonIgnore]
        public bool HasApkFiles { get { return ApkFileNames != null && ApkFileNames.Count > 0; } }

        [JsonIgnore]
        public string DisplayTitle
        {
            get { return !string.IsNullOrWhiteSpace(ApplicationName) ? ApplicationName : PackageName; }
        }

        [JsonIgnore]
        public string BackupTypeDisplay
        {
            get
            {
                if (IsSystemApp && WasForceUninstalledForUser0) return "System (Force-Uninstalled)";
                if (IsSystemApp) return "System App";
                return "User App";
            }
        }

        [JsonIgnore]
        public string SizeDisplay
        {
            get { return TotalSizeBytes > 0 ? ByteSizeFormatter.FormatBytes(TotalSizeBytes) : "Metadata only"; }
        }

        [JsonIgnore]
        public string BackedUpAtLocalDisplay
        {
            get
            {
                return BackedUpAtUtc == default(DateTime)
                    ? AppConstants.Unavailable
                    : BackedUpAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
        }

        [JsonIgnore]
        public string RestoreMethodSummary
        {
            get
            {
                if (IsSystemApp && HasApkFiles)
                {
                    return string.Format("System restore (install-existing) + {0} APK file(s)", ApkFileNames.Count);
                }
                if (IsSystemApp)
                {
                    return "System restore (cmd package install-existing)";
                }
                if (HasApkFiles)
                {
                    return ApkFileNames.Count == 1
                        ? "Single APK backup (" + SizeDisplay + ")"
                        : string.Format("Split APK backup ({0} files, {1})", ApkFileNames.Count, SizeDisplay);
                }
                return "No APK files archived";
            }
        }
    }

    public sealed class AppBackupOperationResult
    {
        public bool Success { get; set; }
        public AppBackupRecord Record { get; set; }
        public string Summary { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
    }
}
