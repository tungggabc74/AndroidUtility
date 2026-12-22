using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IAppManagementService
    {
        Task<AppListLoadResult> LoadApplicationsAsync(
            string deviceSerial,
            bool forceRefreshMetadata = false,
            int userId = 0,
            string deviceLocale = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IDictionary<string, byte[]>> LoadApplicationIconsBatchAsync(
            string deviceSerial,
            IReadOnlyList<string> packageNames,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<InstalledApplication> GetApplicationDetailsAsync(
            string deviceSerial,
            InstalledApplication application,
            bool tryExtractIcon = true,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> InstallApkAsync(
            string deviceSerial,
            string apkPath,
            ApkInstallOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> InstallMultipleApksAsync(
            string deviceSerial,
            IReadOnlyList<string> apkPaths,
            ApkInstallOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> UninstallApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> ForceUninstallForUserAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> DisableApplicationAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> EnableApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> RestoreExistingPackageAsync(
            string deviceSerial,
            string packageName,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IReadOnlyList<string>> GetUninstalledSystemPackagesAsync(
            string deviceSerial,
            int userId = 0,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> LaunchApplicationAsync(
            string deviceSerial,
            string packageName,
            string knownLaunchableActivity = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> ForceStopApplicationAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> ClearApplicationDataAsync(
            string deviceSerial,
            string packageName,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
