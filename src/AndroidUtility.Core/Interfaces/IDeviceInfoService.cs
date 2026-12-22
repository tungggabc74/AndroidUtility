using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IDeviceInfoService
    {
        Task<DeviceFullInfo> GetDeviceInfoAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> SetDisplayResolutionAsync(
            string deviceSerial,
            int width,
            int height,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> ResetDisplayResolutionAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> SetDisplayDensityAsync(
            string deviceSerial,
            int densityDpi,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> ResetDisplayDensityAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<AppOperationResult> SetDeviceNameAsync(
            string deviceSerial,
            string deviceName,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
