using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.App.ViewModels
{
    public enum SettingsSectionTarget
    {
        None = 0,
        Adb = 1,
        Bridge = 2,
        Wireless = 3,
        Scrcpy = 4,
        Preferences = 5
    }

    public sealed class SettingsViewModel : ViewModelBase
    {
        public event EventHandler<SettingsSectionTarget> ScrollToSectionRequested;
        public SettingsSectionTarget PendingScrollTarget { get; private set; } = SettingsSectionTarget.None;

        public void RequestScrollToSection(SettingsSectionTarget target)
        {
            PendingScrollTarget = target;
            if (target != SettingsSectionTarget.None)
            {
                ScrollToSectionRequested?.Invoke(this, target);
            }
        }

        public SettingsSectionTarget ConsumePendingScrollTarget()
        {
            var t = PendingScrollTarget;
            PendingScrollTarget = SettingsSectionTarget.None;
            return t;
        }
        private readonly IAdbService _adbService;
        private readonly IScrcpyService _scrcpyService;
        private readonly IAndroidBridgeService _bridgeService;
        private readonly ISettingsService _settingsService;
        private readonly IDialogService _dialogService;
        private readonly Action<string> _statusCallback;
        private readonly Func<Task> _onAdbChangedAsync;
        private readonly Action<ScrcpyInstallationStatus> _onScrcpyStatusChanged;
        private readonly Action _onAppearanceOrPrefsChanged;
        private readonly Func<Task> _installBridgeAction;
        private readonly Func<Task> _refreshBridgeMetadataAction;
        private readonly Func<string, Task> _forgetEndpointAction;

        private string _adbPathInput = string.Empty;
        private string _adbStatusText = "Not validated";
        private bool _isAdbValid;

        private BridgeStatusInfo _bridgeStatus = new BridgeStatusInfo();
        private string _customBridgeApkPath = string.Empty;
        private bool _isBusyBridge;

        private ScrcpyInstallationStatus _scrcpyStatus = new ScrcpyInstallationStatus();
        private bool _isImportingScrcpy;
        private string _scrcpyMessage = string.Empty;

        private AppAppearanceMode _appearanceMode = AppAppearanceMode.System;
        private bool _autoDetectDevices = true;
        private int _devicePollIntervalSeconds = 4;
        private int _maxTransientRetries = 3;
        private int _logcatMaxEntries = 10000;
        private bool _logcatAutoScroll = true;
        private bool _hasOnlineDevice;

        public ObservableCollection<string> DetectedAdbPaths { get; } = new ObservableCollection<string>();
        public ObservableCollection<SavedWirelessEndpoint> SavedEndpoints { get; } = new ObservableCollection<SavedWirelessEndpoint>();

        public IReadOnlyList<AppAppearanceMode> AppearanceModes { get; } = new[]
        {
            AppAppearanceMode.System,
            AppAppearanceMode.Light,
            AppAppearanceMode.Dark
        };

        public string StorageModeDisplay
        {
            get
            {
                return (_settingsService.IsPortableMode ? "Portable Mode" : "Installed Mode") +
                       " — Settings, cache & managed tools stored in: " + _settingsService.DataDirectory;
            }
        }

        public string ManagedScrcpyFolder { get { return _scrcpyService.ManagedScrcpyDirectory; } }
        public bool HasDetectedAdbPaths { get { return DetectedAdbPaths.Count > 0; } }
        public bool HasSavedEndpoints { get { return SavedEndpoints.Count > 0; } }

        public string AdbPathInput
        {
            get { return _adbPathInput; }
            set { SetProperty(ref _adbPathInput, value); }
        }

        public string AdbStatusText
        {
            get { return _adbStatusText; }
            private set { SetProperty(ref _adbStatusText, value); }
        }

        public bool IsAdbValid
        {
            get { return _isAdbValid; }
            private set { SetProperty(ref _isAdbValid, value); }
        }

        public BridgeStatusInfo BridgeStatus
        {
            get { return _bridgeStatus; }
            private set
            {
                if (SetProperty(ref _bridgeStatus, value))
                {
                    OnPropertyChanged(nameof(BridgeStateDisplay));
                    OnPropertyChanged(nameof(BridgeVersionDisplay));
                    OnPropertyChanged(nameof(BridgeDetailMessage));
                    OnPropertyChanged(nameof(ResolvedBridgeApkText));
                    RaiseBridgeCommands();
                }
            }
        }

        public string BridgeStateDisplay { get { return BridgeStatus?.StateDisplay ?? "Bridge not installed"; } }
        public string BridgeVersionDisplay
        {
            get
            {
                if (BridgeStatus == null || !BridgeStatus.IsInstalled) return AppConstants.Unavailable;
                return "v" + BridgeStatus.CompanionVersion + " (protocol v" + BridgeStatus.ProtocolVersion + ")";
            }
        }
        public string BridgeDetailMessage { get { return BridgeStatus?.Message ?? string.Empty; } }
        public string ResolvedBridgeApkText
        {
            get
            {
                var p = _bridgeService.ResolveBridgeApkPath(CustomBridgeApkPath);
                return string.IsNullOrWhiteSpace(p) ? "Not built/located yet (run android-bridge\\build-apk.ps1 or browse)" : p;
            }
        }

        public string CustomBridgeApkPath
        {
            get { return _customBridgeApkPath; }
            set
            {
                if (SetProperty(ref _customBridgeApkPath, value))
                {
                    OnPropertyChanged(nameof(ResolvedBridgeApkText));
                    _onAppearanceOrPrefsChanged();
                }
            }
        }

        public bool IsBusyBridge
        {
            get { return _isBusyBridge; }
            set { if (SetProperty(ref _isBusyBridge, value)) RaiseBridgeCommands(); }
        }

        public bool HasOnlineDevice
        {
            get { return _hasOnlineDevice; }
            set { if (SetProperty(ref _hasOnlineDevice, value)) RaiseBridgeCommands(); }
        }

        public ScrcpyInstallationStatus ScrcpyStatus
        {
            get { return _scrcpyStatus; }
            private set
            {
                if (SetProperty(ref _scrcpyStatus, value))
                {
                    OnPropertyChanged(nameof(IsScrcpyManaged));
                    OnPropertyChanged(nameof(ScrcpyStatusSummary));
                    RemoveManagedScrcpyCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool IsScrcpyManaged
        {
            get { return ScrcpyStatus != null && ScrcpyStatus.IsInstalled && ScrcpyStatus.Mode == ScrcpyInstallMode.Managed; }
        }

        public string ScrcpyStatusSummary
        {
            get
            {
                if (ScrcpyStatus == null || !ScrcpyStatus.IsInstalled)
                {
                    return string.IsNullOrWhiteSpace(ScrcpyStatus?.ErrorMessage) ? "Not installed" : ScrcpyStatus.ErrorMessage;
                }

                var modeLabel = ScrcpyStatus.Mode == ScrcpyInstallMode.Managed ? "Managed copy" : "Existing installation";
                return ScrcpyStatus.VersionText + " (" + modeLabel + ") — " + ScrcpyStatus.ExecutablePath;
            }
        }

        public bool IsImportingScrcpy
        {
            get { return _isImportingScrcpy; }
            private set
            {
                if (SetProperty(ref _isImportingScrcpy, value))
                {
                    ImportScrcpyZipCommand.RaiseCanExecuteChanged();
                    ImportExistingScrcpyFolderCommand.RaiseCanExecuteChanged();
                    SelectExistingScrcpyCommand.RaiseCanExecuteChanged();
                    RemoveManagedScrcpyCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public string ScrcpyMessage
        {
            get { return _scrcpyMessage; }
            private set { SetProperty(ref _scrcpyMessage, value); }
        }

        public AppAppearanceMode AppearanceMode
        {
            get { return _appearanceMode; }
            set { if (SetProperty(ref _appearanceMode, value)) _onAppearanceOrPrefsChanged(); }
        }

        public bool AutoDetectDevices
        {
            get { return _autoDetectDevices; }
            set { if (SetProperty(ref _autoDetectDevices, value)) _onAppearanceOrPrefsChanged(); }
        }

        public int DevicePollIntervalSeconds
        {
            get { return _devicePollIntervalSeconds; }
            set
            {
                var clamped = Math.Max(2, Math.Min(60, value));
                if (SetProperty(ref _devicePollIntervalSeconds, clamped)) _onAppearanceOrPrefsChanged();
            }
        }

        public int MaxTransientRetries
        {
            get { return _maxTransientRetries; }
            set
            {
                var clamped = Math.Max(1, Math.Min(10, value));
                if (SetProperty(ref _maxTransientRetries, clamped)) _onAppearanceOrPrefsChanged();
            }
        }

        public int LogcatMaxEntries
        {
            get { return _logcatMaxEntries; }
            set
            {
                var clamped = Math.Max(500, Math.Min(200000, value));
                if (SetProperty(ref _logcatMaxEntries, clamped)) _onAppearanceOrPrefsChanged();
            }
        }

        public bool LogcatAutoScroll
        {
            get { return _logcatAutoScroll; }
            set { if (SetProperty(ref _logcatAutoScroll, value)) _onAppearanceOrPrefsChanged(); }
        }

        public AsyncRelayCommand BrowseAdbExeCommand { get; }
        public AsyncRelayCommand BrowsePlatformToolsFolderCommand { get; }
        public AsyncRelayCommand AutoDetectAdbCommand { get; }
        public AsyncRelayCommand ApplyAdbPathCommand { get; }
        public AsyncRelayCommand UseDetectedAdbCommand { get; }
        public AsyncRelayCommand InstallBridgeCommand { get; }
        public AsyncRelayCommand RefreshBridgeMetadataCommand { get; }
        public AsyncRelayCommand BrowseBridgeApkCommand { get; }
        public AsyncRelayCommand ImportScrcpyZipCommand { get; }
        public AsyncRelayCommand ImportExistingScrcpyFolderCommand { get; }
        public AsyncRelayCommand SelectExistingScrcpyCommand { get; }
        public AsyncRelayCommand RemoveManagedScrcpyCommand { get; }
        public AsyncRelayCommand ForgetSavedEndpointCommand { get; }
        public RelayCommand OpenPlatformToolsLinkCommand { get; }
        public RelayCommand OpenScrcpyLinkCommand { get; }

        public SettingsViewModel(
            IAdbService adbService,
            IScrcpyService scrcpyService,
            IAndroidBridgeService bridgeService,
            ISettingsService settingsService,
            IDialogService dialogService,
            Action<string> statusCallback,
            Func<Task> onAdbChangedAsync,
            Action<ScrcpyInstallationStatus> onScrcpyStatusChanged,
            Action onAppearanceOrPrefsChanged,
            Func<Task> installBridgeAction,
            Func<Task> refreshBridgeMetadataAction,
            Func<string, Task> forgetEndpointAction)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _scrcpyService = scrcpyService ?? throw new ArgumentNullException(nameof(scrcpyService));
            _bridgeService = bridgeService ?? throw new ArgumentNullException(nameof(bridgeService));
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _statusCallback = statusCallback ?? (_ => { });
            _onAdbChangedAsync = onAdbChangedAsync ?? (() => Task.CompletedTask);
            _onScrcpyStatusChanged = onScrcpyStatusChanged ?? (_ => { });
            _onAppearanceOrPrefsChanged = onAppearanceOrPrefsChanged ?? (() => { });
            _installBridgeAction = installBridgeAction ?? (() => Task.CompletedTask);
            _refreshBridgeMetadataAction = refreshBridgeMetadataAction ?? (() => Task.CompletedTask);
            _forgetEndpointAction = forgetEndpointAction ?? (_ => Task.CompletedTask);

            BrowseAdbExeCommand = new AsyncRelayCommand(BrowseAdbExeAsync);
            BrowsePlatformToolsFolderCommand = new AsyncRelayCommand(BrowsePlatformToolsFolderAsync);
            AutoDetectAdbCommand = new AsyncRelayCommand(AutoDetectAdbAsync);
            ApplyAdbPathCommand = new AsyncRelayCommand(() => ApplyAdbPathAsync(AdbPathInput));
            UseDetectedAdbCommand = new AsyncRelayCommand(p => ApplyAdbPathAsync(p as string));
            InstallBridgeCommand = new AsyncRelayCommand(() => _installBridgeAction(), () => HasOnlineDevice && !IsBusyBridge);
            RefreshBridgeMetadataCommand = new AsyncRelayCommand(() => _refreshBridgeMetadataAction(), () => HasOnlineDevice && !IsBusyBridge);
            BrowseBridgeApkCommand = new AsyncRelayCommand(BrowseBridgeApkAsync);
            ImportScrcpyZipCommand = new AsyncRelayCommand(ImportScrcpyZipAsync, () => !IsImportingScrcpy);
            ImportExistingScrcpyFolderCommand = new AsyncRelayCommand(ImportExistingScrcpyFolderAsync, () => !IsImportingScrcpy);
            SelectExistingScrcpyCommand = new AsyncRelayCommand(SelectExistingScrcpyAsync, () => !IsImportingScrcpy);
            RemoveManagedScrcpyCommand = new AsyncRelayCommand(RemoveManagedScrcpyAsync, () => IsScrcpyManaged && !IsImportingScrcpy);
            ForgetSavedEndpointCommand = new AsyncRelayCommand(p => _forgetEndpointAction(p as string));
            OpenPlatformToolsLinkCommand = new RelayCommand(() => OpenExternalUrl("https://developer.android.com/tools/releases/platform-tools"));
            OpenScrcpyLinkCommand = new RelayCommand(() => OpenExternalUrl("https://github.com/Genymobile/scrcpy/releases"));
        }

        public void LoadFromSettings(AppSettings settings)
        {
            if (settings == null) return;
            _adbPathInput = settings.AdbExecutablePath ?? string.Empty;
            _customBridgeApkPath = settings.CustomBridgeApkPath ?? string.Empty;
            _appearanceMode = settings.AppearanceMode;
            _autoDetectDevices = settings.AutoDetectDevices;
            _devicePollIntervalSeconds = settings.DevicePollIntervalSeconds;
            _maxTransientRetries = settings.MaxTransientRetries;
            _logcatMaxEntries = settings.LogcatMaxEntries;
            _logcatAutoScroll = settings.LogcatAutoScroll;

            OnPropertyChanged(nameof(AdbPathInput));
            OnPropertyChanged(nameof(CustomBridgeApkPath));
            OnPropertyChanged(nameof(ResolvedBridgeApkText));
            OnPropertyChanged(nameof(AppearanceMode));
            OnPropertyChanged(nameof(AutoDetectDevices));
            OnPropertyChanged(nameof(DevicePollIntervalSeconds));
            OnPropertyChanged(nameof(MaxTransientRetries));
            OnPropertyChanged(nameof(LogcatMaxEntries));
            OnPropertyChanged(nameof(LogcatAutoScroll));

            RefreshDetectedAdbList();
            UpdateSavedEndpoints(settings.SavedWirelessEndpoints);
        }

        public void ApplyToSettings(AppSettings settings)
        {
            if (settings == null) return;
            settings.AdbExecutablePath = AdbPathInput ?? string.Empty;
            settings.CustomBridgeApkPath = CustomBridgeApkPath ?? string.Empty;
            settings.AppearanceMode = AppearanceMode;
            settings.AutoDetectDevices = AutoDetectDevices;
            settings.DevicePollIntervalSeconds = DevicePollIntervalSeconds;
            settings.MaxTransientRetries = MaxTransientRetries;
            settings.LogcatMaxEntries = LogcatMaxEntries;
            settings.LogcatAutoScroll = LogcatAutoScroll;

            if (ScrcpyStatus != null)
            {
                settings.ScrcpyMode = ScrcpyStatus.IsInstalled ? ScrcpyStatus.Mode : ScrcpyInstallMode.None;
                settings.ScrcpyCustomPath = ScrcpyStatus.Mode == ScrcpyInstallMode.Custom
                    ? ScrcpyStatus.ExecutablePath
                    : string.Empty;
            }
        }

        public void UpdateSavedEndpoints(IEnumerable<SavedWirelessEndpoint> endpoints)
        {
            SavedEndpoints.Clear();
            if (endpoints != null)
            {
                foreach (var ep in endpoints) SavedEndpoints.Add(ep);
            }
            OnPropertyChanged(nameof(HasSavedEndpoints));
        }

        public void UpdateAdbEnvironment(AdbEnvironmentInfo env)
        {
            if (env == null) return;
            IsAdbValid = env.IsAvailable;
            AdbStatusText = env.IsAvailable ? env.VersionText + " — " + env.ExecutablePath : env.ErrorMessage;
            if (env.IsAvailable && string.IsNullOrWhiteSpace(AdbPathInput)) AdbPathInput = env.ExecutablePath;
        }

        public void UpdateBridgeStatus(BridgeStatusInfo status)
        {
            BridgeStatus = status ?? new BridgeStatusInfo();
        }

        public void UpdateScrcpyStatus(ScrcpyInstallationStatus status)
        {
            ScrcpyStatus = status ?? new ScrcpyInstallationStatus();
        }

        public void RefreshDetectedAdbList()
        {
            DetectedAdbPaths.Clear();
            foreach (var p in _adbService.DetectLocalAdbInstallations()) DetectedAdbPaths.Add(p);
            OnPropertyChanged(nameof(HasDetectedAdbPaths));
        }

        public async Task BrowseAdbExeAsync()
        {
            var file = await _dialogService.OpenFileAsync("Select ADB Executable", new[] { ".exe" });
            if (!string.IsNullOrWhiteSpace(file)) await ApplyAdbPathAsync(file);
        }

        public async Task BrowsePlatformToolsFolderAsync()
        {
            var folder = await _dialogService.SelectFolderAsync("Select Android Platform Tools Folder");
            if (!string.IsNullOrWhiteSpace(folder)) await ApplyAdbPathAsync(folder);
        }

        public async Task AutoDetectAdbAsync()
        {
            RefreshDetectedAdbList();
            if (DetectedAdbPaths.Count == 0)
            {
                IsAdbValid = false;
                AdbStatusText = "No local ADB installations were found automatically. Select the Platform Tools folder manually.";
                _statusCallback(AdbStatusText);
                return;
            }
            await ApplyAdbPathAsync(DetectedAdbPaths[0]);
        }

        public async Task ApplyAdbPathAsync(string candidatePath)
        {
            AdbPathInput = candidatePath ?? string.Empty;
            _adbService.SetConfiguredAdbPath(AdbPathInput);
            var env = await _adbService.ValidateAdbAsync(AdbPathInput);
            UpdateAdbEnvironment(env);

            if (env.IsAvailable)
            {
                AdbPathInput = env.ExecutablePath;
                _adbService.SetConfiguredAdbPath(env.ExecutablePath);
                _statusCallback("ADB configured: " + env.VersionText);
            }
            else
            {
                _statusCallback(env.ErrorMessage);
            }

            await _onAdbChangedAsync();
        }

        private async Task BrowseBridgeApkAsync()
        {
            var apk = await _dialogService.OpenFileAsync("Select Android Utility Bridge APK", new[] { ".apk" });
            if (!string.IsNullOrWhiteSpace(apk))
            {
                CustomBridgeApkPath = apk;
                _statusCallback("Selected custom Bridge APK: " + apk);
            }
        }

        private async Task ImportScrcpyZipAsync()
        {
            var zipPath = await _dialogService.OpenFileAsync("Select Official Windows scrcpy ZIP", new[] { ".zip" });
            if (string.IsNullOrWhiteSpace(zipPath)) return;

            var validation = _scrcpyService.ValidateZipArchive(zipPath);
            if (!validation.IsValid)
            {
                ScrcpyMessage = validation.ErrorMessage;
                await _dialogService.ShowErrorAsync("Invalid scrcpy Archive", validation.ErrorMessage);
                return;
            }

            IsImportingScrcpy = true;
            ScrcpyMessage = "Extracting and verifying " + Path.GetFileName(zipPath) + "...";
            _statusCallback(ScrcpyMessage);

            try
            {
                var status = await _scrcpyService.ImportFromZipAsync(zipPath);
                ScrcpyStatus = status;
                _onScrcpyStatusChanged(status);

                if (status.IsInstalled)
                {
                    ScrcpyMessage = "Imported " + status.VersionText + " into " + status.DirectoryPath;
                    _statusCallback("scrcpy imported: " + status.VersionText);
                }
                else
                {
                    ScrcpyMessage = status.ErrorMessage;
                    await _dialogService.ShowErrorAsync("scrcpy Import Failed", status.ErrorMessage);
                }
            }
            finally
            {
                IsImportingScrcpy = false;
            }
        }

        private async Task ImportExistingScrcpyFolderAsync()
        {
            var folderPath = await _dialogService.SelectFolderAsync("Select Existing scrcpy Folder (Copied Locally)");
            if (string.IsNullOrWhiteSpace(folderPath)) return;
            await CopyExistingScrcpyLocallyAsync(folderPath);
        }

        private async Task SelectExistingScrcpyAsync()
        {
            var exePath = await _dialogService.OpenFileAsync("Select Existing scrcpy.exe (Copied Locally)", new[] { ".exe" });
            if (string.IsNullOrWhiteSpace(exePath)) return;
            await CopyExistingScrcpyLocallyAsync(exePath);
        }

        private async Task CopyExistingScrcpyLocallyAsync(string exeOrFolderPath)
        {
            IsImportingScrcpy = true;
            ScrcpyMessage = "Copying scrcpy into application-managed folder and verifying...";
            _statusCallback(ScrcpyMessage);

            try
            {
                var status = await _scrcpyService.ImportFromDirectoryOrExeAsync(exeOrFolderPath);
                ScrcpyStatus = status;
                _onScrcpyStatusChanged(status);

                if (status.IsInstalled)
                {
                    ScrcpyMessage = "Copied " + status.VersionText + " locally into " + status.DirectoryPath + " (independent of the original source folder).";
                    _statusCallback("scrcpy imported locally: " + status.VersionText);
                }
                else
                {
                    ScrcpyMessage = status.ErrorMessage;
                    await _dialogService.ShowErrorAsync("Invalid scrcpy Selection", status.ErrorMessage);
                }
            }
            finally
            {
                IsImportingScrcpy = false;
            }
        }

        private async Task RemoveManagedScrcpyAsync()
        {
            var confirmed = await _dialogService.ConfirmAsync(
                "Remove Managed scrcpy Copy",
                "Delete the application-managed copy of scrcpy from:\n" + ManagedScrcpyFolder + "?",
                "Remove",
                isDestructive: true);

            if (!confirmed) return;

            try
            {
                _scrcpyService.RemoveManagedInstallation();
                var status = await _scrcpyService.GetStatusAsync(ScrcpyInstallMode.None, string.Empty);
                ScrcpyStatus = status;
                _onScrcpyStatusChanged(status);
                ScrcpyMessage = "Removed application-managed scrcpy copy.";
                _statusCallback(ScrcpyMessage);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync("Removal Failed", ex.Message);
            }
        }

        private void RaiseBridgeCommands()
        {
            InstallBridgeCommand?.RaiseCanExecuteChanged();
            RefreshBridgeMetadataCommand?.RaiseCanExecuteChanged();
        }

        private static void OpenExternalUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
