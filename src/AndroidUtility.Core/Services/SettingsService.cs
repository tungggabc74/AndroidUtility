using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Services
{
    public sealed class SettingsService : ISettingsService
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public string DataDirectory { get; }
        public string SettingsFilePath { get; }
        public string ManagedToolsDirectory { get; }
        public string CacheDirectory { get; }
        public string BackupsDirectory { get; }
        public bool IsPortableMode { get; }

        public SettingsService()
            : this(DetectDataDirectory(AppContext.BaseDirectory, out var isPortable), isPortable)
        {
        }

        public SettingsService(string customDataDirectory, bool isPortableMode = false)
        {
            if (string.IsNullOrWhiteSpace(customDataDirectory))
            {
                throw new ArgumentException("Data directory cannot be empty.", nameof(customDataDirectory));
            }

            DataDirectory = customDataDirectory;
            IsPortableMode = isPortableMode;
            SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
            ManagedToolsDirectory = Path.Combine(DataDirectory, "tools");
            CacheDirectory = Path.Combine(DataDirectory, "cache");
            BackupsDirectory = Path.Combine(DataDirectory, "backups");
        }

        public static string DetectDataDirectory(string baseDir, out bool isPortable)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(baseDir))
                {
                    var normalizedBase = Path.GetFullPath(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

                    // 1. Classic layout: portable.mode alongside executable
                    var localMarker = Path.Combine(normalizedBase, AppConstants.PortableMarkerFileName);
                    if (File.Exists(localMarker))
                    {
                        isPortable = true;
                        return Path.Combine(normalizedBase, "Data");
                    }

                    // 2. Clean portable layout: launcher at root (with portable.mode & Data\) and app payload inside .\bin\
                    var parentDir = Path.GetDirectoryName(normalizedBase);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        var parentMarker = Path.Combine(parentDir, AppConstants.PortableMarkerFileName);
                        if (File.Exists(parentMarker))
                        {
                            isPortable = true;
                            return Path.Combine(parentDir, "Data");
                        }
                    }
                }
            }
            catch
            {
                // Fall back to LocalAppData
            }

            isPortable = false;
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "AndroidUtility");
        }

        public AppSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                {
                    var fresh = new AppSettings();
                    fresh.EnsureDefaults();
                    return fresh;
                }

                var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    var fresh = new AppSettings();
                    fresh.EnsureDefaults();
                    return fresh;
                }

                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                loaded.EnsureDefaults();
                return loaded;
            }
            catch
            {
                var fallback = new AppSettings();
                fallback.EnsureDefaults();
                return fallback;
            }
        }

        public void Save(AppSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            settings.EnsureDefaults();
            Directory.CreateDirectory(DataDirectory);

            var tempFile = SettingsFilePath + ".tmp";
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tempFile, json, new UTF8Encoding(false));

            File.Move(tempFile, SettingsFilePath, overwrite: true);
        }
    }
}
