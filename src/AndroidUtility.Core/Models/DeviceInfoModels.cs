using System;
using System.Collections.Generic;
using System.Text;

namespace AndroidUtility.Core.Models
{
    public sealed class DeviceIdentityInfo
    {
        public string DeviceName { get; set; } = AppConstants.Unavailable;
        public string Manufacturer { get; set; } = AppConstants.Unavailable;
        public string Brand { get; set; } = AppConstants.Unavailable;
        public string Model { get; set; } = AppConstants.Unavailable;
        public string ProductName { get; set; } = AppConstants.Unavailable;
        public string DeviceCodename { get; set; } = AppConstants.Unavailable;
        public string HardwarePlatform { get; set; } = AppConstants.Unavailable;
        public string SerialNumber { get; set; } = AppConstants.Unavailable;
        public string BuildInformation { get; set; } = AppConstants.Unavailable;
    }

    public sealed class AndroidOsInfo
    {
        public string AndroidVersion { get; set; } = AppConstants.Unavailable;
        public string ApiLevelText { get; set; } = AppConstants.Unavailable;
        public int? ApiLevel { get; set; }
        public string BuildId { get; set; } = AppConstants.Unavailable;
        public string BuildFingerprint { get; set; } = AppConstants.Unavailable;
        public string BuildDate { get; set; } = AppConstants.Unavailable;
        public string SecurityPatchDate { get; set; } = AppConstants.Unavailable;
        public string SupportedAbis { get; set; } = AppConstants.Unavailable;
    }

    public sealed class CpuInfo
    {
        public string Architecture { get; set; } = AppConstants.Unavailable;
        public string ProcessorInfo { get; set; } = AppConstants.Unavailable;
        public string CoreCount { get; set; } = AppConstants.Unavailable;
        public string FrequencyInfo { get; set; } = AppConstants.Unavailable;
        public string SupportedInstructionArchitectures { get; set; } = AppConstants.Unavailable;
    }

    public sealed class GpuInfo
    {
        public string Vendor { get; set; } = AppConstants.Unavailable;
        public string Renderer { get; set; } = AppConstants.Unavailable;
        public string OpenGlEsVersion { get; set; } = AppConstants.Unavailable;
        public string AdditionalGraphicsInfo { get; set; } = AppConstants.Unavailable;
    }

    public sealed class MemoryInfo
    {
        public long? TotalRamBytes { get; set; }
        public long? AvailableRamBytes { get; set; }
        public long? UsedRamBytes { get; set; }
        public double? UsagePercent { get; set; }
        public long? SwapTotalBytes { get; set; }
        public long? SwapFreeBytes { get; set; }
        public long? SwapUsedBytes { get; set; }

        public string TotalRamDisplay { get; set; } = AppConstants.Unavailable;
        public string AvailableRamDisplay { get; set; } = AppConstants.Unavailable;
        public string MemoryUsageDisplay { get; set; } = AppConstants.Unavailable;
        public string SwapDisplay { get; set; } = AppConstants.Unavailable;
    }

    public sealed class StorageVolumeInfo
    {
        public string MountPoint { get; set; } = AppConstants.Unavailable;
        public string Filesystem { get; set; } = AppConstants.Unavailable;
        public string Label { get; set; } = AppConstants.Unavailable;
        public long TotalBytes { get; set; }
        public long UsedBytes { get; set; }
        public long FreeBytes { get; set; }
        public double UsagePercent { get; set; }

        public string TotalDisplay { get; set; } = AppConstants.Unavailable;
        public string UsedDisplay { get; set; } = AppConstants.Unavailable;
        public string FreeDisplay { get; set; } = AppConstants.Unavailable;
        public string UsageSummary { get; set; } = AppConstants.Unavailable;
    }

    public sealed class DisplayInfo
    {
        public string ScreenResolution { get; set; } = AppConstants.Unavailable;
        public string DisplayDensity { get; set; } = AppConstants.Unavailable;
        public string RefreshRate { get; set; } = AppConstants.Unavailable;

        public int? PhysicalWidth { get; set; }
        public int? PhysicalHeight { get; set; }
        public int? OverrideWidth { get; set; }
        public int? OverrideHeight { get; set; }
        public int? PhysicalDensity { get; set; }
        public int? OverrideDensity { get; set; }

        public int? EffectiveWidth { get { return OverrideWidth ?? PhysicalWidth; } }
        public int? EffectiveHeight { get { return OverrideHeight ?? PhysicalHeight; } }
        public int? EffectiveDensity { get { return OverrideDensity ?? PhysicalDensity; } }
        public bool HasResolutionOverride { get { return OverrideWidth.HasValue && OverrideHeight.HasValue; } }
        public bool HasDensityOverride { get { return OverrideDensity.HasValue; } }
    }

    public sealed class BatteryInfo
    {
        public int? LevelPercent { get; set; }
        public string LevelDisplay { get; set; } = AppConstants.Unavailable;
        public string ChargingState { get; set; } = AppConstants.Unavailable;
        public string PowerSource { get; set; } = AppConstants.Unavailable;
        public string Temperature { get; set; } = AppConstants.Unavailable;
        public string Voltage { get; set; } = AppConstants.Unavailable;
        public string Health { get; set; } = AppConstants.Unavailable;
        public string Technology { get; set; } = AppConstants.Unavailable;
    }

