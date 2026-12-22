using System;

namespace AndroidUtility.Core.Models
{
    public enum DeviceConnectionState
    {
        Unknown = 0,
        Connected = 1,
        Connecting = 2,
        Disconnecting = 3,
        Disconnected = 4,
        Offline = 5,
        Unauthorized = 6,
        ConnectionFailed = 7,
        Recovery = 8,
        Sideload = 9,
        Bootloader = 10,
        Authorizing = 11,
        NoPermissions = 12
    }

    public enum DeviceConnectionType
    {
        Unknown = 0,
        Usb = 1,
        Wireless = 2,
        Emulator = 3
    }

    public sealed class SavedWirelessEndpoint
    {
        public string Endpoint { get; set; } = string.Empty;
        public string LastKnownName { get; set; } = string.Empty;
        public bool AutoReconnect { get; set; }
        public DateTime? LastConnectedUtc { get; set; }
    }

    public sealed class AndroidDevice
    {
        public string Serial { get; set; } = string.Empty;
        public string HardwareSerial { get; set; } = string.Empty;
        public DeviceConnectionState State { get; set; }
        public string RawState { get; set; } = string.Empty;
        public string Manufacturer { get; set; } = AppConstants.Unavailable;
        public string Model { get; set; } = AppConstants.Unavailable;
        public string Product { get; set; } = AppConstants.Unavailable;
        public string DeviceCodename { get; set; } = AppConstants.Unavailable;
        public string TransportId { get; set; } = string.Empty;
        public string UsbDescriptor { get; set; } = string.Empty;
        public DeviceConnectionType ConnectionType { get; set; }
        public string AndroidVersion { get; set; } = AppConstants.Unavailable;
        public int? ApiLevel { get; set; }
        public int? BatteryPercentage { get; set; }
        public string Locale { get; set; } = string.Empty;

        // Connection lifecycle metadata
        public bool IsSavedEndpoint { get; set; }
        public bool IsExplicitlyDisconnected { get; set; }
        public bool IsConnectedInSharedAdb { get; set; }
        public bool RetryLimitReached { get; set; }
        public int ConsecutiveFailures { get; set; }
        public string LastErrorMessage { get; set; } = string.Empty;

        public bool IsOnline
        {
            get { return State == DeviceConnectionState.Connected && !IsExplicitlyDisconnected; }
        }

        public bool IsConnected
        {
            get { return IsOnline; }
        }

        public bool IsWireless
        {
            get { return ConnectionType == DeviceConnectionType.Wireless; }
        }

        /// <summary>
        /// Stable physical device identifier preferring ro.serialno when available so backups remain bound
        /// to the exact same physical device across both USB and Wi-Fi ADB transports.
        /// </summary>
        public string StableDeviceId
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(HardwareSerial) &&
                    !string.Equals(HardwareSerial, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(HardwareSerial, "unknown", StringComparison.OrdinalIgnoreCase))
                {
                    return HardwareSerial.Trim();
                }

