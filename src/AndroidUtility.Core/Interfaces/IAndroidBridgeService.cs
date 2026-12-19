using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IAndroidBridgeService
    {
        string ResolveBridgeApkPath(string customApkPath = null);

        Task<BridgeStatusInfo> GetStatusAsync(
            string deviceSerial,
            int userId = 0,
            string customApkPath = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> InstallBridgeAsync(
            string deviceSerial,
            string explicitApkPath = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<BridgeMetadataFetchResult> FetchPackagesMetadataAsync(
            string deviceSerial,
            int userId = 0,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IDictionary<string, byte[]>> FetchIconsBatchAsync(
            string deviceSerial,
            IReadOnlyList<string> packageNames,
            int userId = 0,
            int iconSizePx = 48,
            CancellationToken cancellationToken = default(CancellationToken));
    }

    public interface IAppMetadataCacheService
    {
        DeviceAppMetadataCache Load(string deviceSerial, int userId, string currentLocale);
        void Save(string deviceSerial, int userId, string locale, IEnumerable<InstalledApplication> applications);
        void SaveIcons(string deviceSerial, int userId, IDictionary<string, byte[]> icons);
        IDictionary<string, byte[]> LoadIcons(string deviceSerial, int userId, IEnumerable<string> packageNames);
        void InvalidatePackage(string deviceSerial, int userId, string packageName);
        void InvalidateDevice(string deviceSerial, int? userId = null);
    }

    public sealed class DeviceAppMetadataCache
    {
        public string DeviceSerial { get; set; } = string.Empty;
        public int UserId { get; set; }
        public string Locale { get; set; } = string.Empty;
        public int ProtocolVersion { get; set; } = AppConstants.BridgeProtocolVersion;
        public DateTime SavedAtUtc { get; set; }
        public Dictionary<string, CachedAppMetadataEntry> Entries { get; set; } =
            new Dictionary<string, CachedAppMetadataEntry>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class CachedAppMetadataEntry
    {
        public string PackageName { get; set; } = string.Empty;
        public string ApplicationName { get; set; } = string.Empty;
        public AppLabelSource LabelSource { get; set; }
        public AppMetadataAvailability MetadataAvailability { get; set; }
        public string VersionName { get; set; } = AppConstants.Unavailable;
        public string VersionCode { get; set; } = AppConstants.Unavailable;
        public string LauncherLabel { get; set; } = string.Empty;
        public string LaunchableActivity { get; set; } = AppConstants.Unavailable;
        public List<LauncherActivityInfo> LauncherActivities { get; set; } = new List<LauncherActivityInfo>();
        public List<string> SplitApkPaths { get; set; } = new List<string>();
        public string FirstInstallTime { get; set; } = AppConstants.Unavailable;
        public string LastUpdateTime { get; set; } = AppConstants.Unavailable;
        public string InstallerPackageName { get; set; } = AppConstants.Unavailable;
        public string TargetSdk { get; set; } = AppConstants.Unavailable;
        public string MinSdk { get; set; } = AppConstants.Unavailable;
    }
}
