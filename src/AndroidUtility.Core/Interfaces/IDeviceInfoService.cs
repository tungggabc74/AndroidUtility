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
    }
}
