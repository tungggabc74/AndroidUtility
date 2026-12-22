using System;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IScrcpyService : IDisposable
    {
        string ManagedScrcpyDirectory { get; }
        bool IsMirroring { get; }
        string ActiveMirrorSerial { get; }
        int? ActiveProcessId { get; }

        event EventHandler<ProcessOutputEventArgs> SessionOutputReceived;
        event EventHandler<ProcessExitedEventArgs> SessionExited;

        ScrcpyArchiveValidationResult ValidateZipArchive(string zipFilePath);

        Task<ScrcpyInstallationStatus> ImportFromZipAsync(
            string zipFilePath,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ScrcpyInstallationStatus> ImportFromDirectoryOrExeAsync(
            string executableOrDirectoryPath,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ScrcpyInstallationStatus> SelectExistingInstallationAsync(
            string executableOrDirectoryPath,
            CancellationToken cancellationToken = default(CancellationToken));

        void RemoveManagedInstallation();

        Task<ScrcpyInstallationStatus> GetStatusAsync(
            ScrcpyInstallMode mode,
            string customPath,
            CancellationToken cancellationToken = default(CancellationToken));

        ScrcpyCommandBuildResult BuildLaunchCommand(
            string deviceSerial,
            ScrcpyLaunchOptions options,
            ScrcpyCapabilities capabilities);

        ScrcpyCommandBuildResult StartMirroring(
            string deviceSerial,
            ScrcpyInstallationStatus installationStatus,
            ScrcpyLaunchOptions options,
            string adbExecutablePath);

        void StopMirroring();
    }
}
