using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Core.Parsing
{
    public static class DeviceInfoParser
    {
        private static readonly Regex GetPropLineRegex = new Regex(@"^\[([^\]]+)\]:\s*\[(.*)\]$", RegexOptions.Compiled);
        private static readonly Regex GlesLineRegex = new Regex(@"GLES:\s*([^,]+),\s*([^,]+),\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResolutionRegex = new Regex(@"(\d{3,5})\s*x\s*(\d{3,5})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RefreshRateRegex = new Regex(@"(?:fps|renderFrameRate|refreshRate)\s*[=:]\s*(\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ActiveModeFpsRegex = new Regex(@"activeMode.*?fps=(\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static Dictionary<string, string> ParseGetProp(string output)
        {
            var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(output))
            {
                return props;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                var match = GetPropLineRegex.Match(line);
                if (match.Success)
                {
                    var key = match.Groups[1].Value.Trim();
                    var val = match.Groups[2].Value.Trim();
                    if (!string.IsNullOrEmpty(key))
                    {
                        props[key] = val;
                    }
                }
            }

            return props;
        }

        public static string FirstNonEmptyProp(IDictionary<string, string> props, params string[] keys)
        {
            if (props == null || keys == null)
            {
                return AppConstants.Unavailable;
            }

            foreach (var key in keys)
            {
                string val;
                if (props.TryGetValue(key, out val) && !string.IsNullOrWhiteSpace(val))
                {
                    return val.Trim();
                }
            }

            return AppConstants.Unavailable;
        }

        public static DeviceIdentityInfo ParseIdentity(IDictionary<string, string> props, string fallbackSerial)
        {
            var buildDisplay = FirstNonEmptyProp(props, "ro.build.display.id", "ro.build.description");
            var buildType = FirstNonEmptyProp(props, "ro.build.type");
            var buildTags = FirstNonEmptyProp(props, "ro.build.tags");

            var buildSummary = buildDisplay;
            if (buildSummary != AppConstants.Unavailable && buildType != AppConstants.Unavailable)
            {
                buildSummary = buildSummary + " (" + buildType + (buildTags != AppConstants.Unavailable ? "/" + buildTags : string.Empty) + ")";
            }

            var serial = FirstNonEmptyProp(props, "ro.serialno", "ro.boot.serialno");
            if (serial == AppConstants.Unavailable && !string.IsNullOrWhiteSpace(fallbackSerial))
            {
                serial = fallbackSerial;
            }

            var rawModel = FirstNonEmptyProp(props, "ro.product.model", "ro.product.vendor.model");
            var marketName = FirstNonEmptyProp(props, "ro.oppo.market.name", "ro.vendor.oplus.market.name", "ro.product.marketname", "ro.config.marketing_name");
            var displayModel = rawModel;
            if (marketName != AppConstants.Unavailable)
            {
                if (rawModel == AppConstants.Unavailable ||
                    string.Equals(marketName, rawModel, StringComparison.OrdinalIgnoreCase) ||
                    marketName.IndexOf(rawModel, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    displayModel = marketName;
                }
                else
                {
                    displayModel = marketName + " (" + rawModel + ")";
                }
            }

            return new DeviceIdentityInfo
            {
                Manufacturer = FirstNonEmptyProp(props, "ro.product.manufacturer", "ro.product.vendor.manufacturer"),
                Brand = FirstNonEmptyProp(props, "ro.product.brand", "ro.product.vendor.brand"),
                Model = displayModel,
                ProductName = FirstNonEmptyProp(props, "ro.product.name", "ro.build.product"),
                DeviceCodename = FirstNonEmptyProp(props, "ro.product.device", "ro.build.product"),
                HardwarePlatform = CombineHardwarePlatform(props),
                SerialNumber = serial,
                BuildInformation = buildSummary
            };
        }

        private static string CombineHardwarePlatform(IDictionary<string, string> props)
        {
            var hw = FirstNonEmptyProp(props, "ro.hardware");
            var board = FirstNonEmptyProp(props, "ro.board.platform");
            var soc = FirstNonEmptyProp(props, "ro.soc.model");

            var parts = new List<string>();
            if (soc != AppConstants.Unavailable) parts.Add(soc);
            if (board != AppConstants.Unavailable && !parts.Contains(board)) parts.Add(board);
            if (hw != AppConstants.Unavailable && !parts.Contains(hw)) parts.Add(hw);

            return parts.Count > 0 ? string.Join(" / ", parts) : AppConstants.Unavailable;
        }

        public static AndroidOsInfo ParseAndroidOs(IDictionary<string, string> props)
        {
            var sdkRaw = FirstNonEmptyProp(props, "ro.build.version.sdk");
            var apiLevel = AdbDeviceParser.ParseApiLevel(sdkRaw);

            var abis = FirstNonEmptyProp(props, "ro.product.cpu.abilist");
            if (abis == AppConstants.Unavailable)
            {
                var list = new List<string>();
                var abi1 = FirstNonEmptyProp(props, "ro.product.cpu.abi");
                var abi2 = FirstNonEmptyProp(props, "ro.product.cpu.abi2");
                if (abi1 != AppConstants.Unavailable) list.Add(abi1);
                if (abi2 != AppConstants.Unavailable && !list.Contains(abi2)) list.Add(abi2);
                if (list.Count > 0) abis = string.Join(", ", list);
            }
            else
            {
                abis = abis.Replace(",", ", ");
            }

            return new AndroidOsInfo
            {
                AndroidVersion = FirstNonEmptyProp(props, "ro.build.version.release", "ro.build.version.release_or_codename"),
                ApiLevel = apiLevel,
                ApiLevelText = apiLevel.HasValue ? apiLevel.Value.ToString(CultureInfo.InvariantCulture) : AppConstants.Unavailable,
                BuildId = FirstNonEmptyProp(props, "ro.build.id"),
                BuildFingerprint = FirstNonEmptyProp(props, "ro.build.fingerprint", "ro.system.build.fingerprint"),
                BuildDate = FirstNonEmptyProp(props, "ro.build.date"),
                SecurityPatchDate = FirstNonEmptyProp(props, "ro.build.version.security_patch"),
                SupportedAbis = abis
            };
        }

        public static CpuInfo ParseCpuInfo(
            string procCpuInfo,
            string unameMachine,
            string nprocOutput,
            string cpuFreqOutput,
            IDictionary<string, string> props)
        {
            var info = new CpuInfo();

            var arch = !string.IsNullOrWhiteSpace(unameMachine) ? unameMachine.Trim() : AppConstants.Unavailable;
            var abis = FirstNonEmptyProp(props, "ro.product.cpu.abilist", "ro.product.cpu.abi");
            info.Architecture = arch;
            info.SupportedInstructionArchitectures = abis != AppConstants.Unavailable ? abis.Replace(",", ", ") : AppConstants.Unavailable;

            var processorCountFromCpuInfo = 0;
            string hardwareName = null;
            string modelName = null;
            string processorField = null;

            if (!string.IsNullOrWhiteSpace(procCpuInfo))
            {
                var lines = procCpuInfo.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var colonIdx = rawLine.IndexOf(':');
                    if (colonIdx <= 0)
                    {
                        continue;
                    }

                    var key = rawLine.Substring(0, colonIdx).Trim();
                    var val = rawLine.Substring(colonIdx + 1).Trim();

                    if (string.Equals(key, "processor", StringComparison.OrdinalIgnoreCase))
                    {
                        int procIdx;
                        if (int.TryParse(val, out procIdx))
                        {
                            processorCountFromCpuInfo++;
                        }
                        else if (string.IsNullOrEmpty(processorField) && !string.IsNullOrWhiteSpace(val))
                        {
                            processorField = val;
                        }
                    }
                    else if (string.Equals(key, "Hardware", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(hardwareName))
                    {
                        hardwareName = val;
                    }
                    else if (string.Equals(key, "model name", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(modelName))
                    {
                        modelName = val;
                    }
                }
            }

            var socManufacturer = FirstNonEmptyProp(props, "ro.soc.manufacturer");
            var socModel = FirstNonEmptyProp(props, "ro.soc.model");
            var socCombined = socModel != AppConstants.Unavailable
                ? (socManufacturer != AppConstants.Unavailable ? socManufacturer + " " + socModel : socModel)
                : null;

            info.ProcessorInfo = FirstNonEmptyString(socCombined, hardwareName, modelName, processorField,
                FirstNonEmptyProp(props, "ro.board.platform")) ?? AppConstants.Unavailable;

            int parsedNproc;
            if (!string.IsNullOrWhiteSpace(nprocOutput) && int.TryParse(nprocOutput.Trim(), out parsedNproc) && parsedNproc > 0)
            {
                info.CoreCount = parsedNproc.ToString(CultureInfo.InvariantCulture);
            }
            else if (processorCountFromCpuInfo > 0)
            {
                info.CoreCount = processorCountFromCpuInfo.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                info.CoreCount = AppConstants.Unavailable;
            }

            info.FrequencyInfo = ParseCpuFrequencies(cpuFreqOutput);
            return info;
        }

        private static string ParseCpuFrequencies(string cpuFreqOutput)
        {
            if (string.IsNullOrWhiteSpace(cpuFreqOutput))
            {
                return AppConstants.Unavailable;
            }

            var freqKhzValues = new List<long>();
            var lines = cpuFreqOutput.Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in lines)
            {
                long khz;
                if (long.TryParse(token.Trim(), out khz) && khz > 10000 && khz < 20000000)
                {
                    freqKhzValues.Add(khz);
                }
            }

            if (freqKhzValues.Count == 0)
            {
                return AppConstants.Unavailable;
            }

            var distinctSorted = freqKhzValues.Distinct().OrderBy(v => v).ToList();
            if (distinctSorted.Count == 1)
            {
                return FormatFrequency(distinctSorted[0]);
            }

            var min = distinctSorted.First();
            var max = distinctSorted.Last();
            return FormatFrequency(min) + " – " + FormatFrequency(max) + " (max across " + freqKhzValues.Count + " cores)";
        }

        private static string FormatFrequency(long khz)
        {
            if (khz >= 1000000)
            {
                return (khz / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + " GHz";
            }

            return (khz / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " MHz";
        }

        public static GpuInfo ParseGpuInfo(string surfaceFlingerOutput, IDictionary<string, string> props)
        {
            var gpu = new GpuInfo();

            if (!string.IsNullOrWhiteSpace(surfaceFlingerOutput))
            {
                var lines = surfaceFlingerOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var match = GlesLineRegex.Match(rawLine.Trim());
                    if (match.Success)
                    {
                        gpu.Vendor = CleanOrUnavailable(match.Groups[1].Value);
                        gpu.Renderer = CleanOrUnavailable(match.Groups[2].Value);
                        gpu.OpenGlEsVersion = CleanOrUnavailable(match.Groups[3].Value);
                        break;
                    }
                }
            }

            if (gpu.OpenGlEsVersion == AppConstants.Unavailable)
            {
                var glProp = FirstNonEmptyProp(props, "ro.opengles.version");
                int glInt;
                if (glProp != AppConstants.Unavailable && int.TryParse(glProp, out glInt) && glInt > 0)
                {
                    var major = (glInt >> 16) & 0xFFFF;
                    var minor = glInt & 0xFFFF;
                    gpu.OpenGlEsVersion = string.Format(CultureInfo.InvariantCulture, "OpenGL ES {0}.{1}", major, minor);
                }
            }

            var extraParts = new List<string>();
            var egl = FirstNonEmptyProp(props, "ro.hardware.egl");
            var vulkan = FirstNonEmptyProp(props, "ro.hardware.vulkan");
            var hwuiRenderer = FirstNonEmptyProp(props, "debug.hwui.renderer", "ro.hwui.renderer");
            if (egl != AppConstants.Unavailable) extraParts.Add("EGL: " + egl);
            if (vulkan != AppConstants.Unavailable) extraParts.Add("Vulkan: " + vulkan);
            if (hwuiRenderer != AppConstants.Unavailable) extraParts.Add("HWUI: " + hwuiRenderer);
            if (extraParts.Count > 0)
            {
                gpu.AdditionalGraphicsInfo = string.Join(", ", extraParts);
            }

            return gpu;
        }

        public static MemoryInfo ParseMemoryInfo(string procMemInfo)
        {
            var info = new MemoryInfo();
            if (string.IsNullOrWhiteSpace(procMemInfo))
            {
                return info;
            }

            var valuesKb = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var lines = procMemInfo.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var colonIdx = rawLine.IndexOf(':');
                if (colonIdx <= 0)
                {
                    continue;
                }

                var key = rawLine.Substring(0, colonIdx).Trim();
                var rest = rawLine.Substring(colonIdx + 1).Trim();
                var tokens = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                long kb;
                if (tokens.Length > 0 && long.TryParse(tokens[0], out kb))
                {
                    valuesKb[key] = kb;
                }
            }

            long memTotalKb;
            if (valuesKb.TryGetValue("MemTotal", out memTotalKb) && memTotalKb > 0)
            {
                info.TotalRamBytes = memTotalKb * 1024L;
                info.TotalRamDisplay = ByteSizeFormatter.FormatBytes(info.TotalRamBytes.Value);

                long memAvailKb;
                if (!valuesKb.TryGetValue("MemAvailable", out memAvailKb))
                {
                    long free = 0, buffers = 0, cached = 0;
                    valuesKb.TryGetValue("MemFree", out free);
                    valuesKb.TryGetValue("Buffers", out buffers);
                    valuesKb.TryGetValue("Cached", out cached);
                    memAvailKb = free + buffers + cached;
                }

                if (memAvailKb >= 0 && memAvailKb <= memTotalKb)
                {
                    info.AvailableRamBytes = memAvailKb * 1024L;
                    info.UsedRamBytes = (memTotalKb - memAvailKb) * 1024L;
                    info.UsagePercent = Math.Round((double)(memTotalKb - memAvailKb) / memTotalKb * 100.0, 1);
                    info.AvailableRamDisplay = ByteSizeFormatter.FormatBytes(info.AvailableRamBytes.Value);
                    info.MemoryUsageDisplay = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} / {1} ({2:0.0}%)",
                        ByteSizeFormatter.FormatBytes(info.UsedRamBytes.Value),
                        info.TotalRamDisplay,
                        info.UsagePercent.Value);
                }
            }

            long swapTotalKb;
            if (valuesKb.TryGetValue("SwapTotal", out swapTotalKb))
            {
                if (swapTotalKb == 0)
                {
                    info.SwapTotalBytes = 0;
                    info.SwapDisplay = "None (0 B)";
                }
                else
                {
                    long swapFreeKb = 0;
                    valuesKb.TryGetValue("SwapFree", out swapFreeKb);
                    var swapUsedKb = Math.Max(0L, swapTotalKb - swapFreeKb);
                    info.SwapTotalBytes = swapTotalKb * 1024L;
                    info.SwapFreeBytes = swapFreeKb * 1024L;
                    info.SwapUsedBytes = swapUsedKb * 1024L;
                    var swapPct = swapTotalKb > 0 ? (double)swapUsedKb / swapTotalKb * 100.0 : 0.0;
                    info.SwapDisplay = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} used / {1} total ({2:0.0}%)",
                        ByteSizeFormatter.FormatBytes(info.SwapUsedBytes.Value),
                        ByteSizeFormatter.FormatBytes(info.SwapTotalBytes.Value),
                        swapPct);
                }
            }

            return info;
        }

        public static List<StorageVolumeInfo> ParseStorageInfo(string dfKOutput)
        {
            var volumes = new List<StorageVolumeInfo>();
            if (string.IsNullOrWhiteSpace(dfKOutput))
            {
                return volumes;
            }

            var lines = dfKOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string pendingFilesystem = null;
            var seenMountPoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) ||
                    line.StartsWith("Filesystem", StringComparison.OrdinalIgnoreCase))
                {
                    pendingFilesystem = null;
                    continue;
                }

                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                // Handle wrapped df lines where filesystem name is alone on line 1
                if (parts.Length == 1)
                {
                    pendingFilesystem = parts[0];
                    continue;
                }

                string fs;
                int numStartIndex;
                if (pendingFilesystem != null && parts.Length >= 5 && IsLong(parts[0]))
                {
                    fs = pendingFilesystem;
                    numStartIndex = 0;
                    pendingFilesystem = null;
                }
                else
                {
                    pendingFilesystem = null;
                    if (parts.Length < 6)
                    {
                        continue;
                    }

                    fs = parts[0];
                    numStartIndex = 1;
                }

                long totalKb, usedKb, availKb;
                if (!long.TryParse(parts[numStartIndex], out totalKb) ||
                    !long.TryParse(parts[numStartIndex + 1], out usedKb) ||
                    !long.TryParse(parts[numStartIndex + 2], out availKb))
                {
                    continue;
                }

                var mountPoint = string.Join(" ", parts.Skip(numStartIndex + 4));
                if (string.IsNullOrWhiteSpace(mountPoint) || totalKb <= 0)
                {
                    continue;
                }

                if (!IsRelevantStorageVolume(fs, mountPoint))
                {
                    continue;
                }

                if (!seenMountPoints.Add(mountPoint))
                {
                    continue;
                }

                var totalBytes = totalKb * 1024L;
                var usedBytes = usedKb * 1024L;
                var freeBytes = availKb * 1024L;
                var pct = totalBytes > 0 ? Math.Min(100.0, Math.Max(0.0, (double)usedBytes / totalBytes * 100.0)) : 0.0;

                var vol = new StorageVolumeInfo
                {
                    Filesystem = fs,
                    MountPoint = mountPoint,
                    Label = GetFriendlyMountLabel(mountPoint),
                    TotalBytes = totalBytes,
                    UsedBytes = usedBytes,
                    FreeBytes = freeBytes,
                    UsagePercent = Math.Round(pct, 1),
                    TotalDisplay = ByteSizeFormatter.FormatBytes(totalBytes),
                    UsedDisplay = ByteSizeFormatter.FormatBytes(usedBytes),
                    FreeDisplay = ByteSizeFormatter.FormatBytes(freeBytes),
                    UsageSummary = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} used of {1} ({2} free, {3:0.0}%)",
                        ByteSizeFormatter.FormatBytes(usedBytes),
                        ByteSizeFormatter.FormatBytes(totalBytes),
                        ByteSizeFormatter.FormatBytes(freeBytes),
                        pct)
                };

                volumes.Add(vol);
            }

            // Sort user storage volumes first
            return volumes
                .OrderBy(v => GetMountPriority(v.MountPoint))
                .ThenByDescending(v => v.TotalBytes)
                .ToList();
        }

        private static bool IsLong(string value)
        {
            long ignored;
            return long.TryParse(value, out ignored);
        }

        private static bool IsRelevantStorageVolume(string fs, string mountPoint)
        {
            if (fs.StartsWith("tmpfs", StringComparison.OrdinalIgnoreCase) ||
                fs.StartsWith("none", StringComparison.OrdinalIgnoreCase) ||
                fs.StartsWith("devtmpfs", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/apex/", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/dev", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/proc", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/sys", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/mnt/runtime", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/mnt/pass_through", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/mnt/installer", StringComparison.OrdinalIgnoreCase) ||
                mountPoint.StartsWith("/mnt/androidwritable", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return mountPoint == "/data" ||
                   mountPoint == "/sdcard" ||
                   mountPoint == "/system" ||
                   mountPoint == "/" ||
                   mountPoint == "/vendor" ||
                   mountPoint == "/product" ||
                   mountPoint.StartsWith("/storage/", StringComparison.OrdinalIgnoreCase) ||
                   mountPoint.StartsWith("/mnt/media_rw/", StringComparison.OrdinalIgnoreCase);
        }

        private static int GetMountPriority(string mountPoint)
        {
            if (mountPoint.StartsWith("/storage/emulated", StringComparison.OrdinalIgnoreCase) || mountPoint == "/sdcard") return 0;
            if (mountPoint == "/data") return 1;
            if (mountPoint.StartsWith("/storage/", StringComparison.OrdinalIgnoreCase) || mountPoint.StartsWith("/mnt/media_rw/", StringComparison.OrdinalIgnoreCase)) return 2;
            if (mountPoint == "/" || mountPoint == "/system") return 3;
            return 4;
        }

        private static string GetFriendlyMountLabel(string mountPoint)
        {
            if (mountPoint == "/data") return "Internal User Data";
            if (mountPoint.StartsWith("/storage/emulated", StringComparison.OrdinalIgnoreCase) || mountPoint == "/sdcard") return "Internal Shared Storage";
            if (mountPoint == "/" || mountPoint == "/system") return "System Partition";
            if (mountPoint == "/vendor") return "Vendor Partition";
            if (mountPoint == "/product") return "Product Partition";
            if (mountPoint.StartsWith("/storage/", StringComparison.OrdinalIgnoreCase)) return "External Storage (" + mountPoint.Substring("/storage/".Length) + ")";
            return mountPoint;
        }

        public static DisplayInfo ParseDisplayInfo(
            string wmSizeOutput,
            string wmDensityOutput,
            string dumpsysDisplayOutput,
            IDictionary<string, string> props)
        {
            var info = new DisplayInfo();

            if (!string.IsNullOrWhiteSpace(wmSizeOutput))
            {
                string physical = null;
                string overrideSize = null;
                var lines = wmSizeOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var m = ResolutionRegex.Match(rawLine);
                    if (!m.Success) continue;
                    int w = 0, h = 0;
                    var hasNums = int.TryParse(m.Groups[1].Value, out w) && int.TryParse(m.Groups[2].Value, out h);
                    var formatted = m.Groups[1].Value + " x " + m.Groups[2].Value + " px";
                    if (rawLine.IndexOf("Override", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        overrideSize = formatted;
                        if (hasNums) { info.OverrideWidth = w; info.OverrideHeight = h; }
                    }
                    else
                    {
                        physical = formatted;
                        if (hasNums) { info.PhysicalWidth = w; info.PhysicalHeight = h; }
                    }
                }

                if (!string.IsNullOrEmpty(physical) && !string.IsNullOrEmpty(overrideSize))
                {
                    info.ScreenResolution = overrideSize + " (Physical: " + physical + ")";
                }
                else if (!string.IsNullOrEmpty(physical))
                {
                    info.ScreenResolution = physical;
                }
                else if (!string.IsNullOrEmpty(overrideSize))
                {
                    info.ScreenResolution = overrideSize;
                }
            }

            if (!string.IsNullOrWhiteSpace(wmDensityOutput))
            {
                string physical = null;
                string overrideDpi = null;
                var lines = wmDensityOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var m = Regex.Match(rawLine, @"(\d{2,4})");
                    if (!m.Success) continue;
                    int d;
                    var hasNum = int.TryParse(m.Groups[1].Value, out d);
                    var formatted = m.Groups[1].Value + " dpi";
                    if (rawLine.IndexOf("Override", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        overrideDpi = formatted;
                        if (hasNum) info.OverrideDensity = d;
                    }
                    else
                    {
                        physical = formatted;
                        if (hasNum) info.PhysicalDensity = d;
                    }
                }

                if (!string.IsNullOrEmpty(physical) && !string.IsNullOrEmpty(overrideDpi))
                {
                    info.DisplayDensity = overrideDpi + " (Physical: " + physical + ")";
                }
                else if (!string.IsNullOrEmpty(physical))
                {
                    info.DisplayDensity = physical;
                }
                else if (!string.IsNullOrEmpty(overrideDpi))
                {
                    info.DisplayDensity = overrideDpi;
                }
            }

            if (info.DisplayDensity == AppConstants.Unavailable)
            {
                var lcdDensity = FirstNonEmptyProp(props, "ro.sf.lcd_density", "persist.sys.sf.lcd_density");
                if (lcdDensity != AppConstants.Unavailable)
                {
                    info.DisplayDensity = lcdDensity + " dpi";
                }
            }

            if (!string.IsNullOrWhiteSpace(dumpsysDisplayOutput))
            {
                var fpsMatch = ActiveModeFpsRegex.Match(dumpsysDisplayOutput);
                if (!fpsMatch.Success)
                {
                    fpsMatch = RefreshRateRegex.Match(dumpsysDisplayOutput);
                }

                if (fpsMatch.Success)
                {
                    double fps;
                    if (double.TryParse(fpsMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out fps) &&
                        fps >= 15 && fps <= 360)
                    {
                        info.RefreshRate = Math.Round(fps, 1).ToString("0.#", CultureInfo.InvariantCulture) + " Hz";
                    }
                }
            }

            return info;
        }

        public static BatteryInfo ParseBatteryInfo(string dumpsysBatteryOutput)
        {
            var info = new BatteryInfo();
            if (string.IsNullOrWhiteSpace(dumpsysBatteryOutput))
            {
                return info;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lines = dumpsysBatteryOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var colonIdx = rawLine.IndexOf(':');
                if (colonIdx <= 0)
                {
                    continue;
                }

                var key = rawLine.Substring(0, colonIdx).Trim();
                var val = rawLine.Substring(colonIdx + 1).Trim();
                if (!string.IsNullOrEmpty(key) && !map.ContainsKey(key))
                {
                    map[key] = val;
                }
            }

            string levelStr;
            int level;
            if (map.TryGetValue("level", out levelStr) && int.TryParse(levelStr, out level) && level >= 0 && level <= 100)
            {
                info.LevelPercent = level;
                info.LevelDisplay = level.ToString(CultureInfo.InvariantCulture) + "%";
            }

            string statusStr;
            int statusCode;
            if (map.TryGetValue("status", out statusStr) && int.TryParse(statusStr, out statusCode))
            {
                info.ChargingState = MapBatteryStatus(statusCode);
            }

            var sources = new List<string>();
            if (IsTrueFlag(map, "AC powered")) sources.Add("AC");
            if (IsTrueFlag(map, "USB powered")) sources.Add("USB");
            if (IsTrueFlag(map, "Wireless powered")) sources.Add("Wireless");
            if (IsTrueFlag(map, "Dock powered")) sources.Add("Dock");
            info.PowerSource = sources.Count > 0 ? string.Join(", ", sources) : "Battery";

            string tempStr;
            int tempTenths;
            if (map.TryGetValue("temperature", out tempStr) && int.TryParse(tempStr, out tempTenths) && tempTenths > -500 && tempTenths < 1500)
            {
                var celsius = tempTenths / 10.0;
                info.Temperature = celsius.ToString("0.0", CultureInfo.InvariantCulture) + " °C";
            }

            string voltStr;
            int rawVoltage;
            if (map.TryGetValue("voltage", out voltStr) && int.TryParse(voltStr, out rawVoltage) && rawVoltage > 0)
            {
                if (rawVoltage > 100000)
                {
                    var volts = rawVoltage / 1000000.0;
                    info.Voltage = string.Format(CultureInfo.InvariantCulture, "{0:0.00} V ({1} µV)", volts, rawVoltage);
                }
                else if (rawVoltage >= 100)
                {
                    var volts = rawVoltage / 1000.0;
                    info.Voltage = string.Format(CultureInfo.InvariantCulture, "{0:0.00} V ({1} mV)", volts, rawVoltage);
                }
                else
                {
                    // Some set-top boxes / drivers report battery voltage directly in Volts (e.g. 4)
                    info.Voltage = string.Format(CultureInfo.InvariantCulture, "{0:0.00} V", (double)rawVoltage);
                }
            }

            string healthStr;
            int healthCode;
            if (map.TryGetValue("health", out healthStr) && int.TryParse(healthStr, out healthCode))
            {
                info.Health = MapBatteryHealth(healthCode);
            }

            string tech;
            if (map.TryGetValue("technology", out tech) && !string.IsNullOrWhiteSpace(tech))
            {
                info.Technology = tech;
            }

            return info;
        }

        private static bool IsTrueFlag(IDictionary<string, string> map, string key)
        {
            string val;
            return map.TryGetValue(key, out val) && string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string MapBatteryStatus(int code)
        {
            switch (code)
            {
                case 2: return "Charging";
                case 3: return "Discharging";
                case 4: return "Not charging";
                case 5: return "Full";
                default: return AppConstants.Unavailable;
            }
        }

        private static string MapBatteryHealth(int code)
        {
            switch (code)
            {
                case 2: return "Good";
                case 3: return "Overheat";
                case 4: return "Dead";
                case 5: return "Over voltage";
                case 6: return "Unspecified failure";
                case 7: return "Cold";
                default: return AppConstants.Unavailable;
            }
        }

        private static string CleanOrUnavailable(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? AppConstants.Unavailable : value.Trim();
        }

        private static string FirstNonEmptyString(params string[] values)
        {
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v) && !string.Equals(v, AppConstants.Unavailable, StringComparison.OrdinalIgnoreCase))
                {
                    return v.Trim();
                }
            }

            return null;
        }
    }
}
