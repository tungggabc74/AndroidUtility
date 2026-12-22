using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    /// <summary>
    /// Manages the full device connection lifecycle across USB, emulators, and wireless ADB transports.
    /// Separates pure ADB enumeration from per-device enrichment, enforces explicit disconnect isolation,
    /// applies bounded retries with exponential backoff, and accurately reflects shared ADB server changes.
    /// </summary>
    public sealed class DeviceConnectionManager : IDeviceConnectionManager
    {
        private sealed class RetryState
        {
            public int ConsecutiveFailures { get; set; }
            public DateTime NextAllowedAttemptUtc { get; set; }
            public bool RetryLimitReached { get; set; }
            public string LastError { get; set; } = string.Empty;
        }

        private readonly IDeviceDiscoveryService _discoveryService;
        private readonly Func<DateTime> _utcNow;
        private readonly object _lock = new object();

        private readonly Dictionary<string, SavedWirelessEndpoint> _savedEndpoints =
            new Dictionary<string, SavedWirelessEndpoint>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _explicitlyDisconnected =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, DeviceConnectionState> _transitionalStates =
            new Dictionary<string, DeviceConnectionState>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> _connectionErrors =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, RetryState> _retryStates =
            new Dictionary<string, RetryState>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, AndroidDevice> _lastEnrichedCache =
            new Dictionary<string, AndroidDevice>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, DateTime> _lastEnrichedAtUtc =
            new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private IReadOnlyList<AndroidDevice> _currentDevices = Array.Empty<AndroidDevice>();
        private int _maxTransientRetries = 3;

        public int MaxTransientRetries
        {
            get { return _maxTransientRetries; }
            set { _maxTransientRetries = Math.Max(1, Math.Min(10, value)); }
        }

        public event EventHandler<string> DeviceDisconnecting;
        public event EventHandler<IReadOnlyList<AndroidDevice>> DevicesUpdated;

        public DeviceConnectionManager(IDeviceDiscoveryService discoveryService, Func<DateTime> utcNow = null)
        {
            _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public IReadOnlyList<AndroidDevice> GetCurrentDevices()
        {
            lock (_lock)
            {
                return _currentDevices.Select(d => d.Clone()).ToList();
            }
        }

        public IReadOnlyList<SavedWirelessEndpoint> GetSavedEndpoints()
        {
            lock (_lock)
            {
                return _savedEndpoints.Values
                    .OrderByDescending(e => e.LastConnectedUtc ?? DateTime.MinValue)
                    .ThenBy(e => e.Endpoint, StringComparer.OrdinalIgnoreCase)
                    .Select(e => new SavedWirelessEndpoint
                    {
                        Endpoint = e.Endpoint,
                        LastKnownName = e.LastKnownName,
                        AutoReconnect = e.AutoReconnect,
                        LastConnectedUtc = e.LastConnectedUtc
                    })
                    .ToList();
            }
        }

        public void LoadSavedEndpoints(IEnumerable<SavedWirelessEndpoint> endpoints)
        {
            lock (_lock)
            {
                _savedEndpoints.Clear();
                if (endpoints == null) return;

                foreach (var ep in endpoints)
                {
                    if (ep == null || string.IsNullOrWhiteSpace(ep.Endpoint)) continue;
                    var key = NormalizeEndpoint(ep.Endpoint);
                    _savedEndpoints[key] = new SavedWirelessEndpoint
                    {
                        Endpoint = key,
                        LastKnownName = ep.LastKnownName ?? string.Empty,
                        AutoReconnect = ep.AutoReconnect,
                        LastConnectedUtc = ep.LastConnectedUtc
                    };
                }
            }
        }

        public void SetAutoReconnect(string endpoint, bool enabled)
        {
            var key = NormalizeEndpoint(endpoint);
            if (string.IsNullOrEmpty(key)) return;

            lock (_lock)
            {
                if (_savedEndpoints.TryGetValue(key, out var saved))
                {
                    saved.AutoReconnect = enabled;
                }
            }
        }

        public async Task<IReadOnlyList<AndroidDevice>> RefreshAsync(
            bool manualRefresh = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var now = _utcNow();

            // 1. Pure ADB server transport enumeration (never queries individual devices!)
            var transports = await _discoveryService.EnumerateTransportsAsync(cancellationToken).ConfigureAwait(false);
            var transportsBySerial = transports.ToDictionary(d => d.Serial, StringComparer.OrdinalIgnoreCase);

            var devicesToEnrich = new List<AndroidDevice>();
            var mergedList = new List<AndroidDevice>();

            lock (_lock)
            {
                if (manualRefresh)
                {
                    // Manual refresh resets backoff cooldowns on connected devices (never overrides explicit disconnect!)
                    foreach (var kvp in _retryStates.ToList())
                    {
                        if (transportsBySerial.TryGetValue(kvp.Key, out var t) && t.State == DeviceConnectionState.Connected)
                        {
                            _retryStates.Remove(kvp.Key);
                        }
                    }
                }

                // Process ADB-enumerated transports first
                foreach (var transport in transports)
                {
                    var serial = transport.Serial;
                    var isExplicitlyDisconnected = _explicitlyDisconnected.Contains(serial);
                    var hasTransitional = _transitionalStates.TryGetValue(serial, out var transState);

                    // Remember wireless transports in saved endpoints when connected (unless explicitly disconnected)
                    if (transport.IsWireless && !isExplicitlyDisconnected && transport.State == DeviceConnectionState.Connected)
                    {
                        EnsureSavedEndpointLocked(serial, transport.DisplayName, now);
                    }

                    var device = transport.Clone();
                    device.IsSavedEndpoint = _savedEndpoints.ContainsKey(serial);
                    device.IsConnectedInSharedAdb = transport.State == DeviceConnectionState.Connected;

                    // Carry forward previously enriched metadata (manufacturer/model/API/battery) to avoid flicker
                    if (_lastEnrichedCache.TryGetValue(serial, out var cached))
                    {
                        CopyEnrichedFields(cached, device);
                    }

                    if (hasTransitional)
                    {
                        device.State = transState;
                    }
                    else if (isExplicitlyDisconnected)
                    {
                        // Shared ADB still has this transport (e.g. another app reconnected it),
                        // but this desktop app keeps it explicitly disconnected until user clicks Reconnect!
                        device.IsExplicitlyDisconnected = true;
                        device.State = DeviceConnectionState.Disconnected;
                    }
                    else if (transport.State == DeviceConnectionState.Connected)
                    {
                        // Check retry/backoff state before deciding whether to query this device
                        if (_retryStates.TryGetValue(serial, out var retry))
                        {
                            device.ConsecutiveFailures = retry.ConsecutiveFailures;
                            device.RetryLimitReached = retry.RetryLimitReached;
                            device.LastErrorMessage = retry.LastError;

                            if (retry.RetryLimitReached)
                            {
                                // Stop endless retries: show Offline until user clicks Reconnect / Refresh
                                device.State = DeviceConnectionState.Offline;
                            }
                            else if (now >= retry.NextAllowedAttemptUtc)
                            {
                                devicesToEnrich.Add(device);
                            }
                        }
                        else
                        {
                            // Throttle background re-enrichment of already-enriched healthy devices to avoid unnecessary ADB traffic
                            var needsEnrich = manualRefresh ||
                                              !_lastEnrichedAtUtc.TryGetValue(serial, out var lastAt) ||
                                              (now - lastAt) >= TimeSpan.FromSeconds(12) ||
                                              !device.ApiLevel.HasValue;

                            if (needsEnrich)
                            {
                                devicesToEnrich.Add(device);
                            }
                        }
                    }
                    else if (transport.State == DeviceConnectionState.Offline)
                    {
                        // Never repeatedly query an offline device!
                        device.State = DeviceConnectionState.Offline;
                        if (_retryStates.TryGetValue(serial, out var retry))
                        {
                            device.ConsecutiveFailures = retry.ConsecutiveFailures;
                            device.RetryLimitReached = retry.RetryLimitReached;
                        }
                    }

                    mergedList.Add(device);
                }

                // Append saved wireless endpoints that are NOT currently present in ADB transports
                foreach (var saved in _savedEndpoints.Values)
                {
                    if (transportsBySerial.ContainsKey(saved.Endpoint))
                    {
                        continue;
                    }

                    var isExpDisc = _explicitlyDisconnected.Contains(saved.Endpoint);
                    var hasTrans = _transitionalStates.TryGetValue(saved.Endpoint, out var transState);
                    _connectionErrors.TryGetValue(saved.Endpoint, out var errMsg);

                    var state = hasTrans
                        ? transState
                        : (!string.IsNullOrWhiteSpace(errMsg) && !isExpDisc
                            ? DeviceConnectionState.ConnectionFailed
                            : DeviceConnectionState.Disconnected);

                    var offlineSaved = new AndroidDevice
                    {
                        Serial = saved.Endpoint,
                        Model = string.IsNullOrWhiteSpace(saved.LastKnownName) ? saved.Endpoint : saved.LastKnownName,
                        ConnectionType = DeviceConnectionType.Wireless,
                        State = state,
                        IsSavedEndpoint = true,
                        IsExplicitlyDisconnected = isExpDisc,
                        IsConnectedInSharedAdb = false,
                        LastErrorMessage = errMsg ?? string.Empty
                    };

                    if (_lastEnrichedCache.TryGetValue(saved.Endpoint, out var cached))
                    {
                        CopyEnrichedFields(cached, offlineSaved);
                    }

                    mergedList.Add(offlineSaved);
                }
            }

            // 2. Run bounded per-device enrichment ONLY for eligible Connected devices
            if (devicesToEnrich.Count > 0)
            {
                var enrichTasks = devicesToEnrich.Select(d => EnrichSingleWithBackoffAsync(d, cancellationToken)).ToArray();
                await Task.WhenAll(enrichTasks).ConfigureAwait(false);
            }

            // Order: Connected first, then transitional/unauthorized/offline, then Disconnected saved endpoints
            var ordered = mergedList
                .OrderBy(GetSortRank)
                .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.Serial, StringComparer.OrdinalIgnoreCase)
                .ToList();

            lock (_lock)
            {
                _currentDevices = ordered;
            }

            PublishUpdated(ordered);
            return ordered.Select(d => d.Clone()).ToList();
        }

        private async Task EnrichSingleWithBackoffAsync(AndroidDevice device, CancellationToken cancellationToken)
        {
            var success = false;
            try
            {
                success = await _discoveryService.EnrichConnectedDeviceAsync(device, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                success = false;
            }

            var now = _utcNow();
            lock (_lock)
            {
                if (success)
                {
                    _retryStates.Remove(device.Serial);
                    _connectionErrors.Remove(device.Serial);
                    device.ConsecutiveFailures = 0;
                    device.RetryLimitReached = false;
                    device.LastErrorMessage = string.Empty;
                    _lastEnrichedCache[device.Serial] = device.Clone();
                    _lastEnrichedAtUtc[device.Serial] = now;

                    if (device.IsWireless && _savedEndpoints.TryGetValue(device.Serial, out var saved))
                    {
                        saved.LastKnownName = device.DisplayName;
                        saved.LastConnectedUtc = now;
                    }
                }
                else
                {
                    if (!_retryStates.TryGetValue(device.Serial, out var retry))
                    {
                        retry = new RetryState();
                        _retryStates[device.Serial] = retry;
                    }

                    retry.ConsecutiveFailures++;
                    retry.LastError = "Device did not respond to ADB status query.";

                    if (retry.ConsecutiveFailures >= _maxTransientRetries)
                    {
                        retry.RetryLimitReached = true;
                        retry.NextAllowedAttemptUtc = DateTime.MaxValue;
                        device.State = DeviceConnectionState.Offline;
                    }
                    else
                    {
                        // Exponential backoff: 5s, 15s, 45s...
                        var delaySeconds = 5 * (int)Math.Pow(3, retry.ConsecutiveFailures - 1);
                        retry.NextAllowedAttemptUtc = now.AddSeconds(delaySeconds);
                    }

                    device.ConsecutiveFailures = retry.ConsecutiveFailures;
                    device.RetryLimitReached = retry.RetryLimitReached;
                    device.LastErrorMessage = retry.LastError;
                }
            }
        }

        public async Task<ConnectionOperationResult> ConnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var normalized = NormalizeEndpoint(endpoint);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return new ConnectionOperationResult
                {
                    Success = false,
                    Endpoint = string.Empty,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = "Enter a network endpoint in host:port format (for example, 192.168.1.50:5555)."
                };
            }

            var now = _utcNow();
            lock (_lock)
            {
                _explicitlyDisconnected.Remove(normalized);
                _retryStates.Remove(normalized);
                _connectionErrors.Remove(normalized);
                _transitionalStates[normalized] = DeviceConnectionState.Connecting;
                EnsureSavedEndpointLocked(normalized, normalized, now);
            }

            EmitSnapshotWithCurrentState();

            try
            {
                var res = await _discoveryService.ConnectWirelessAsync(normalized, cancellationToken).ConfigureAwait(false);
                var combined = ((res.StandardOutput ?? string.Empty) + " " + (res.StandardError ?? string.Empty)).Trim();
                var failedText =
                    combined.IndexOf("cannot connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    combined.IndexOf("failed to connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    combined.IndexOf("unable to connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    combined.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    combined.IndexOf("no route", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    combined.IndexOf("bad port", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!res.IsSuccess || failedText)
                {
                    var errMsg = string.IsNullOrWhiteSpace(combined) ? res.CombinedError : combined;
                    lock (_lock)
                    {
                        _transitionalStates.Remove(normalized);
                        _connectionErrors[normalized] = errMsg;
                    }

                    await RefreshSafeAfterTransitionAsync(cancellationToken).ConfigureAwait(false);
                    return new ConnectionOperationResult
                    {
                        Success = false,
                        Endpoint = normalized,
                        ResultingState = DeviceConnectionState.ConnectionFailed,
                        Message = errMsg
                    };
                }

                lock (_lock)
                {
                    _transitionalStates.Remove(normalized);
                    _connectionErrors.Remove(normalized);
                    EnsureSavedEndpointLocked(normalized, normalized, _utcNow());
                }

                var updated = await RefreshAsync(manualRefresh: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                var matched = updated.FirstOrDefault(d => string.Equals(d.Serial, normalized, StringComparison.OrdinalIgnoreCase));
                var finalState = matched != null ? matched.State : DeviceConnectionState.Connected;

                return new ConnectionOperationResult
                {
                    Success = finalState == DeviceConnectionState.Connected || finalState == DeviceConnectionState.Unauthorized,
                    Endpoint = normalized,
                    ResultingState = finalState,
                    Message = string.IsNullOrWhiteSpace(combined) ? "Connected to " + normalized + "." : combined
                };
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _transitionalStates.Remove(normalized);
                    _connectionErrors[normalized] = ex.Message;
                }

                await RefreshSafeAfterTransitionAsync(cancellationToken).ConfigureAwait(false);
                return new ConnectionOperationResult
                {
                    Success = false,
                    Endpoint = normalized,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = ex.Message
                };
            }
        }

        public Task<IReadOnlyList<WirelessMdnsService>> DiscoverWirelessServicesAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return _discoveryService.DiscoverWirelessServicesAsync(cancellationToken);
        }

        public async Task<WirelessPairingResult> PairAndConnectWirelessAsync(
            string pairingEndpoint,
            string pairingCode,
            string connectEndpoint = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var trimmedPairing = (pairingEndpoint ?? string.Empty).Trim();
            if (!AdbDeviceParser.TryParseHostAndPort(trimmedPairing, out var pairingHost, out _))
            {
                return new WirelessPairingResult
                {
                    PairSucceeded = false,
                    ConnectedAfterPairing = false,
                    PairingEndpoint = trimmedPairing,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = "Enter the pairing IP address and port shown on your Android device (for example, 192.168.1.50:37123)."
                };
            }

            if (string.IsNullOrWhiteSpace(pairingCode))
            {
                return new WirelessPairingResult
                {
                    PairSucceeded = false,
                    ConnectedAfterPairing = false,
                    PairingEndpoint = trimmedPairing,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = "Enter the 6-digit Wi-Fi pairing code shown on your Android device."
                };
            }

            ProcessExecutionResult pairRes;
            try
            {
                pairRes = await _discoveryService.PairWirelessAsync(trimmedPairing, pairingCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new WirelessPairingResult
                {
                    PairSucceeded = false,
                    ConnectedAfterPairing = false,
                    PairingEndpoint = trimmedPairing,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = ex.Message
                };
            }

            var combined = ((pairRes.StandardOutput ?? string.Empty) + " " + (pairRes.StandardError ?? string.Empty)).Trim();
            var pairFailedText =
                combined.IndexOf("Failed:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("Wrong password", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("Unable to start pairing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("error:", StringComparison.OrdinalIgnoreCase) >= 0;

            var pairSucceeded = pairRes.IsSuccess &&
                                !pairFailedText &&
                                (combined.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 string.IsNullOrWhiteSpace(pairRes.StandardError));

            if (!pairSucceeded)
            {
                return new WirelessPairingResult
                {
                    PairSucceeded = false,
                    ConnectedAfterPairing = false,
                    PairingEndpoint = trimmedPairing,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = string.IsNullOrWhiteSpace(combined)
                        ? (string.IsNullOrWhiteSpace(pairRes.CombinedError) ? "Wireless ADB pairing failed." : pairRes.CombinedError)
                        : combined
                };
            }

            var guid = AdbDeviceParser.ParsePairingGuid(combined);
            var explicitConnect = (connectEndpoint ?? string.Empty).Trim();

            // 1. If user explicitly provided the main Wireless Debugging IP:port, connect to it directly
            if (!string.IsNullOrWhiteSpace(explicitConnect))
            {
                var connRes = await ConnectWirelessAsync(explicitConnect, cancellationToken).ConfigureAwait(false);
                return new WirelessPairingResult
                {
                    PairSucceeded = true,
                    ConnectedAfterPairing = connRes.Success,
                    PairingEndpoint = trimmedPairing,
                    ConnectedEndpoint = connRes.Endpoint,
                    DeviceGuid = guid,
                    ResultingState = connRes.ResultingState,
                    Message = connRes.Success
                        ? string.Format("Paired with {0} and connected to {1}.", trimmedPairing, connRes.Endpoint)
                        : string.Format("Paired with {0}, but connecting to {1} failed: {2}", trimmedPairing, connRes.Endpoint, connRes.Message)
                };
            }

            // 2. Check if ADB's built-in mDNS auto-connected the newly paired TLS device
            var refreshed = await RefreshAsync(manualRefresh: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            var autoConnected = FindMatchingAutoConnectedDevice(refreshed, guid, pairingHost);
            if (autoConnected != null)
            {
                return new WirelessPairingResult
                {
                    PairSucceeded = true,
                    ConnectedAfterPairing = true,
                    PairingEndpoint = trimmedPairing,
                    ConnectedEndpoint = autoConnected.Serial,
                    DeviceGuid = guid,
                    ResultingState = autoConnected.State,
                    Message = string.Format("Paired with {0} and connected to {1}.", trimmedPairing, autoConnected.Serial)
                };
            }

            // 3. Otherwise look up the device's _adb-tls-connect._tcp port via mDNS and connect automatically.
            // Android 11/12+ devices can take ~1-2 seconds after dismissing the pairing modal to re-advertise _adb-tls-connect._tcp.
            WirelessMdnsService connectService = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var mdnsServices = await _discoveryService.DiscoverWirelessServicesAsync(cancellationToken).ConfigureAwait(false);
                connectService = FindMatchingConnectService(mdnsServices, guid, pairingHost);
                if (connectService != null)
                {
                    break;
                }

                // Also re-check if ADB's own mDNS daemon auto-connected the device while we waited
                if (attempt > 0)
                {
                    var recheck = await RefreshAsync(manualRefresh: false, cancellationToken: cancellationToken).ConfigureAwait(false);
                    var lateAuto = FindMatchingAutoConnectedDevice(recheck, guid, pairingHost);
                    if (lateAuto != null)
                    {
                        return new WirelessPairingResult
                        {
                            PairSucceeded = true,
                            ConnectedAfterPairing = true,
                            PairingEndpoint = trimmedPairing,
                            ConnectedEndpoint = lateAuto.Serial,
                            DeviceGuid = guid,
                            ResultingState = lateAuto.State,
                            Message = string.Format("Paired with {0} and connected to {1}.", trimmedPairing, lateAuto.Serial)
                        };
                    }
                }

                if (attempt < 2)
                {
                    await Task.Delay(700, cancellationToken).ConfigureAwait(false);
                }
            }

            if (connectService != null)
            {
                var connRes = await ConnectWirelessAsync(connectService.Endpoint, cancellationToken).ConfigureAwait(false);
                return new WirelessPairingResult
                {
                    PairSucceeded = true,
                    ConnectedAfterPairing = connRes.Success,
                    PairingEndpoint = trimmedPairing,
                    ConnectedEndpoint = connRes.Endpoint,
                    DeviceGuid = guid,
                    ResultingState = connRes.ResultingState,
                    Message = connRes.Success
                        ? string.Format("Paired with {0} and connected to {1} via Wi-Fi discovery.", trimmedPairing, connRes.Endpoint)
                        : string.Format("Paired with {0}, but auto-connecting to {1} failed: {2}", trimmedPairing, connectService.Endpoint, connRes.Message)
                };
            }

            return new WirelessPairingResult
            {
                PairSucceeded = true,
                ConnectedAfterPairing = false,
                PairingEndpoint = trimmedPairing,
                DeviceGuid = guid,
                ResultingState = DeviceConnectionState.Disconnected,
                Message = string.Format(
                    "Successfully paired with {0}. Enter the Wireless Debugging IP address & port shown on your device's main Wireless Debugging screen to connect.",
                    trimmedPairing)
            };
        }

        private static AndroidDevice FindMatchingAutoConnectedDevice(
            IReadOnlyList<AndroidDevice> devices,
            string guid,
            string pairingHost)
        {
            if (devices == null || devices.Count == 0) return null;

            if (!string.IsNullOrWhiteSpace(guid))
            {
                var byGuid = devices.FirstOrDefault(d =>
                    d.IsOnline &&
                    d.Serial.StartsWith(guid, StringComparison.OrdinalIgnoreCase));
                if (byGuid != null) return byGuid;
            }

            if (!string.IsNullOrWhiteSpace(pairingHost))
            {
                var byHost = devices.FirstOrDefault(d =>
                    d.IsOnline &&
                    d.IsWireless &&
                    AdbDeviceParser.TryParseHostAndPort(d.Serial, out var h, out _) &&
                    string.Equals(h, pairingHost, StringComparison.OrdinalIgnoreCase));
                if (byHost != null) return byHost;
            }

            return null;
        }

        private static WirelessMdnsService FindMatchingConnectService(
            IReadOnlyList<WirelessMdnsService> services,
            string guid,
            string pairingHost)
        {
            if (services == null || services.Count == 0) return null;

            var tlsConnectServices = services.Where(s => s.ServiceType == WirelessMdnsServiceType.TlsConnect).ToList();
            if (!string.IsNullOrWhiteSpace(guid))
            {
                var byGuid = tlsConnectServices.FirstOrDefault(s =>
                    string.Equals(s.ServiceName, guid, StringComparison.OrdinalIgnoreCase));
                if (byGuid != null) return byGuid;
            }

            if (!string.IsNullOrWhiteSpace(pairingHost))
            {
                var byHost = tlsConnectServices.FirstOrDefault(s =>
                    string.Equals(s.Host, pairingHost, StringComparison.OrdinalIgnoreCase));
                if (byHost != null) return byHost;
            }

            return null;
        }

        public async Task<ConnectionOperationResult> DisconnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var normalized = NormalizeEndpoint(endpoint);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return new ConnectionOperationResult
                {
                    Success = false,
                    Endpoint = string.Empty,
                    ResultingState = DeviceConnectionState.Unknown,
                    Message = "Select a wireless device endpoint to disconnect."
                };
            }

            // 1. Mark Disconnecting immediately & notify UI/services to stop Logcat, scrcpy, console & queries for THIS device ONLY
            lock (_lock)
            {
                _transitionalStates[normalized] = DeviceConnectionState.Disconnecting;
                _explicitlyDisconnected.Add(normalized);
                _retryStates.Remove(normalized);
                _connectionErrors.Remove(normalized);
                EnsureSavedEndpointLocked(normalized, GetCachedDisplayNameLocked(normalized), null);
            }

            var stoppingHandler = DeviceDisconnecting;
            if (stoppingHandler != null)
            {
                stoppingHandler(this, normalized);
            }

            EmitSnapshotWithCurrentState();

            // 2. Disconnect ONLY this specific network transport (never other devices, never kill-server!)
            ProcessExecutionResult res;
            try
            {
                res = await _discoveryService.DisconnectWirelessAsync(normalized, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock)
                {
                    _transitionalStates.Remove(normalized);
                }
            }

            await RefreshSafeAfterTransitionAsync(cancellationToken).ConfigureAwait(false);

            var msg = string.IsNullOrWhiteSpace(res.StandardOutput)
                ? "Disconnected " + normalized + "."
                : res.StandardOutput.Trim();

            return new ConnectionOperationResult
            {
                Success = true,
                Endpoint = normalized,
                ResultingState = DeviceConnectionState.Disconnected,
                Message = msg
            };
        }

        public async Task<ConnectionOperationResult> ReconnectWirelessAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var normalized = NormalizeEndpoint(endpoint);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return await ConnectWirelessAsync(endpoint, cancellationToken).ConfigureAwait(false);
            }

            // For mDNS TLS transports (e.g. adb-XXXX._adb-tls-connect._tcp), re-attach if already in shared ADB
            // or resolve its current dynamic IP:port via mDNS before calling adb connect.
            var isMdnsTransport =
                normalized.IndexOf("._adb-tls-connect.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.IndexOf("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isMdnsTransport)
            {
                lock (_lock)
                {
                    _explicitlyDisconnected.Remove(normalized);
                    _retryStates.Remove(normalized);
                    _connectionErrors.Remove(normalized);
                }

                var refreshed = await RefreshAsync(manualRefresh: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                var existing = refreshed.FirstOrDefault(d =>
                    string.Equals(d.Serial, normalized, StringComparison.OrdinalIgnoreCase) &&
                    d.IsOnline);
                if (existing != null)
                {
                    return new ConnectionOperationResult
                    {
                        Success = true,
                        Endpoint = existing.Serial,
                        ResultingState = existing.State,
                        Message = "Reconnected to " + existing.Serial + "."
                    };
                }

                var dotIdx = normalized.IndexOf("._adb-tls-connect", StringComparison.OrdinalIgnoreCase);
                var serviceName = dotIdx > 0 ? normalized.Substring(0, dotIdx) : normalized;
                var services = await _discoveryService.DiscoverWirelessServicesAsync(cancellationToken).ConfigureAwait(false);
                var matchedService = services.FirstOrDefault(s =>
                    s.ServiceType == WirelessMdnsServiceType.TlsConnect &&
                    string.Equals(s.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));

                if (matchedService != null)
                {
                    return await ConnectWirelessAsync(matchedService.Endpoint, cancellationToken).ConfigureAwait(false);
                }

                return new ConnectionOperationResult
                {
                    Success = false,
                    Endpoint = normalized,
                    ResultingState = DeviceConnectionState.ConnectionFailed,
                    Message = "Device is no longer broadcasting on Wi-Fi mDNS. Confirm Wireless Debugging is enabled on the device and try Connect Wi-Fi."
                };
            }

            return await ConnectWirelessAsync(normalized, cancellationToken).ConfigureAwait(false);
        }

        public async Task<ConnectionOperationResult> ForgetEndpointAsync(
            string endpoint,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var normalized = NormalizeEndpoint(endpoint);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return new ConnectionOperationResult
                {
                    Success = false,
                    Endpoint = string.Empty,
                    ResultingState = DeviceConnectionState.Unknown,
                    Message = "Invalid endpoint."
                };
            }

            bool isCurrentlyConnected;
            lock (_lock)
            {
                isCurrentlyConnected = _currentDevices.Any(d =>
                    string.Equals(d.Serial, normalized, StringComparison.OrdinalIgnoreCase) &&
                    d.IsOnline);
            }

            if (isCurrentlyConnected)
            {
                await DisconnectWirelessAsync(normalized, cancellationToken).ConfigureAwait(false);
            }

            lock (_lock)
            {
                _savedEndpoints.Remove(normalized);
                _explicitlyDisconnected.Remove(normalized);
                _retryStates.Remove(normalized);
                _connectionErrors.Remove(normalized);
                _transitionalStates.Remove(normalized);
                _lastEnrichedCache.Remove(normalized);
                _lastEnrichedAtUtc.TryRemove(normalized, out _);
            }

            await RefreshSafeAfterTransitionAsync(cancellationToken).ConfigureAwait(false);

            return new ConnectionOperationResult
            {
                Success = true,
                Endpoint = normalized,
                ResultingState = DeviceConnectionState.Disconnected,
                Message = "Removed saved endpoint " + normalized + "."
            };
        }

        private async Task RefreshSafeAfterTransitionAsync(CancellationToken cancellationToken)
        {
            try
            {
                await RefreshAsync(manualRefresh: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                EmitSnapshotWithCurrentState();
            }
        }

        private void EmitSnapshotWithCurrentState()
        {
            List<AndroidDevice> updated;
            lock (_lock)
            {
                updated = _currentDevices.Select(d =>
                {
                    var clone = d.Clone();
                    if (_transitionalStates.TryGetValue(clone.Serial, out var t))
                    {
                        clone.State = t;
                    }
                    else if (_explicitlyDisconnected.Contains(clone.Serial))
                    {
                        clone.IsExplicitlyDisconnected = true;
                        clone.State = DeviceConnectionState.Disconnected;
                    }
                    return clone;
                }).ToList();

                // Ensure newly-connecting endpoint appears immediately in UI even before ADB responds
                foreach (var kvp in _transitionalStates)
                {
                    if (!updated.Any(d => string.Equals(d.Serial, kvp.Key, StringComparison.OrdinalIgnoreCase)))
                    {
                        updated.Add(new AndroidDevice
                        {
                            Serial = kvp.Key,
                            Model = GetCachedDisplayNameLocked(kvp.Key),
                            ConnectionType = DeviceConnectionType.Wireless,
                            State = kvp.Value,
                            IsSavedEndpoint = _savedEndpoints.ContainsKey(kvp.Key)
                        });
                    }
                }

                _currentDevices = updated;
            }

            PublishUpdated(updated);
        }

        private void PublishUpdated(IReadOnlyList<AndroidDevice> devices)
        {
            var handler = DevicesUpdated;
            if (handler != null)
            {
                handler(this, devices.Select(d => d.Clone()).ToList());
            }
        }

        private void EnsureSavedEndpointLocked(string endpoint, string displayName, DateTime? lastConnectedUtc)
        {
            if (!_savedEndpoints.TryGetValue(endpoint, out var saved))
            {
                saved = new SavedWirelessEndpoint
                {
                    Endpoint = endpoint,
                    LastKnownName = string.IsNullOrWhiteSpace(displayName) ? endpoint : displayName,
                    AutoReconnect = false,
                    LastConnectedUtc = lastConnectedUtc
                };
                _savedEndpoints[endpoint] = saved;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(displayName) && !string.Equals(displayName, endpoint, StringComparison.OrdinalIgnoreCase))
                {
                    saved.LastKnownName = displayName;
                }
                if (lastConnectedUtc.HasValue)
                {
                    saved.LastConnectedUtc = lastConnectedUtc;
                }
            }
        }

        private string GetCachedDisplayNameLocked(string serial)
        {
            if (_lastEnrichedCache.TryGetValue(serial, out var cached) && !string.IsNullOrWhiteSpace(cached.DisplayName))
            {
                return cached.DisplayName;
            }

            if (_savedEndpoints.TryGetValue(serial, out var saved) && !string.IsNullOrWhiteSpace(saved.LastKnownName))
            {
                return saved.LastKnownName;
            }

            return serial;
        }

        private static void CopyEnrichedFields(AndroidDevice source, AndroidDevice target)
        {
            if (!string.IsNullOrWhiteSpace(source.Manufacturer) && source.Manufacturer != AppConstants.Unavailable)
                target.Manufacturer = source.Manufacturer;
            if (!string.IsNullOrWhiteSpace(source.Model) && source.Model != AppConstants.Unavailable)
                target.Model = source.Model;
            if (!string.IsNullOrWhiteSpace(source.AndroidVersion) && source.AndroidVersion != AppConstants.Unavailable)
                target.AndroidVersion = source.AndroidVersion;
            if (source.ApiLevel.HasValue)
                target.ApiLevel = source.ApiLevel;
            if (source.BatteryPercentage.HasValue)
                target.BatteryPercentage = source.BatteryPercentage;
            if (!string.IsNullOrWhiteSpace(source.Locale))
                target.Locale = source.Locale;
            if (!string.IsNullOrWhiteSpace(source.HardwareSerial))
                target.HardwareSerial = source.HardwareSerial;
        }

        private static int GetSortRank(AndroidDevice d)
        {
            if (d.IsOnline) return 0;
            if (d.State == DeviceConnectionState.Connecting || d.State == DeviceConnectionState.Disconnecting) return 1;
            if (d.State == DeviceConnectionState.Unauthorized || d.State == DeviceConnectionState.Authorizing) return 2;
            if (d.State == DeviceConnectionState.Offline || d.State == DeviceConnectionState.ConnectionFailed) return 3;
            return 4; // Disconnected saved endpoints last
        }

        public static string NormalizeEndpoint(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var trimmed = raw.Trim();
            // Default ADB TCP port 5555 ONLY when user enters a bare IPv4 address without a port
            // (never modify mDNS service names such as adb-SERIAL._adb-tls-connect._tcp)
            if (!trimmed.Contains(":") &&
                IPAddress.TryParse(trimmed, out var ip) &&
                ip.AddressFamily == AddressFamily.InterNetwork)
            {
                return trimmed + ":5555";
            }
            return trimmed;
        }
    }
}