                return (Serial ?? string.Empty).Trim();
            }
        }

        public bool CanDisconnect
        {
            get
            {
                return IsWireless &&
                       !IsExplicitlyDisconnected &&
                       (State == DeviceConnectionState.Connected ||
                        State == DeviceConnectionState.Offline ||
                        State == DeviceConnectionState.Unauthorized ||
                        State == DeviceConnectionState.Authorizing ||
                        IsConnectedInSharedAdb) &&
                       State != DeviceConnectionState.Disconnecting;
            }
        }

        public bool CanReconnect
        {
            get
            {
                return IsWireless &&
                       (State == DeviceConnectionState.Disconnected ||
                        State == DeviceConnectionState.Offline ||
                        State == DeviceConnectionState.ConnectionFailed ||
                        IsExplicitlyDisconnected ||
                        RetryLimitReached) &&
                       State != DeviceConnectionState.Connecting &&
                       State != DeviceConnectionState.Disconnecting;
            }
        }

        public string DisplayName
        {
            get
            {
                var hasManufacturer = !string.IsNullOrWhiteSpace(Manufacturer) &&
                                      !string.Equals(Manufacturer, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase);
                var hasModel = !string.IsNullOrWhiteSpace(Model) &&
                               !string.Equals(Model, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase);

                if (hasManufacturer && hasModel)
                {
                    if (Model.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase))
                    {
                        return Model;
                    }

                    return Manufacturer + " " + Model;
                }

                if (hasModel)
                {
                    return Model;
                }

                if (!string.IsNullOrWhiteSpace(DeviceCodename) &&
                    !string.Equals(DeviceCodename, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase))
                {
                    return DeviceCodename;
                }

                return Serial;
            }
        }

        public string AndroidSummary
        {
            get
            {
                var hasVersion = !string.IsNullOrWhiteSpace(AndroidVersion) &&
                                 !string.Equals(AndroidVersion, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase);

                if (hasVersion && ApiLevel.HasValue)
                {
                    return "Android " + AndroidVersion + " (API " + ApiLevel.Value + ")";
                }

                if (hasVersion)
                {
                    return "Android " + AndroidVersion;
                }

                if (ApiLevel.HasValue)
                {
                    return "API " + ApiLevel.Value;
                }

                return AppConstants.Unavailable;
            }
        }

        public string BatterySummary
        {
            get
            {
                return BatteryPercentage.HasValue ? BatteryPercentage.Value + "%" : AppConstants.Unavailable;
            }
        }

        public string ConnectionTypeDisplay
        {
            get
            {
                switch (ConnectionType)
                {
                    case DeviceConnectionType.Usb: return "USB";
                    case DeviceConnectionType.Wireless: return "Wi-Fi";
                    case DeviceConnectionType.Emulator: return "Emulator";
                    default: return AppConstants.Unavailable;
                }
            }
        }

        public string StateDisplay
        {
            get
            {
                switch (State)
                {
                    case DeviceConnectionState.Connected: return "Connected";
                    case DeviceConnectionState.Connecting: return "Connecting";
                    case DeviceConnectionState.Disconnecting: return "Disconnecting";
                    case DeviceConnectionState.Disconnected: return "Disconnected";
                    case DeviceConnectionState.Offline: return "Offline";
                    case DeviceConnectionState.Unauthorized: return "Unauthorized";
                    case DeviceConnectionState.ConnectionFailed: return "Connection failed";
                    case DeviceConnectionState.Recovery: return "Recovery";
                    case DeviceConnectionState.Sideload: return "Sideload";
                    case DeviceConnectionState.Bootloader: return "Bootloader";
                    case DeviceConnectionState.Authorizing: return "Authorizing";
                    case DeviceConnectionState.NoPermissions: return "No Permissions";
                    default: return string.IsNullOrWhiteSpace(RawState) ? "Unknown" : RawState;
                }
            }
        }

        public string StateGuidance
        {
            get
            {
                if (IsExplicitlyDisconnected && IsConnectedInSharedAdb)
                {
                    return "Disconnected in Android Utility (another tool still has this transport registered in the shared ADB server). Click Reconnect to re-attach it to this session.";
                }

                switch (State)
                {
                    case DeviceConnectionState.Connected:
                        return "Connected and ready for ADB operations.";
                    case DeviceConnectionState.Connecting:
                        return "Connecting to the network ADB endpoint...";
                    case DeviceConnectionState.Disconnecting:
                        return "Stopping active operations and disconnecting this transport...";
                    case DeviceConnectionState.Disconnected:
                        return "Disconnected. Click Reconnect to establish a new ADB session.";
                    case DeviceConnectionState.ConnectionFailed:
                        return string.IsNullOrWhiteSpace(LastErrorMessage)
                            ? "Could not connect to this endpoint. Verify the IP address, port, and Wi-Fi network, then click Reconnect."
                            : LastErrorMessage;
                    case DeviceConnectionState.Unauthorized:
                        return "Check your Android device screen and tap 'Allow' on the USB/Wireless debugging authorization prompt.";
                    case DeviceConnectionState.Offline:
                        if (RetryLimitReached)
                        {
                            return "Device is offline. Automatic retry limit was reached to prevent background polling loops. Click Reconnect when the device is reachable again.";
                        }
                        return "Device is offline and will not be queried until it returns online or you click Reconnect.";
                    case DeviceConnectionState.Authorizing:
                        return "Waiting for debugging authorization on the Android device.";
                    case DeviceConnectionState.Recovery:
                        return "Device is in Recovery mode. Standard Android dashboard and app operations are unavailable.";
                    case DeviceConnectionState.Sideload:
                        return "Device is in ADB Sideload mode.";
                    case DeviceConnectionState.NoPermissions:
                        return "Insufficient permissions to communicate with this device.";
                    default:
                        return "Device is not ready for normal ADB operations.";
                }
            }
        }

        public AndroidDevice Clone()
        {
            return new AndroidDevice
            {
                Serial = Serial,
                HardwareSerial = HardwareSerial,
                State = State,
                RawState = RawState,
                Manufacturer = Manufacturer,
                Model = Model,
                Product = Product,
                DeviceCodename = DeviceCodename,
                TransportId = TransportId,
                UsbDescriptor = UsbDescriptor,
                ConnectionType = ConnectionType,
                AndroidVersion = AndroidVersion,
                ApiLevel = ApiLevel,
                BatteryPercentage = BatteryPercentage,
                Locale = Locale,
                IsSavedEndpoint = IsSavedEndpoint,
                IsExplicitlyDisconnected = IsExplicitlyDisconnected,
                IsConnectedInSharedAdb = IsConnectedInSharedAdb,
                RetryLimitReached = RetryLimitReached,
                ConsecutiveFailures = ConsecutiveFailures,
                LastErrorMessage = LastErrorMessage
            };
        }
    }

    public sealed class AdbEnvironmentInfo
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public bool IsAvailable { get; set; }
        public string VersionText { get; set; } = AppConstants.Unavailable;
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public sealed class ConnectionOperationResult
    {
        public bool Success { get; set; }
        public string Endpoint { get; set; } = string.Empty;
        public DeviceConnectionState ResultingState { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public enum WirelessMdnsServiceType
    {
        Unknown = 0,
        TlsPairing = 1,
        TlsConnect = 2,
        LegacyTcp = 3
    }

    public sealed class WirelessMdnsService
    {
        public string ServiceName { get; set; } = string.Empty;
        public string RegType { get; set; } = string.Empty;
        public WirelessMdnsServiceType ServiceType { get; set; }
        public string Endpoint { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }

        public string TypeDisplay
        {
            get
            {
                switch (ServiceType)
                {
                    case WirelessMdnsServiceType.TlsPairing: return "Pairing (Android 11+)";
                    case WirelessMdnsServiceType.TlsConnect: return "Wireless Debugging";
                    case WirelessMdnsServiceType.LegacyTcp: return "ADB TCP/IP";
                    default: return RegType;
                }
            }
        }

        public string DisplaySummary
        {
            get
            {
                return string.Format("{0}  •  {1}  •  {2}", Endpoint, TypeDisplay, ServiceName);
            }
        }
    }

    public sealed class WirelessPairingResult
    {
        public bool PairSucceeded { get; set; }
        public bool ConnectedAfterPairing { get; set; }
        public string PairingEndpoint { get; set; } = string.Empty;
        public string ConnectedEndpoint { get; set; } = string.Empty;
        public string DeviceGuid { get; set; } = string.Empty;
        public DeviceConnectionState ResultingState { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