    public sealed class DeviceFullInfo
    {
        public string TargetSerial { get; set; } = string.Empty;
        public DateTime CollectedAt { get; set; }
        public DeviceIdentityInfo Device { get; set; } = new DeviceIdentityInfo();
        public AndroidOsInfo Android { get; set; } = new AndroidOsInfo();
        public CpuInfo Cpu { get; set; } = new CpuInfo();
        public GpuInfo Gpu { get; set; } = new GpuInfo();
        public MemoryInfo Memory { get; set; } = new MemoryInfo();
        public List<StorageVolumeInfo> StorageVolumes { get; set; } = new List<StorageVolumeInfo>();
        public DisplayInfo Display { get; set; } = new DisplayInfo();
        public BatteryInfo Battery { get; set; } = new BatteryInfo();

        public string ToFormattedReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Android Utility Device Report ===");
            sb.AppendLine("Collected: " + CollectedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Target Serial: " + TargetSerial);
            sb.AppendLine();

            sb.AppendLine("[Device]");
            sb.AppendLine("  Manufacturer: " + Device.Manufacturer);
            sb.AppendLine("  Brand: " + Device.Brand);
            sb.AppendLine("  Model: " + Device.Model);
            sb.AppendLine("  Product Name: " + Device.ProductName);
            sb.AppendLine("  Device Codename: " + Device.DeviceCodename);
            sb.AppendLine("  Hardware Platform: " + Device.HardwarePlatform);
            sb.AppendLine("  Serial Number: " + Device.SerialNumber);
            sb.AppendLine("  Build Information: " + Device.BuildInformation);
            sb.AppendLine();

            sb.AppendLine("[Android]");
            sb.AppendLine("  Android Version: " + Android.AndroidVersion);
            sb.AppendLine("  API Level: " + Android.ApiLevelText);
            sb.AppendLine("  Build ID: " + Android.BuildId);
            sb.AppendLine("  Build Fingerprint: " + Android.BuildFingerprint);
            sb.AppendLine("  Build Date: " + Android.BuildDate);
            sb.AppendLine("  Security Patch Date: " + Android.SecurityPatchDate);
            sb.AppendLine("  Supported ABIs: " + Android.SupportedAbis);
            sb.AppendLine();

            sb.AppendLine("[CPU]");
            sb.AppendLine("  Architecture: " + Cpu.Architecture);
            sb.AppendLine("  Processor Info: " + Cpu.ProcessorInfo);
            sb.AppendLine("  Core Count: " + Cpu.CoreCount);
            sb.AppendLine("  CPU Frequencies: " + Cpu.FrequencyInfo);
            sb.AppendLine("  Supported Instruction Architectures: " + Cpu.SupportedInstructionArchitectures);
            sb.AppendLine();

            sb.AppendLine("[GPU]");
            sb.AppendLine("  Vendor: " + Gpu.Vendor);
            sb.AppendLine("  Renderer: " + Gpu.Renderer);
            sb.AppendLine("  OpenGL ES Version: " + Gpu.OpenGlEsVersion);
            sb.AppendLine("  Additional Graphics Info: " + Gpu.AdditionalGraphicsInfo);
            sb.AppendLine();

            sb.AppendLine("[Memory]");
            sb.AppendLine("  Total RAM: " + Memory.TotalRamDisplay);
            sb.AppendLine("  Available RAM: " + Memory.AvailableRamDisplay);
            sb.AppendLine("  Memory Usage: " + Memory.MemoryUsageDisplay);
            sb.AppendLine("  Swap: " + Memory.SwapDisplay);
            sb.AppendLine();

            sb.AppendLine("[Storage]");
            if (StorageVolumes == null || StorageVolumes.Count == 0)
            {
                sb.AppendLine("  " + AppConstants.Unavailable);
            }
            else
            {
                foreach (var vol in StorageVolumes)
                {
                    sb.AppendLine("  " + vol.Label + " (" + vol.MountPoint + "): Total " + vol.TotalDisplay +
                                  ", Used " + vol.UsedDisplay + ", Free " + vol.FreeDisplay +
                                  " (" + vol.UsagePercent.ToString("0.0") + "%)");
                }
            }
            sb.AppendLine();

            sb.AppendLine("[Display]");
            sb.AppendLine("  Screen Resolution: " + Display.ScreenResolution);
            sb.AppendLine("  Display Density: " + Display.DisplayDensity);
            sb.AppendLine("  Refresh Rate: " + Display.RefreshRate);
            sb.AppendLine();

            sb.AppendLine("[Battery]");
            sb.AppendLine("  Level: " + Battery.LevelDisplay);
            sb.AppendLine("  Charging State: " + Battery.ChargingState);
            sb.AppendLine("  Power Source: " + Battery.PowerSource);
            sb.AppendLine("  Temperature: " + Battery.Temperature);
            sb.AppendLine("  Voltage: " + Battery.Voltage);
            sb.AppendLine("  Health: " + Battery.Health);
            sb.AppendLine("  Technology: " + Battery.Technology);

            return sb.ToString();
        }
    }
}
