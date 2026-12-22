using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface ISettingsService
    {
        string DataDirectory { get; }
        string SettingsFilePath { get; }
        string ManagedToolsDirectory { get; }
        string CacheDirectory { get; }
        string BackupsDirectory { get; }
        bool IsPortableMode { get; }

        AppSettings Load();
        void Save(AppSettings settings);
    }
}
