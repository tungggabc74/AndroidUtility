using System;
using System.Collections.Generic;
using System.Text;

namespace AndroidUtility.Core.Models
{
    public enum AppLabelSource
    {
        PackageIdentifierFallback = 0,
        AndroidBridge = 1,
        CachedBridge = 2,
        LocalApkMetadata = 3
    }

    public enum AppMetadataAvailability
    {
        BasicAdbOnly = 0,
        Partial = 1,
        FullBridge = 2
    }

    public sealed class LauncherActivityInfo
    {
        public string ComponentName { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
    }

    public sealed class InstalledApplication
    {
        public string PackageName { get; set; } = string.Empty;

        /// <summary>
        /// Real resolved application display name from Android metadata, or the exact PackageName when unavailable.
        /// Never fabricated by parsing package segments.
        /// </summary>
        public string ApplicationName { get; set; } = string.Empty;

        public AppLabelSource LabelSource { get; set; } = AppLabelSource.PackageIdentifierFallback;
        public AppMetadataAvailability MetadataAvailability { get; set; } = AppMetadataAvailability.BasicAdbOnly;

        public string VersionName { get; set; } = AppConstants.Unavailable;
        public string VersionCode { get; set; } = AppConstants.Unavailable;
        public string InstallLocation { get; set; } = AppConstants.Unavailable;
        public string ApkPath { get; set; } = AppConstants.Unavailable;
        public List<string> SplitApkPaths { get; set; } = new List<string>();
        public bool IsSystemApp { get; set; }
        public bool IsEnabled { get; set; } = true;
        public string TargetSdk { get; set; } = AppConstants.Unavailable;
        public string MinSdk { get; set; } = AppConstants.Unavailable;
        public string FirstInstallTime { get; set; } = AppConstants.Unavailable;
        public string LastUpdateTime { get; set; } = AppConstants.Unavailable;
        public string InstallerPackageName { get; set; } = AppConstants.Unavailable;
        public string LaunchableActivity { get; set; } = AppConstants.Unavailable;
        public string LauncherLabel { get; set; } = string.Empty;
        public List<LauncherActivityInfo> LauncherActivities { get; set; } = new List<LauncherActivityInfo>();
        public string UserId { get; set; } = AppConstants.Unavailable;
        public int AndroidUserId { get; set; }
        public string ResolvedLocale { get; set; } = string.Empty;
        public byte[] IconBytes { get; set; }

        public bool HasResolvedLabel
        {
            get { return LabelSource != AppLabelSource.PackageIdentifierFallback && !string.IsNullOrWhiteSpace(ApplicationName); }
        }

        public bool HasDistinctLauncherLabel
        {
            get
            {
                return !string.IsNullOrWhiteSpace(LauncherLabel) &&
                       !string.Equals(LauncherLabel, ApplicationName, StringComparison.OrdinalIgnoreCase);
            }
        }

        public bool IsSplitApk
        {
            get { return SplitApkPaths != null && SplitApkPaths.Count > 0; }
        }

        public string AppTypeDisplay
        {
            get { return IsSystemApp ? "System" : "User"; }
        }

        public string EnabledStateDisplay
        {
            get { return IsEnabled ? "Enabled" : "Disabled"; }
        }

        public string LabelSourceDisplay
        {
            get
            {
                switch (LabelSource)
                {
                    case AppLabelSource.AndroidBridge: return "Android Bridge";
                    case AppLabelSource.CachedBridge: return "Cached Bridge";
                    case AppLabelSource.LocalApkMetadata: return "APK Metadata";
                    default: return "Package ID";
                }
            }
        }

        public string MetadataAvailabilityDisplay
        {
            get
            {
                switch (MetadataAvailability)
                {
                    case AppMetadataAvailability.FullBridge: return "Full (Android Bridge)";
                    case AppMetadataAvailability.Partial: return "Partial";
                    default: return "Basic (ADB Only)";
                }
            }
        }

        public bool MatchesSearch(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            var q = query.Trim();
            if (!string.IsNullOrEmpty(ApplicationName) &&
                ApplicationName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(PackageName) &&
                PackageName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(LauncherLabel) &&
                LauncherLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (LauncherActivities != null)
            {
                foreach (var act in LauncherActivities)
                {
                    if (!string.IsNullOrEmpty(act.Label) &&
                        act.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public string ToClipboardSummary()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Application Name: " + ApplicationName);
            if (HasDistinctLauncherLabel)
            {
                sb.AppendLine("Launcher Label: " + LauncherLabel);
            }
            sb.AppendLine("Package Name: " + PackageName);
            sb.AppendLine("Label Source: " + LabelSourceDisplay);
            sb.AppendLine("Metadata Availability: " + MetadataAvailabilityDisplay);
            sb.AppendLine("Version Name: " + VersionName);
            sb.AppendLine("Version Code: " + VersionCode);
            sb.AppendLine("Type: " + AppTypeDisplay);
            sb.AppendLine("State: " + EnabledStateDisplay);
            sb.AppendLine("Install Location: " + InstallLocation);
            sb.AppendLine("APK Path: " + ApkPath);
            if (IsSplitApk)
            {
                sb.AppendLine("Split APKs: " + SplitApkPaths.Count);
            }
            sb.AppendLine("Target SDK: " + TargetSdk);
            sb.AppendLine("Min SDK: " + MinSdk);
            sb.AppendLine("Installer: " + InstallerPackageName);
            sb.AppendLine("First Install: " + FirstInstallTime);
            sb.AppendLine("Last Update: " + LastUpdateTime);
            sb.AppendLine("Launchable Activity: " + LaunchableActivity);
            return sb.ToString();
        }
    }

    public sealed class ApkInstallOptions
    {
        public bool ReplaceExisting { get; set; } = true;
        public bool AllowDowngrade { get; set; }
        public bool GrantRuntimePermissions { get; set; }
    }

    public sealed class AppOperationResult
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public int ExitCode { get; set; }
    }

    public sealed class AppListLoadResult
    {
        public List<InstalledApplication> Applications { get; set; } = new List<InstalledApplication>();
        public BridgeStatusInfo BridgeStatus { get; set; } = new BridgeStatusInfo();
        public bool UsedCache { get; set; }
        public bool IsPartialResult { get; set; }
        public string WarningMessage { get; set; } = string.Empty;
        public string DeviceLocale { get; set; } = string.Empty;
        public int AndroidUserId { get; set; }
    }
}
