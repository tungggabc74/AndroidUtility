using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Parsing
{
    public static class AdbDeviceParser
    {
        private static readonly Regex HostPortRegex = new Regex(@"^(\[?[0-9a-fA-F:\.]+\]?):(\d{1,5})$", RegexOptions.Compiled);
        private static readonly Regex PairingGuidRegex = new Regex(@"\[guid=([^\]]+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static IReadOnlyList<AndroidDevice> ParseDevicesOutput(string output)
        {
            var devices = new List<AndroidDevice>();
            if (string.IsNullOrWhiteSpace(output))
            {
                return devices;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                if (line.StartsWith("List of devices attached", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("* daemon", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                var serial = parts[0];
                var rawState = parts[1];
                var metadataStartIndex = 2;

                if (string.Equals(rawState, "no", StringComparison.OrdinalIgnoreCase) &&
                    parts.Length >= 3 &&
                    parts[2].StartsWith("permissions", StringComparison.OrdinalIgnoreCase))
                {
                    rawState = "no permissions";
                    metadataStartIndex = 3;
                }

                var device = new AndroidDevice
                {
                    Serial = serial,
                    RawState = rawState,
                    State = ParseState(rawState),
                    IsConnectedInSharedAdb = ParseState(rawState) == DeviceConnectionState.Connected
                };

                for (var i = metadataStartIndex; i < parts.Length; i++)
                {
                    var token = parts[i];
                    var colonIdx = token.IndexOf(':');
                    if (colonIdx <= 0 || colonIdx >= token.Length - 1)
                    {
                        continue;
                    }

                    var key = token.Substring(0, colonIdx);
                    var value = token.Substring(colonIdx + 1).Replace('_', ' ').Trim();
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    if (string.Equals(key, "product", StringComparison.OrdinalIgnoreCase))
                    {
                        device.Product = value;
                    }
                    else if (string.Equals(key, "model", StringComparison.OrdinalIgnoreCase))
                    {
                        device.Model = value;
                    }
                    else if (string.Equals(key, "device", StringComparison.OrdinalIgnoreCase))
                    {
                        device.DeviceCodename = value;
                    }
                    else if (string.Equals(key, "transport_id", StringComparison.OrdinalIgnoreCase))
                    {
                        device.TransportId = value;
                    }
                    else if (string.Equals(key, "usb", StringComparison.OrdinalIgnoreCase))
                    {
                        device.UsbDescriptor = token.Substring(colonIdx + 1);
                    }
                }

                device.ConnectionType = InferConnectionType(serial, device.UsbDescriptor);
                devices.Add(device);
            }

            return devices;
        }

        public static DeviceConnectionState ParseState(string rawState)
        {
            if (string.IsNullOrWhiteSpace(rawState))
            {
                return DeviceConnectionState.Unknown;
            }

            var normalized = rawState.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "device":
                    return DeviceConnectionState.Connected;
                case "unauthorized":
                    return DeviceConnectionState.Unauthorized;
                case "offline":
                    return DeviceConnectionState.Offline;
                case "recovery":
                    return DeviceConnectionState.Recovery;
                case "sideload":
                    return DeviceConnectionState.Sideload;
                case "bootloader":
                    return DeviceConnectionState.Bootloader;
                case "authorizing":
                    return DeviceConnectionState.Authorizing;
                case "no permissions":
                    return DeviceConnectionState.NoPermissions;
                default:
                    if (normalized.StartsWith("no permissions"))
                    {
                        return DeviceConnectionState.NoPermissions;
                    }
                    return DeviceConnectionState.Unknown;
            }
        }

        public static DeviceConnectionType InferConnectionType(string serial, string usbDescriptor)
        {
            if (string.IsNullOrWhiteSpace(serial))
            {
                return DeviceConnectionType.Unknown;
            }

            if (serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase))
            {
                return DeviceConnectionType.Emulator;
            }

            if (serial.IndexOf("._adb-tls-connect.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                serial.IndexOf("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return DeviceConnectionType.Wireless;
            }

            var hostMatch = HostPortRegex.Match(serial);
            if (hostMatch.Success)
            {
                var host = hostMatch.Groups[1].Value.Trim('[', ']');
                if (IPAddress.TryParse(host, out _) || host.Contains("."))
                {
                    return DeviceConnectionType.Wireless;
                }
            }

            if (!string.IsNullOrWhiteSpace(usbDescriptor))
            {
                return DeviceConnectionType.Usb;
            }

            return DeviceConnectionType.Usb;
        }

        public static int? ParseApiLevel(string rawSdk)
        {
            if (string.IsNullOrWhiteSpace(rawSdk))
            {
                return null;
            }

            if (int.TryParse(rawSdk.Trim(), out var level) && level > 0 && level < 1000)
            {
                return level;
            }

            return null;
        }

        public static int? ParseBatteryLevel(string dumpsysBatteryOutput)
        {
            if (string.IsNullOrWhiteSpace(dumpsysBatteryOutput))
            {
                return null;
            }

            var lines = dumpsysBatteryOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.StartsWith("level:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line.Substring("level:".Length).Trim();
                    if (int.TryParse(val, out var level) && level >= 0 && level <= 100)
                    {
                        return level;
                    }
                }
            }

            return null;
        }

        public static IReadOnlyList<WirelessMdnsService> ParseMdnsServicesOutput(string output)
        {
            var services = new List<WirelessMdnsService>();
            if (string.IsNullOrWhiteSpace(output))
            {
                return services;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) ||
                    line.StartsWith("List of discovered", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("* daemon", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3)
                {
                    continue;
                }

                var serviceName = parts[0].Trim();
                var regType = parts[1].Trim();
                var endpoint = parts[2].Trim();

                if (!TryParseHostAndPort(endpoint, out var host, out var port))
                {
                    continue;
                }

                var serviceType = WirelessMdnsServiceType.Unknown;
                if (regType.IndexOf("_adb-tls-pairing", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    serviceType = WirelessMdnsServiceType.TlsPairing;
                }
                else if (regType.IndexOf("_adb-tls-connect", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    serviceType = WirelessMdnsServiceType.TlsConnect;
                }
                else if (regType.IndexOf("_adb._tcp", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    serviceType = WirelessMdnsServiceType.LegacyTcp;
                }

                services.Add(new WirelessMdnsService
                {
                    ServiceName = serviceName,
                    RegType = regType,
                    ServiceType = serviceType,
                    Endpoint = endpoint,
                    Host = host,
                    Port = port
                });
            }

            return services;
        }

        public static bool TryParseHostAndPort(string endpoint, out string host, out int port)
        {
            host = string.Empty;
            port = 0;

            if (string.IsNullOrWhiteSpace(endpoint))
            {
                return false;
            }

            var match = HostPortRegex.Match(endpoint.Trim());
            if (!match.Success)
            {
                return false;
            }

            if (!int.TryParse(match.Groups[2].Value, out port) || port < 1 || port > 65535)
            {
                port = 0;
                return false;
            }

            host = match.Groups[1].Value.Trim('[', ']');
            return !string.IsNullOrWhiteSpace(host);
        }

        public static string ParsePairingGuid(string pairOutput)
        {
            if (string.IsNullOrWhiteSpace(pairOutput))
            {
                return string.Empty;
            }

            var match = PairingGuidRegex.Match(pairOutput);
            return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
        }
    }
}
