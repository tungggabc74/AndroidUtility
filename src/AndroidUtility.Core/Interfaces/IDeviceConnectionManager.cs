using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IDeviceConnectionManager
    {
        int MaxTransientRetries { get; set; }

        /// <summary>
        /// Raised immediately before disconnecting a specific wireless endpoint so callers can stop
        /// Logcat, app-launched scrcpy sessions, console commands, and active queries for that device ONLY.
        /// </summary>
        event EventHandler<string> DeviceDisconnecting;

        /// <summary>
        /// Raised whenever the unified list of connected + saved/disconnected devices updates.
        /// </summary>
        event EventHandler<IReadOnlyList<AndroidDevice>> DevicesUpdated;

        IReadOnlyList<AndroidDevice> GetCurrentDevices();
        IReadOnlyList<SavedWirelessEndpoint> GetSavedEndpoints();
        void LoadSavedEndpoints(IEnumerable<SavedWirelessEndpoint> endpoints);

        Task<IReadOnlyList<AndroidDevice>> RefreshAsync(
            bool manualRefresh = false,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ConnectionOperationResult> ConnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<WirelessPairingResult> PairAndConnectWirelessAsync(
            string pairingEndpoint,
            string pairingCode,
            string connectEndpoint = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<IReadOnlyList<WirelessMdnsService>> DiscoverWirelessServicesAsync(
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ConnectionOperationResult> DisconnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ConnectionOperationResult> ReconnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ConnectionOperationResult> ForgetEndpointAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken));

        void SetAutoReconnect(string endpoint, bool enabled);
    }
}
