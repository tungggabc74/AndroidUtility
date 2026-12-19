using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AndroidUtility.Core.Models
{
    public enum ScrcpyInstallMode
    {
        None = 0,
        Managed = 1,
        Custom = 2
    }

    public sealed class ScrcpyCapabilities
    {
        public string VersionText { get; set; } = AppConstants.Unavailable;
        public Version ParsedVersion { get; set; }
        public HashSet<string> SupportedFlags { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool SupportsFlag(string flag)
        {
            if (SupportedFlags == null || SupportedFlags.Count == 0)
            {
                return false;
            }

            return SupportedFlags.Contains(flag);
        }

        public bool SupportsWindowTitle { get { return SupportsFlag("--window-title"); } }
        public bool SupportsMaxSize { get { return SupportsFlag("--max-size"); } }
        public bool SupportsMaxFps { get { return SupportsFlag("--max-fps"); } }
        public bool SupportsNoAudio { get { return SupportsFlag("--no-audio"); } }
        public bool SupportsAudioSource { get { return SupportsFlag("--audio-source"); } }
        public bool SupportsRecord { get { return SupportsFlag("--record"); } }
        public bool SupportsNoWindow { get { return SupportsFlag("--no-window"); } }
        public bool SupportsNoDisplay { get { return SupportsFlag("--no-display"); } }
        public bool SupportsDisplayOrientation { get { return SupportsFlag("--display-orientation"); } }
        public bool SupportsCaptureOrientation { get { return SupportsFlag("--capture-orientation"); } }
        public bool SupportsOrientation { get { return SupportsFlag("--orientation"); } }
        public bool SupportsRotation { get { return SupportsFlag("--rotation"); } }
        public bool SupportsDisplayId { get { return SupportsFlag("--display-id"); } }
        public bool SupportsLegacyDisplay { get { return SupportsFlag("--display"); } }
        public bool SupportsStayAwake { get { return SupportsFlag("--stay-awake"); } }
        public bool SupportsTurnScreenOff { get { return SupportsFlag("--turn-screen-off"); } }
        public bool SupportsAlwaysOnTop { get { return SupportsFlag("--always-on-top"); } }
        public bool SupportsFullscreen { get { return SupportsFlag("--fullscreen"); } }
        public bool SupportsWindowBorderless { get { return SupportsFlag("--window-borderless"); } }
        public bool SupportsNoControl { get { return SupportsFlag("--no-control"); } }
    }

    public sealed class ScrcpyInstallationStatus
    {
        public bool IsInstalled { get; set; }
        public ScrcpyInstallMode Mode { get; set; }
        public string ExecutablePath { get; set; } = string.Empty;
        public string DirectoryPath { get; set; } = string.Empty;
        public string VersionText { get; set; } = AppConstants.Unavailable;
        public ScrcpyCapabilities Capabilities { get; set; } = new ScrcpyCapabilities();
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public sealed class ScrcpyArchiveValidationResult
    {
        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public string RootPrefix { get; set; } = string.Empty;
        public string ExecutableEntryName { get; set; } = string.Empty;
        public string ServerEntryName { get; set; } = string.Empty;
        public int EntryCount { get; set; }
        public long TotalUncompressedBytes { get; set; }
    }

    [DataContract]
    public sealed class ScrcpyLaunchOptions
    {
        [DataMember] public string WindowTitle { get; set; } = string.Empty;
        [DataMember] public int? MaxResolution { get; set; }
        [DataMember] public int? MaxFps { get; set; }
        [DataMember] public string Orientation { get; set; } = "Default"; // Default, 0, 90, 180, 270
        [DataMember] public bool EnableAudio { get; set; } = true;
        [DataMember] public string RecordingPath { get; set; } = string.Empty;
        [DataMember] public bool NoWindowWhenRecording { get; set; }
        [DataMember] public bool StayAwake { get; set; } = true;
        [DataMember] public bool TurnScreenOff { get; set; }
        [DataMember] public bool AlwaysOnTop { get; set; }
        [DataMember] public bool Fullscreen { get; set; }
        [DataMember] public bool Borderless { get; set; }
        [DataMember] public bool ReadOnly { get; set; }
        [DataMember] public string DisplayId { get; set; } = string.Empty;

        public ScrcpyLaunchOptions Clone()
        {
            return new ScrcpyLaunchOptions
            {
                WindowTitle = WindowTitle,
                MaxResolution = MaxResolution,
                MaxFps = MaxFps,
                Orientation = Orientation,
                EnableAudio = EnableAudio,
                RecordingPath = RecordingPath,
                NoWindowWhenRecording = NoWindowWhenRecording,
                StayAwake = StayAwake,
                TurnScreenOff = TurnScreenOff,
                AlwaysOnTop = AlwaysOnTop,
                Fullscreen = Fullscreen,
                Borderless = Borderless,
                ReadOnly = ReadOnly,
                DisplayId = DisplayId
            };
        }
    }

    public sealed class ScrcpyCommandBuildResult
    {
        public List<string> Arguments { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public string DisplayCommand { get; set; } = string.Empty;
    }
}
