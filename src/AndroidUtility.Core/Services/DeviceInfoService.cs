using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    public sealed class DeviceInfoService : IDeviceInfoService
    {
        private readonly IAdbService _adbService;

        public DeviceInfoService(IAdbService adbService)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
        }

        public async Task<DeviceFullInfo> GetDeviceInfoAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new ArgumentException("Device serial is required.", nameof(deviceSerial));
            }

            var timeout = TimeSpan.FromSeconds(15);

            var propsTask = RunShellSafeAsync(deviceSerial, "getprop", timeout, cancellationToken);
            var cpuTask = RunShellSafeAsync(
                deviceSerial,
                "echo __UNAME__=$(uname -m 2>/dev/null); " +
                "echo __NPROC__=$(nproc 2>/dev/null); " +
                "echo __FREQ_BEGIN__; cat /sys/devices/system/cpu/cpu*/cpufreq/cpuinfo_max_freq 2>/dev/null; " +
                "echo __CPUINFO_BEGIN__; cat /proc/cpuinfo 2>/dev/null",
                timeout,
                cancellationToken);
            var gpuTask = RunShellSafeAsync(deviceSerial, "dumpsys SurfaceFlinger 2>/dev/null", timeout, cancellationToken);
            var memTask = RunShellSafeAsync(deviceSerial, "cat /proc/meminfo 2>/dev/null", timeout, cancellationToken);
            var storageTask = RunShellSafeAsync(deviceSerial, "df -k 2>/dev/null", timeout, cancellationToken);
            var displayTask = RunShellSafeAsync(
                deviceSerial,
                "echo __WMSIZE_BEGIN__; wm size 2>/dev/null; " +
                "echo __WMDENSITY_BEGIN__; wm density 2>/dev/null; " +
                "echo __DISPLAY_BEGIN__; dumpsys display 2>/dev/null",
                timeout,
                cancellationToken);
            var batteryTask = RunShellSafeAsync(deviceSerial, "dumpsys battery 2>/dev/null", timeout, cancellationToken);

            await Task.WhenAll(propsTask, cpuTask, gpuTask, memTask, storageTask, displayTask, batteryTask)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            var propsResult = propsTask.Result;
            if (propsResult.StartFailed || (propsResult.ExitCode != 0 && string.IsNullOrWhiteSpace(propsResult.StandardOutput)))
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(propsResult.CombinedError)
                        ? "Failed to communicate with device " + deviceSerial + "."
                        : propsResult.CombinedError);
            }

            var props = DeviceInfoParser.ParseGetProp(propsResult.StandardOutput);

            SplitCpuSection(cpuTask.Result.StandardOutput, out var unameArch, out var nprocOut, out var freqOut, out var cpuInfoOut);
            SplitDisplaySection(displayTask.Result.StandardOutput, out var wmSizeOut, out var wmDensityOut, out var dumpsysDisplayOut);

            return new DeviceFullInfo
            {
                TargetSerial = deviceSerial,
                CollectedAt = DateTime.Now,
                Device = DeviceInfoParser.ParseIdentity(props, deviceSerial),
                Android = DeviceInfoParser.ParseAndroidOs(props),
                Cpu = DeviceInfoParser.ParseCpuInfo(cpuInfoOut, unameArch, nprocOut, freqOut, props),
                Gpu = DeviceInfoParser.ParseGpuInfo(gpuTask.Result.StandardOutput, props),
                Memory = DeviceInfoParser.ParseMemoryInfo(memTask.Result.StandardOutput),
                StorageVolumes = DeviceInfoParser.ParseStorageInfo(storageTask.Result.StandardOutput),
                Display = DeviceInfoParser.ParseDisplayInfo(wmSizeOut, wmDensityOut, dumpsysDisplayOut, props),
                Battery = DeviceInfoParser.ParseBatteryInfo(batteryTask.Result.StandardOutput)
            };
        }

        private Task<ProcessExecutionResult> RunShellSafeAsync(
            string serial,
            string shellCommand,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            return _adbService.ExecuteDeviceCommandAsync(
                serial,
                new[] { "shell", shellCommand },
                timeout,
                cancellationToken);
        }

        private static void SplitCpuSection(
            string raw,
            out string unameArch,
            out string nprocOut,
            out string freqOut,
            out string cpuInfoOut)
        {
            unameArch = string.Empty;
            nprocOut = string.Empty;
            freqOut = string.Empty;
            cpuInfoOut = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var freqIdx = raw.IndexOf("__FREQ_BEGIN__", StringComparison.Ordinal);
            var cpuIdx = raw.IndexOf("__CPUINFO_BEGIN__", StringComparison.Ordinal);

            var header = freqIdx >= 0 ? raw.Substring(0, freqIdx) : raw;
            foreach (var line in header.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("__UNAME__=", StringComparison.Ordinal))
                {
                    unameArch = trimmed.Substring("__UNAME__=".Length).Trim();
                }
                else if (trimmed.StartsWith("__NPROC__=", StringComparison.Ordinal))
                {
                    nprocOut = trimmed.Substring("__NPROC__=".Length).Trim();
                }
            }

            if (freqIdx >= 0)
            {
                var start = freqIdx + "__FREQ_BEGIN__".Length;
                freqOut = cpuIdx > start ? raw.Substring(start, cpuIdx - start) : raw.Substring(start);
            }

            if (cpuIdx >= 0)
            {
                cpuInfoOut = raw.Substring(cpuIdx + "__CPUINFO_BEGIN__".Length);
            }
        }

        private static void SplitDisplaySection(
            string raw,
            out string wmSizeOut,
            out string wmDensityOut,
            out string dumpsysDisplayOut)
        {
            wmSizeOut = string.Empty;
            wmDensityOut = string.Empty;
            dumpsysDisplayOut = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var sizeIdx = raw.IndexOf("__WMSIZE_BEGIN__", StringComparison.Ordinal);
            var densityIdx = raw.IndexOf("__WMDENSITY_BEGIN__", StringComparison.Ordinal);
            var dispIdx = raw.IndexOf("__DISPLAY_BEGIN__", StringComparison.Ordinal);

            if (sizeIdx >= 0)
            {
                var start = sizeIdx + "__WMSIZE_BEGIN__".Length;
                wmSizeOut = densityIdx > start ? raw.Substring(start, densityIdx - start) : raw.Substring(start);
            }

            if (densityIdx >= 0)
            {
                var start = densityIdx + "__WMDENSITY_BEGIN__".Length;
                dumpsysDisplayOut = dispIdx > start ? raw.Substring(dispIdx + "__DISPLAY_BEGIN__".Length) : string.Empty;
                wmDensityOut = dispIdx > start ? raw.Substring(start, dispIdx - start) : raw.Substring(start);
            }
        }
    }
}
