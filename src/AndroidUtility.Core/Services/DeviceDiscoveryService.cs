using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    public sealed class DeviceDiscoveryService : IDeviceDiscoveryService
    {
        private readonly IAdbService _adbService;

        public DeviceDiscoveryService(IAdbService adbService)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
        }

        public async Task<IReadOnlyList<AndroidDevice>> EnumerateTransportsAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = await _adbService.ExecuteHostCommandAsync(
                new[] { "devices", "-l" },
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(result.CombinedError)
                        ? "Unable to query connected ADB devices."
                        : result.CombinedError);
            }

            return AdbDeviceParser.ParseDevicesOutput(result.StandardOutput);
        }

        public async Task<IReadOnlyList<AndroidDevice>> GetDevicesAsync(
            bool enrichOnlineDevices = true,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var devices = await EnumerateTransportsAsync(cancellationToken).ConfigureAwait(false);

            if (enrichOnlineDevices && devices.Count > 0)
            {
                var enrichTasks = devices
                    .Where(d => d.IsOnline)
                    .Select(d => EnrichConnectedDeviceAsync(d, cancellationToken))
                    .ToArray();

                if (enrichTasks.Length > 0)
                {
                    await Task.WhenAll(enrichTasks).ConfigureAwait(false);
                }
            }

            return devices;
        }

        public async Task<bool> EnrichConnectedDeviceAsync(
            AndroidDevice device,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (device == null || !device.IsOnline)
            {
                return false;
            }

            try
            {
                var summaryScript =
                    "echo __MFR__=$(getprop ro.product.manufacturer); " +
                    "echo __MOD__=$(getprop ro.product.model); " +
                    "echo __SERNO__=$(getprop ro.serialno); " +
                    "echo __MKT__=$(getprop ro.oppo.market.name); " +
                    "echo __MKT2__=$(getprop ro.vendor.oplus.market.name); " +
                    "echo __MKT3__=$(getprop ro.product.marketname); " +
                    "echo __MKT4__=$(getprop ro.config.marketing_name); " +
                    "echo __VER__=$(getprop ro.build.version.release); " +
                    "echo __SDK__=$(getprop ro.build.version.sdk); " +
                    "echo __LOC__=$(getprop persist.sys.locale); " +
                    "echo __LOC2__=$(getprop ro.product.locale); " +
                    "echo __BAT_BEGIN__; dumpsys battery 2>/dev/null";

                var res = await _adbService.ExecuteDeviceCommandAsync(
                    device.Serial,
                    new[] { "shell", summaryScript },
                    TimeSpan.FromSeconds(6),
                    cancellationToken).ConfigureAwait(false);

                if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StandardOutput))
                {
                    return false;
                }

                var output = res.StandardOutput;
                var batMarkerIndex = output.IndexOf("__BAT_BEGIN__", StringComparison.Ordinal);
                var propPart = batMarkerIndex >= 0 ? output.Substring(0, batMarkerIndex) : output;
                var batPart = batMarkerIndex >= 0 ? output.Substring(batMarkerIndex + "__BAT_BEGIN__".Length) : string.Empty;

                string rawModel = null;
                string marketName = null;
                string locale1 = null;
                string locale2 = null;

                var lines = propPart.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("__MFR__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__MFR__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) device.Manufacturer = val;
                    }
                    else if (line.StartsWith("__MOD__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__MOD__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) rawModel = val;
                    }
                    else if (line.StartsWith("__SERNO__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__SERNO__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val) && !string.Equals(val, "unknown", StringComparison.OrdinalIgnoreCase))
                        {
                            device.HardwareSerial = val;
                        }
                    }
                    else if (line.StartsWith("__MKT__=", StringComparison.Ordinal) ||
                             line.StartsWith("__MKT2__=", StringComparison.Ordinal) ||
                             line.StartsWith("__MKT3__=", StringComparison.Ordinal) ||
                             line.StartsWith("__MKT4__=", StringComparison.Ordinal))
                    {
                        var eq = line.IndexOf('=');
                        var val = eq >= 0 ? line.Substring(eq + 1).Trim() : string.Empty;
                        if (string.IsNullOrWhiteSpace(marketName) && !string.IsNullOrWhiteSpace(val))
                        {
                            marketName = val;
                        }
                    }
                    else if (line.StartsWith("__VER__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__VER__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) device.AndroidVersion = val;
                    }
                    else if (line.StartsWith("__SDK__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__SDK__=".Length).Trim();
                        device.ApiLevel = AdbDeviceParser.ParseApiLevel(val);
                    }
                    else if (line.StartsWith("__LOC__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__LOC__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) locale1 = val;
                    }
                    else if (line.StartsWith("__LOC2__=", StringComparison.Ordinal))
                    {
                        var val = line.Substring("__LOC2__=".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) locale2 = val;
                    }
                }

                if (!string.IsNullOrWhiteSpace(marketName))
                {
                    device.Model = !string.IsNullOrWhiteSpace(rawModel) &&
                                   marketName.IndexOf(rawModel, StringComparison.OrdinalIgnoreCase) < 0
                        ? marketName + " (" + rawModel + ")"
                        : marketName;
                }
                else if (!string.IsNullOrWhiteSpace(rawModel))
                {
                    device.Model = rawModel;
                }

                device.Locale = !string.IsNullOrWhiteSpace(locale1) ? locale1 : (locale2 ?? string.Empty);

                var battery = AdbDeviceParser.ParseBatteryLevel(batPart);
                if (battery.HasValue)
                {
                    device.BatteryPercentage = battery.Value;
                }

                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return false;
            }
        }

        public Task<ProcessExecutionResult> ConnectWirelessAsync(
            string hostAndPort,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(hostAndPort))
            {
                return Task.FromResult(new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "Enter an IP address and port (for example, 192.168.1.50:5555)."
                });
            }

            return _adbService.ExecuteHostCommandAsync(
                new[] { "connect", hostAndPort.Trim() },
                TimeSpan.FromSeconds(12),
                cancellationToken);
        }

        public Task<ProcessExecutionResult> DisconnectWirelessAsync(
            string hostAndPort,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(hostAndPort))
            {
                return Task.FromResult(new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "A specific network endpoint (host:port) is required so other devices are never disconnected."
                });
            }

            return _adbService.ExecuteHostCommandAsync(
                new[] { "disconnect", hostAndPort.Trim() },
                TimeSpan.FromSeconds(10),
                cancellationToken);
        }

        public Task<ProcessExecutionResult> PairWirelessAsync(
            string pairingHostAndPort,
            string pairingCode,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var trimmedEndpoint = (pairingHostAndPort ?? string.Empty).Trim();
            if (!AdbDeviceParser.TryParseHostAndPort(trimmedEndpoint, out _, out _))
            {
                return Task.FromResult(new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "Enter the pairing IP address and port shown on your Android device (for example, 192.168.1.50:37123)."
                });
            }

            var cleanedCode = CleanPairingCode(pairingCode);
            if (string.IsNullOrWhiteSpace(cleanedCode))
            {
                return Task.FromResult(new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "Enter the 6-digit Wi-Fi pairing code shown on your Android device."
                });
            }

            return _adbService.ExecuteHostCommandAsync(
                new[] { "pair", trimmedEndpoint, cleanedCode },
                TimeSpan.FromSeconds(20),
                cancellationToken);
        }

        public async Task<IReadOnlyList<WirelessMdnsService>> DiscoverWirelessServicesAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            try
            {
                var res = await _adbService.ExecuteHostCommandAsync(
                    new[] { "mdns", "services" },
                    TimeSpan.FromSeconds(5),
                    cancellationToken).ConfigureAwait(false);

                if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StandardOutput))
                {
                    return Array.Empty<WirelessMdnsService>();
                }

                return AdbDeviceParser.ParseMdnsServicesOutput(res.StandardOutput);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return Array.Empty<WirelessMdnsService>();
            }
        }

        private static string CleanPairingCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var chars = raw.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray();
            return new string(chars);
        }

        public Task<ProcessExecutionResult> EnableTcpIpAsync(
            string deviceSerial,
            int port = 5555,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "tcpip", port.ToString() },
                TimeSpan.FromSeconds(10),
                cancellationToken);
        }
    }
}
