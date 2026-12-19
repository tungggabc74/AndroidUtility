using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AndroidUtility.Core.Models
{
    public enum BridgeState
    {
        NotInstalled = 0,
        Installed = 1,
        Ready = 2,
        Incompatible = 3,
        Unavailable = 4
    }

    public sealed class BridgeStatusInfo
    {
        public BridgeState State { get; set; } = BridgeState.NotInstalled;
        public int ProtocolVersion { get; set; }
        public string CompanionVersion { get; set; } = AppConstants.Unavailable;
        public int CompanionVersionCode { get; set; }
        public int AndroidApi { get; set; }
        public string Locale { get; set; } = string.Empty;
        public int UserId { get; set; }
        public bool HasQueryAllPackages { get; set; }
        public string Message { get; set; } = string.Empty;
        public string ApkSourcePath { get; set; } = string.Empty;

        public bool IsInstalled
        {
            get
            {
                return State == BridgeState.Installed ||
                       State == BridgeState.Ready ||
                       State == BridgeState.Incompatible;
            }
        }

        public bool IsReady { get { return State == BridgeState.Ready; } }

        public string StateDisplay
        {
            get
            {
                switch (State)
                {
                    case BridgeState.Ready: return "Bridge ready";
                    case BridgeState.Installed: return "Bridge installed";
                    case BridgeState.Incompatible: return "Bridge incompatible";
                    case BridgeState.Unavailable: return "Bridge unavailable";
                    default: return "Bridge not installed";
                }
            }
        }
    }

    // Protocol v1 JSON Wire DTOs
    public sealed class BridgeStatusResponseDto
    {
        [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; }
        [JsonPropertyName("companionVersion")] public string CompanionVersion { get; set; } = string.Empty;
        [JsonPropertyName("companionVersionCode")] public int CompanionVersionCode { get; set; }
        [JsonPropertyName("androidApi")] public int AndroidApi { get; set; }
        [JsonPropertyName("locale")] public string Locale { get; set; } = string.Empty;
        [JsonPropertyName("userId")] public int UserId { get; set; }
        [JsonPropertyName("hasQueryAllPackages")] public bool HasQueryAllPackages { get; set; }
        [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
        [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
    }

    public sealed class BridgePackagesResponseDto
    {
        [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; }
        [JsonPropertyName("companionVersion")] public string CompanionVersion { get; set; } = string.Empty;
        [JsonPropertyName("locale")] public string Locale { get; set; } = string.Empty;
        [JsonPropertyName("userId")] public int UserId { get; set; }
        [JsonPropertyName("partial")] public bool Partial { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
        [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = new List<string>();
        [JsonPropertyName("packages")] public List<BridgePackageItemDto> Packages { get; set; } = new List<BridgePackageItemDto>();
    }

    public sealed class BridgePackageItemDto
    {
        [JsonPropertyName("packageName")] public string PackageName { get; set; } = string.Empty;
        [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
        [JsonPropertyName("hasLabel")] public bool HasLabel { get; set; }
        [JsonPropertyName("versionName")] public string VersionName { get; set; } = string.Empty;
        [JsonPropertyName("versionCode")] public long VersionCode { get; set; }
        [JsonPropertyName("isSystem")] public bool IsSystem { get; set; }
        [JsonPropertyName("isEnabled")] public bool IsEnabled { get; set; } = true;
        [JsonPropertyName("firstInstallTime")] public long FirstInstallTimeMs { get; set; }
        [JsonPropertyName("lastUpdateTime")] public long LastUpdateTimeMs { get; set; }
        [JsonPropertyName("sourceDir")] public string SourceDir { get; set; } = string.Empty;
        [JsonPropertyName("splitSourceDirs")] public List<string> SplitSourceDirs { get; set; } = new List<string>();
        [JsonPropertyName("targetSdk")] public int TargetSdk { get; set; }
        [JsonPropertyName("minSdk")] public int MinSdk { get; set; }
        [JsonPropertyName("installerPackage")] public string InstallerPackage { get; set; } = string.Empty;
        [JsonPropertyName("launchers")] public List<BridgeLauncherDto> Launchers { get; set; } = new List<BridgeLauncherDto>();
    }

    public sealed class BridgeLauncherDto
    {
        [JsonPropertyName("component")] public string Component { get; set; } = string.Empty;
        [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    }

    public sealed class BridgeIconsResponseDto
    {
        [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; }
        [JsonPropertyName("partial")] public bool Partial { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
        [JsonPropertyName("icons")] public Dictionary<string, string> Icons { get; set; } = new Dictionary<string, string>();
    }

    public sealed class BridgeMetadataFetchResult
    {
        public bool Success { get; set; }
        public bool IsPartial { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public string Locale { get; set; } = string.Empty;
        public int UserId { get; set; }
        public List<InstalledApplication> Applications { get; set; } = new List<InstalledApplication>();
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
