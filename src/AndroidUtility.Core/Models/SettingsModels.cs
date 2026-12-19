using System.Collections.Generic;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Models
{
    public enum AppAppearanceMode
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    public sealed class AppSettings
    {
        public string AdbExecutablePath { get; set; } = string.Empty;

        public ScrcpyInstallMode ScrcpyMode { get; set; } = ScrcpyInstallMode.None;
        public string ScrcpyCustomPath { get; set; } = string.Empty;
        public ScrcpyLaunchOptions ScrcpyOptions { get; set; } = new ScrcpyLaunchOptions();

        public AppAppearanceMode AppearanceMode { get; set; } = AppAppearanceMode.System;

        public double WindowWidth { get; set; } = 1360;
        public double WindowHeight { get; set; } = 860;
        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public bool IsWindowMaximized { get; set; }

        public int LogcatMaxEntries { get; set; } = 10000;
        public bool LogcatAutoScroll { get; set; } = true;
        public LogcatLevel LogcatDefaultMinLevel { get; set; } = LogcatLevel.Verbose;

        public bool AutoDetectDevices { get; set; } = true;
        public int DevicePollIntervalSeconds { get; set; } = 4;
        public int MaxTransientRetries { get; set; } = 3;

        public List<SavedWirelessEndpoint> SavedWirelessEndpoints { get; set; } = new List<SavedWirelessEndpoint>();

        public string CustomBridgeApkPath { get; set; } = string.Empty;

        public void EnsureDefaults()
        {
            if (ScrcpyOptions == null)
            {
                ScrcpyOptions = new ScrcpyLaunchOptions();
            }

            if (SavedWirelessEndpoints == null)
            {
                SavedWirelessEndpoints = new List<SavedWirelessEndpoint>();
            }

            if (WindowWidth < 900)
            {
                WindowWidth = 1360;
            }

            if (WindowHeight < 600)
            {
                WindowHeight = 860;
            }

            if (LogcatMaxEntries < 500 || LogcatMaxEntries > 200000)
            {
                LogcatMaxEntries = 10000;
            }

            if (DevicePollIntervalSeconds < 2 || DevicePollIntervalSeconds > 60)
            {
                DevicePollIntervalSeconds = 4;
            }

            if (MaxTransientRetries < 1 || MaxTransientRetries > 10)
            {
                MaxTransientRetries = 3;
            }
        }
    }
}
