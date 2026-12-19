using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IDeviceDiscoveryService
    {
        /// <summary>
        /// Pure host-level ADB transport enumeration (adb devices -l). Never queries individual devices.
        /// </summary>
        Task<IReadOnlyList<AndroidDevice>> EnumerateTransportsAsync(
            CancellationToken cancellationToken = default(CancellationToken));

        /// <summary>
        /// Enriches a single connected device with lightweight summary metadata (model, Android version, API, battery, locale).
        /// Returns true if enrichment succeeded, false on transient failure.
        /// </summary>
        Task<bool> EnrichConnectedDeviceAsync(
            AndroidDevice device,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IReadOnlyList<AndroidDevice>> GetDevicesAsync(
            bool enrichOnlineDevices = true,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> ConnectWirelessAsync(
            string hostAndPort,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> DisconnectWirelessAsync(
            string hostAndPort,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> PairWirelessAsync(
            string pairingHostAndPort,
            string pairingCode,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IReadOnlyList<WirelessMdnsService>> DiscoverWirelessServicesAsync(
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> EnableTcpIpAsync(
            string deviceSerial,
            int port = 5555,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
