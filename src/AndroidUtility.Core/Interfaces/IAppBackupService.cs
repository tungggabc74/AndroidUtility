using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IAppBackupService
    {
        string BackupsRootDirectory { get; }

        string ComputeDeviceKey(string deviceStableId);

        IReadOnlyList<AppBackupRecord> GetBackupsForDevice(string deviceStableId);

        Task<AppBackupOperationResult> BackupApplicationAsync(
            string deviceSerial,
            string deviceStableId,
            string deviceDisplayName,
            InstalledApplication application,
            bool markAsForceUninstalledForUser0 = false,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> RestoreBackupAsync(
            string deviceSerial,
            string currentDeviceStableId,
            AppBackupRecord backup,
            ApkInstallOptions installOptions = null,
            CancellationToken cancellationToken = default(CancellationToken));

        bool DeleteBackup(string currentDeviceStableId, AppBackupRecord backup);
    }
}
