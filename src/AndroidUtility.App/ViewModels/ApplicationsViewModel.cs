using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.App.ViewModels
{
    public sealed class ApplicationItemViewModel : ViewModelBase
    {
        public InstalledApplication Model { get; }

        public ApplicationItemViewModel(InstalledApplication model)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
        }

        public string PackageName { get { return Model.PackageName; } }
        public string ApplicationName { get { return Model.ApplicationName; } }
        public string VersionName { get { return Model.VersionName; } }
        public string VersionCode { get { return Model.VersionCode; } }
        public string AppTypeDisplay { get { return Model.AppTypeDisplay; } }
        public string EnabledStateDisplay { get { return Model.EnabledStateDisplay; } }
        public string InstallLocation { get { return Model.InstallLocation; } }
        public string ApkPath { get { return Model.ApkPath; } }
        public string LabelSourceDisplay { get { return Model.LabelSourceDisplay; } }
        public string MetadataAvailabilityDisplay { get { return Model.MetadataAvailabilityDisplay; } }
        public string TargetSdk { get { return Model.TargetSdk; } }
        public string MinSdk { get { return Model.MinSdk; } }
        public string FirstInstallTime { get { return Model.FirstInstallTime; } }
        public string LastUpdateTime { get { return Model.LastUpdateTime; } }
        public string InstallerPackageName { get { return Model.InstallerPackageName; } }
        public string LaunchableActivity { get { return Model.LaunchableActivity; } }
        public string LauncherLabel { get { return Model.LauncherLabel; } }
        public bool HasDistinctLauncherLabel { get { return Model.HasDistinctLauncherLabel; } }
        public bool IsSystemApp { get { return Model.IsSystemApp; } }
        public bool IsEnabled { get { return Model.IsEnabled; } }
        public bool IsSplitApk { get { return Model.IsSplitApk; } }
        public string SplitInfoText { get { return Model.IsSplitApk ? Model.SplitApkPaths.Count + " split APK(s)" : "Single APK"; } }

        public byte[] IconBytes
        {
            get { return Model.IconBytes; }
            set
            {
                if (!ReferenceEquals(Model.IconBytes, value))
                {
                    Model.IconBytes = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasIcon));
                }
            }
        }

        public bool HasIcon { get { return Model.IconBytes != null && Model.IconBytes.Length > 0; } }

        public void NotifyMetadataRefreshed()
        {
            OnPropertyChanged(nameof(ApplicationName));
            OnPropertyChanged(nameof(VersionName));
            OnPropertyChanged(nameof(VersionCode));
            OnPropertyChanged(nameof(LabelSourceDisplay));
            OnPropertyChanged(nameof(MetadataAvailabilityDisplay));
            OnPropertyChanged(nameof(LaunchableActivity));
            OnPropertyChanged(nameof(LauncherLabel));
            OnPropertyChanged(nameof(HasDistinctLauncherLabel));
            OnPropertyChanged(nameof(TargetSdk));
            OnPropertyChanged(nameof(MinSdk));
            OnPropertyChanged(nameof(FirstInstallTime));
            OnPropertyChanged(nameof(LastUpdateTime));
            OnPropertyChanged(nameof(InstallerPackageName));
            OnPropertyChanged(nameof(IconBytes));
            OnPropertyChanged(nameof(HasIcon));
        }
    }

    public sealed class ApplicationsViewModel : ViewModelBase
    {
        private readonly IAppManagementService _appService;
        private readonly IAppBackupService _backupService;
        private readonly IAndroidBridgeService _bridgeService;
        private readonly DeviceSessionManager _sessionManager;
        private readonly IDialogService _dialogService;
        private readonly Action<string> _statusCallback;
        private readonly Action _openSettingsCallback;
        private readonly Func<string> _getCustomBridgeApkPath;

        private readonly List<ApplicationItemViewModel> _allItems = new List<ApplicationItemViewModel>();
        private readonly List<ApplicationItemViewModel> _multiSelectedItems = new List<ApplicationItemViewModel>();
        private CancellationTokenSource _detailCts;
        private CancellationTokenSource _iconBatchCts;

        private AndroidDevice _activeDevice;
        private ApplicationItemViewModel _selectedApplication;
        private BridgeStatusInfo _bridgeStatus = new BridgeStatusInfo();
        private string _searchQuery = string.Empty;
        private string _selectedTypeFilter = "All";
        private string _selectedSortBy = "Name (A-Z)";
        private bool _isLoading;
        private bool _isBusyOperation;
        private bool _isLoadingDetails;
        private bool _isMultiSelectMode;
        private int _deviceBackupCount;
        private string _operationMessage = string.Empty;
        private bool _operationFailed;
        private bool _allowDowngrade;
        private bool _grantPermissions;

        public ObservableCollection<ApplicationItemViewModel> FilteredApplications { get; } = new ObservableCollection<ApplicationItemViewModel>();

        public IReadOnlyList<string> TypeFilters { get; } = new[] { "All", "User Apps", "System Apps", "Enabled", "Disabled" };
        public IReadOnlyList<string> SortOptions { get; } = new[] { "Name (A-Z)", "Package ID", "Type", "State" };

        public AndroidDevice ActiveDevice
        {
            get { return _activeDevice; }
            private set
            {
                if (SetProperty(ref _activeDevice, value))
                {
                    OnPropertyChanged(nameof(IsDeviceOnline));
                    RaiseCommands();
                }
            }
        }

        public bool IsDeviceOnline { get { return ActiveDevice != null && ActiveDevice.IsOnline; } }

        public BridgeStatusInfo BridgeStatus
        {
            get { return _bridgeStatus; }
            private set
            {
                if (SetProperty(ref _bridgeStatus, value))
                {
                    OnPropertyChanged(nameof(ShowBridgeBanner));
                    OnPropertyChanged(nameof(BridgeBannerMessage));
                    OnPropertyChanged(nameof(CanInstallBridgeFromBanner));
                    RaiseCommands();
                }
            }
        }

        public bool ShowBridgeBanner
        {
            get { return IsDeviceOnline && !IsLoading && BridgeStatus != null && !BridgeStatus.IsReady; }
        }

        public bool CanInstallBridgeFromBanner
        {
            get { return IsDeviceOnline && BridgeStatus != null && !BridgeStatus.IsReady && !IsBusyOperation; }
        }

        public string BridgeBannerMessage
        {
            get
            {
                if (BridgeStatus == null) return string.Empty;
                if (BridgeStatus.State == BridgeState.NotInstalled)
                {
                    return "Showing exact package identifiers because the optional Android Metadata Bridge is not installed on this device. Install the bridge for localized app names and native icons.";
                }

                return BridgeStatus.Message;
            }
        }

        public ApplicationItemViewModel SelectedApplication
        {
            get { return _selectedApplication; }
            set
            {
                if (SetProperty(ref _selectedApplication, value))
                {
                    OnPropertyChanged(nameof(HasSelectedApplication));
                    OnPropertyChanged(nameof(ToggleEnableDisableLabel));
                    OnPropertyChanged(nameof(UninstallButtonLabel));
                    RaiseCommands();
                    _ = LoadSelectedAppDetailsAsync(value);
                }
            }
        }

        public bool HasSelectedApplication { get { return SelectedApplication != null; } }

        public string ToggleEnableDisableLabel
        {
            get { return SelectedApplication != null && !SelectedApplication.IsEnabled ? "Enable" : "Disable"; }
        }

        public string UninstallButtonLabel
        {
            get { return SelectedApplication != null && SelectedApplication.IsSystemApp ? "Force Uninstall" : "Uninstall"; }
        }

        public bool IsMultiSelectMode
        {
            get { return _isMultiSelectMode; }
            set
            {
                if (SetProperty(ref _isMultiSelectMode, value))
                {
                    if (!value)
                    {
                        _multiSelectedItems.Clear();
                    }
                    OnPropertyChanged(nameof(MultiSelectedCount));
                    OnPropertyChanged(nameof(MultiSelectionSummary));
                    OnPropertyChanged(nameof(HasMultiSelection));
                    RaiseCommands();
                }
            }
        }

        public int MultiSelectedCount { get { return _multiSelectedItems.Count; } }
        public bool HasMultiSelection { get { return _multiSelectedItems.Count > 0; } }
        public string MultiSelectionSummary { get { return _multiSelectedItems.Count + " app(s) selected"; } }

        public int DeviceBackupCount
        {
            get { return _deviceBackupCount; }
            private set
            {
                if (SetProperty(ref _deviceBackupCount, value))
                {
                    OnPropertyChanged(nameof(BackupsButtonLabel));
                }
            }
        }

        public string BackupsButtonLabel
        {
            get { return DeviceBackupCount > 0 ? "Backups (" + DeviceBackupCount + ")" : "Backups & Restore"; }
        }

        public void SetMultiSelectedApplications(IEnumerable<ApplicationItemViewModel> items)
        {
            _multiSelectedItems.Clear();
            if (items != null)
            {
                foreach (var it in items)
                {
                    if (it != null) _multiSelectedItems.Add(it);
                }
            }
            OnPropertyChanged(nameof(MultiSelectedCount));
            OnPropertyChanged(nameof(MultiSelectionSummary));
            OnPropertyChanged(nameof(HasMultiSelection));
            RaiseCommands();
        }

        public string SearchQuery
        {
            get { return _searchQuery; }
            set
            {
                if (SetProperty(ref _searchQuery, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public string SelectedTypeFilter
        {
            get { return _selectedTypeFilter; }
            set
            {
                if (SetProperty(ref _selectedTypeFilter, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public string SelectedSortBy
        {
            get { return _selectedSortBy; }
            set
            {
                if (SetProperty(ref _selectedSortBy, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public bool IsLoading
        {
            get { return _isLoading; }
            private set { if (SetProperty(ref _isLoading, value)) RaiseCommands(); }
        }

        public bool IsBusyOperation
        {
            get { return _isBusyOperation; }
            private set { if (SetProperty(ref _isBusyOperation, value)) RaiseCommands(); }
        }

        public bool IsLoadingDetails
        {
            get { return _isLoadingDetails; }
            private set { SetProperty(ref _isLoadingDetails, value); }
        }

        public string OperationMessage
        {
            get { return _operationMessage; }
            private set
            {
                if (SetProperty(ref _operationMessage, value))
                {
                    OnPropertyChanged(nameof(HasOperationMessage));
                }
            }
        }

        public bool HasOperationMessage { get { return !string.IsNullOrWhiteSpace(OperationMessage); } }

        public bool OperationFailed
        {
            get { return _operationFailed; }
            private set { SetProperty(ref _operationFailed, value); }
        }

        public bool AllowDowngrade
        {
            get { return _allowDowngrade; }
            set { SetProperty(ref _allowDowngrade, value); }
        }

        public bool GrantPermissions
        {
            get { return _grantPermissions; }
            set { SetProperty(ref _grantPermissions, value); }
        }

        public bool ShowEmptyFilterState
        {
            get { return IsDeviceOnline && !IsLoading && _allItems.Count > 0 && FilteredApplications.Count == 0; }
        }

        public string CountSummary
        {
            get { return string.Format("Showing {0} of {1} packages", FilteredApplications.Count, _allItems.Count); }
        }

        public AsyncRelayCommand RefreshCommand { get; }
        public AsyncRelayCommand ForceRefreshMetadataCommand { get; }
        public AsyncRelayCommand InstallBridgeCommand { get; }
        public AsyncRelayCommand InstallApkCommand { get; }
        public AsyncRelayCommand InstallSplitApksCommand { get; }
        public AsyncRelayCommand UpdateSelectedAppCommand { get; }
        public AsyncRelayCommand UninstallCommand { get; }
        public AsyncRelayCommand ToggleDisableEnableCommand { get; }
        public AsyncRelayCommand BackupSelectedCommand { get; }
        public AsyncRelayCommand OpenBackupsCommand { get; }
        public AsyncRelayCommand BatchBackupCommand { get; }
        public AsyncRelayCommand BatchDisableCommand { get; }
        public AsyncRelayCommand BatchEnableCommand { get; }
        public AsyncRelayCommand BatchUninstallCommand { get; }
        public AsyncRelayCommand LaunchCommand { get; }
        public AsyncRelayCommand ForceStopCommand { get; }
        public AsyncRelayCommand ClearDataCommand { get; }
        public RelayCommand CopyPackageNameCommand { get; }
        public RelayCommand CopyPackageInfoCommand { get; }
        public RelayCommand OpenBridgeSettingsCommand { get; }

        public ApplicationsViewModel(
            IAppManagementService appService,
            IAppBackupService backupService,
            IAndroidBridgeService bridgeService,
            DeviceSessionManager sessionManager,
            IDialogService dialogService,
            Action<string> statusCallback,
            Action openSettingsCallback,
            Func<string> getCustomBridgeApkPath)
        {
            _appService = appService ?? throw new ArgumentNullException(nameof(appService));
            _backupService = backupService;
            _bridgeService = bridgeService;
            _sessionManager = sessionManager ?? throw new ArgumentNullException(nameof(sessionManager));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _statusCallback = statusCallback ?? (_ => { });
            _openSettingsCallback = openSettingsCallback ?? (() => { });
            _getCustomBridgeApkPath = getCustomBridgeApkPath ?? (() => string.Empty);

            RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(false), () => IsDeviceOnline && !IsLoading && !IsBusyOperation);
            ForceRefreshMetadataCommand = new AsyncRelayCommand(() => RefreshAsync(true), () => IsDeviceOnline && !IsLoading && !IsBusyOperation);
            InstallBridgeCommand = new AsyncRelayCommand(InstallBridgeAsync, () => IsDeviceOnline && !IsBusyOperation);
            InstallApkCommand = new AsyncRelayCommand(InstallSingleOrBundleAsync, () => IsDeviceOnline && !IsBusyOperation);
            InstallSplitApksCommand = new AsyncRelayCommand(InstallSplitApksAsync, () => IsDeviceOnline && !IsBusyOperation);
            UpdateSelectedAppCommand = new AsyncRelayCommand(UpdateSelectedAppAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            UninstallCommand = new AsyncRelayCommand(UninstallSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            ToggleDisableEnableCommand = new AsyncRelayCommand(ToggleDisableEnableSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            BackupSelectedCommand = new AsyncRelayCommand(BackupSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && _backupService != null && !IsBusyOperation);
            OpenBackupsCommand = new AsyncRelayCommand(OpenDeviceBackupsAsync, () => IsDeviceOnline && _backupService != null && !IsBusyOperation);
            BatchBackupCommand = new AsyncRelayCommand(BatchBackupSelectedAsync, () => IsDeviceOnline && HasMultiSelection && _backupService != null && !IsBusyOperation);
            BatchDisableCommand = new AsyncRelayCommand(BatchDisableSelectedAsync, () => IsDeviceOnline && HasMultiSelection && !IsBusyOperation);
            BatchEnableCommand = new AsyncRelayCommand(BatchEnableSelectedAsync, () => IsDeviceOnline && HasMultiSelection && !IsBusyOperation);
            BatchUninstallCommand = new AsyncRelayCommand(BatchUninstallSelectedAsync, () => IsDeviceOnline && HasMultiSelection && !IsBusyOperation);
            LaunchCommand = new AsyncRelayCommand(LaunchSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            ForceStopCommand = new AsyncRelayCommand(ForceStopSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            ClearDataCommand = new AsyncRelayCommand(ClearDataSelectedAsync, () => IsDeviceOnline && HasSelectedApplication && !IsBusyOperation);
            CopyPackageNameCommand = new RelayCommand(CopyPackageName, () => HasSelectedApplication);
            CopyPackageInfoCommand = new RelayCommand(CopyPackageInfo, () => HasSelectedApplication);
            OpenBridgeSettingsCommand = new RelayCommand(() => _openSettingsCallback());
        }

        public void ClearForSessionChange(AndroidDevice newDevice)
        {
            CancelDetailsAndIcons();
            ActiveDevice = newDevice;
            _allItems.Clear();
            _multiSelectedItems.Clear();
            FilteredApplications.Clear();
            SelectedApplication = null;
            IsMultiSelectMode = false;
            BridgeStatus = new BridgeStatusInfo();
            OperationMessage = string.Empty;
            OperationFailed = false;
            IsLoading = false;
            IsBusyOperation = false;
            RefreshDeviceBackupCount();
            OnPropertyChanged(nameof(CountSummary));
            OnPropertyChanged(nameof(ShowEmptyFilterState));
            OnPropertyChanged(nameof(ShowBridgeBanner));
        }

        public void UpdateDeviceMetadata(AndroidDevice updatedDevice)
        {
            ActiveDevice = updatedDevice;
            RefreshDeviceBackupCount();
        }

        private void RefreshDeviceBackupCount()
        {
            if (_backupService == null || ActiveDevice == null || !ActiveDevice.IsOnline)
            {
                DeviceBackupCount = 0;
                return;
            }

            try
            {
                DeviceBackupCount = _backupService.GetBackupsForDevice(ActiveDevice.StableDeviceId).Count;
            }
            catch
            {
                DeviceBackupCount = 0;
            }
        }

        public async Task RefreshAsync(bool forceRefreshMetadata = false)
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline)
            {
                return;
            }

            CancelDetailsAndIcons();

            var targetSerial = session.Serial;
            var generation = session.Generation;
            var previouslySelectedPkg = SelectedApplication?.PackageName;

            IsLoading = true;
            OperationFailed = false;
            _statusCallback(forceRefreshMetadata
                ? "Refreshing application metadata for " + targetSerial + "..."
                : "Loading installed applications for " + targetSerial + "...");

            try
            {
                var loadResult = await _appService.LoadApplicationsAsync(
                    targetSerial,
                    forceRefreshMetadata,
                    0,
                    session.Device.Locale,
                    session.CancellationToken);

                if (!_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    return;
                }

                BridgeStatus = loadResult.BridgeStatus ?? new BridgeStatusInfo();
                _allItems.Clear();
                foreach (var app in loadResult.Applications)
                {
                    _allItems.Add(new ApplicationItemViewModel(app));
                }

                ApplyFilterAndSort();

                if (!string.IsNullOrEmpty(previouslySelectedPkg))
                {
                    SelectedApplication = FilteredApplications.FirstOrDefault(a =>
                        string.Equals(a.PackageName, previouslySelectedPkg, StringComparison.OrdinalIgnoreCase));
                }

                var labelInfo = BridgeStatus.IsReady
                    ? (loadResult.UsedCache ? "using cached Android Bridge metadata" : "resolved via Android Bridge")
                    : "using ADB package identifiers";

                _statusCallback("Loaded " + _allItems.Count + " applications (" + labelInfo + ").");

                if (!string.IsNullOrWhiteSpace(loadResult.WarningMessage))
                {
                    OperationMessage = loadResult.WarningMessage;
                    OperationFailed = false;
                }

                // Progressively load missing icons in bounded batches when bridge is ready
                if (BridgeStatus.IsReady)
                {
                    _ = LoadMissingIconsProgressivelyAsync(targetSerial, generation, session.CancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    OperationFailed = true;
                    OperationMessage = ex.Message;
                    _statusCallback("Failed to load applications: " + ex.Message);
                }
            }
            finally
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    IsLoading = false;
                    OnPropertyChanged(nameof(ShowEmptyFilterState));
                }
            }
        }

        private async Task LoadMissingIconsProgressivelyAsync(string targetSerial, long generation, CancellationToken sessionToken)
        {
            _iconBatchCts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            var ct = _iconBatchCts.Token;

            try
            {
                // Prioritize user apps first, then system apps
                var missing = _allItems
                    .Where(i => !i.HasIcon)
                    .OrderBy(i => i.IsSystemApp)
                    .ToList();

                const int batchSize = 25;
                for (var i = 0; i < missing.Count; i += batchSize)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;

                    var chunk = missing.Skip(i).Take(batchSize).ToList();
                    var icons = await _appService.LoadApplicationIconsBatchAsync(
                        targetSerial,
                        chunk.Select(c => c.PackageName).ToList(),
                        0,
                        ct);

                    if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;

                    foreach (var item in chunk)
                    {
                        if (icons.TryGetValue(item.PackageName, out var bytes))
                        {
                            item.IconBytes = bytes;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }

        public async Task InstallBridgeAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (_bridgeService == null || session.Device == null || !session.Device.IsOnline)
            {
                return;
            }

            var confirmed = await _dialogService.ConfirmAsync(
                "Install Android Metadata Bridge",
                "Install the optional Android Utility Metadata Bridge companion APK onto " + session.Device.DisplayName + "?\n\n" +
                "The companion runs only on-demand over ADB, opens no network ports, and uses Android's PackageManager to provide accurate localized app names and icons.",
                "Install Bridge");

            if (!confirmed)
            {
                return;
            }

            IsBusyOperation = true;
            OperationFailed = false;
            OperationMessage = "Installing Android Metadata Bridge...";
            _statusCallback(OperationMessage);

            try
            {
                var res = await _bridgeService.InstallBridgeAsync(
                    session.Serial,
                    _getCustomBridgeApkPath(),
                    session.CancellationToken);

                OperationFailed = !res.Success;
                OperationMessage = res.Success ? res.Summary : res.Details;
                _statusCallback(OperationMessage);

                if (res.Success)
                {
                    IsBusyOperation = false;
                    await RefreshAsync(forceRefreshMetadata: true);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        private async Task LoadSelectedAppDetailsAsync(ApplicationItemViewModel item)
        {
            CancelDetailsOnly();
            if (item == null) return;

            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline) return;

            var targetSerial = session.Serial;
            var generation = session.Generation;
            _detailCts = CancellationTokenSource.CreateLinkedTokenSource(session.CancellationToken);

            IsLoadingDetails = true;
            try
            {
                await _appService.GetApplicationDetailsAsync(targetSerial, item.Model, !item.HasIcon, _detailCts.Token);
                if (_sessionManager.IsCurrentSession(generation, targetSerial) && ReferenceEquals(SelectedApplication, item))
                {
                    item.NotifyMetadataRefreshed();
                    OnPropertyChanged(nameof(SelectedApplication));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                IsLoadingDetails = false;
            }
        }

        public async Task HandleDroppedFilesAsync(IReadOnlyList<string> paths)
        {
            var session = _sessionManager.CurrentSession;
            if (paths == null || paths.Count == 0 || session.Device == null || !session.Device.IsOnline || IsBusyOperation) return;

            var apkFiles = new List<string>();
            foreach (var p in paths)
            {
                if (File.Exists(p) &&
                    (p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) ||
                     p.EndsWith(".apks", StringComparison.OrdinalIgnoreCase)))
                {
                    apkFiles.Add(p);
                }
                else if (Directory.Exists(p))
                {
                    apkFiles.AddRange(Directory.GetFiles(p, "*.apk", SearchOption.TopDirectoryOnly));
                }
            }

            if (apkFiles.Count == 0)
            {
                OperationFailed = true;
                OperationMessage = "Dropped items did not contain any .apk or .apks files.";
                return;
            }

            var previewNames = apkFiles.Take(8).Select(Path.GetFileName).ToList();
            if (apkFiles.Count > 8)
            {
                previewNames.Add("... and " + (apkFiles.Count - 8) + " more file(s)");
            }

            var flagsNote = (AllowDowngrade || GrantPermissions)
                ? "\n\nActive options: " + string.Join(", ", new[]
                  {
                      AllowDowngrade ? "Downgrade (-d)" : null,
                      GrantPermissions ? "Grant permissions (-g)" : null
                  }.Where(s => s != null))
                : string.Empty;

            var confirmPrompt = apkFiles.Count == 1
                ? string.Format("Install '{0}' onto {1}?{2}", Path.GetFileName(apkFiles[0]), session.Device.DisplayName, flagsNote)
                : string.Format("Install these {0} APK file(s) onto {1}?\n\n• {2}{3}",
                    apkFiles.Count,
                    session.Device.DisplayName,
                    string.Join("\n• ", previewNames),
                    flagsNote);

            var confirmed = await _dialogService.ConfirmAsync(
                "Confirm APK Installation",
                confirmPrompt,
                "Install",
                isDestructive: false);

            if (!confirmed) return;

            await PerformInstallAsync(apkFiles);
        }

        private async Task InstallSingleOrBundleAsync()
        {
            var file = await _dialogService.OpenFileAsync("Select APK or Split Bundle (.apks)", new[] { ".apk", ".apks" });
            if (string.IsNullOrWhiteSpace(file)) return;
            await PerformInstallAsync(new[] { file });
        }

        private async Task InstallSplitApksAsync()
        {
            var files = await _dialogService.OpenMultipleFilesAsync("Select Split APK Files", new[] { ".apk" });
            if (files == null || files.Count == 0) return;
            await PerformInstallAsync(files);
        }

        private async Task UpdateSelectedAppAsync()
        {
            if (SelectedApplication == null) return;
            var file = await _dialogService.OpenFileAsync("Select Updated APK", new[] { ".apk", ".apks" });
            if (string.IsNullOrWhiteSpace(file)) return;
            await PerformInstallAsync(new[] { file });
        }

        private async Task PerformInstallAsync(IReadOnlyList<string> files)
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline) return;

            var targetSerial = session.Serial;
            var generation = session.Generation;

            IsBusyOperation = true;
            OperationFailed = false;
            OperationMessage = files.Count == 1
                ? "Installing " + Path.GetFileName(files[0]) + "..."
                : "Installing " + files.Count + " split APK files...";
            _statusCallback(OperationMessage);

            try
            {
                var opts = new ApkInstallOptions
                {
                    ReplaceExisting = true,
                    AllowDowngrade = AllowDowngrade,
                    GrantRuntimePermissions = GrantPermissions
                };

                var result = files.Count == 1
                    ? await _appService.InstallApkAsync(targetSerial, files[0], opts, session.CancellationToken)
                    : await _appService.InstallMultipleApksAsync(targetSerial, files, opts, session.CancellationToken);

                if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;

                OperationFailed = !result.Success;
                OperationMessage = result.Success ? result.Summary : result.Details;
                _statusCallback(OperationMessage);

                if (result.Success)
                {
                    IsBusyOperation = false;
                    await RefreshAsync(forceRefreshMetadata: true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    OperationFailed = true;
                    OperationMessage = ex.Message;
                    _statusCallback("Install failed: " + ex.Message);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        private async Task UninstallSelectedAsync()
        {
            var item = SelectedApplication;
            var session = _sessionManager.CurrentSession;
            if (item == null || session.Device == null || !session.Device.IsOnline) return;

            var message = item.IsSystemApp
                ? string.Format(
                    "Force-uninstall system app '{0}' ({1}) for user 0 on {2}?\n\n" +
                    "This runs 'pm uninstall --user 0' (reversible via Backups & Restore on this exact device).",
                    item.ApplicationName, item.PackageName, session.Device.DisplayName)
                : string.Format(
                    "Uninstall '{0}' ({1}) from {2}?",
                    item.ApplicationName, item.PackageName, session.Device.DisplayName);

            var confirm = await _dialogService.ConfirmWithCheckboxAsync(
                item.IsSystemApp ? "Force Uninstall System App" : "Uninstall Application",
                message,
                "Back up APK(s) for " + session.Device.DisplayName + " before uninstalling",
                defaultChecked: _backupService != null,
                primaryButtonText: item.IsSystemApp ? "Force Uninstall" : "Uninstall",
                isDestructive: true);

            if (!confirm.Confirmed) return;

            await ExecutePackageActionAsync(
                (item.IsSystemApp ? "Force-uninstalling " : "Uninstalling ") + item.PackageName + "...",
                async (serial, ct) =>
                {
                    if (confirm.IsChecked && _backupService != null)
                    {
                        var bk = await _backupService.BackupApplicationAsync(
                            serial,
                            session.Device.StableDeviceId,
                            session.Device.DisplayName,
                            item.Model,
                            markAsForceUninstalledForUser0: item.IsSystemApp,
                            cancellationToken: ct);
                        RefreshDeviceBackupCount();
                        if (!bk.Success && !item.IsSystemApp)
                        {
                            return new AppOperationResult
                            {
                                Success = false,
                                Summary = "Aborted uninstall because backup failed.",
                                Details = bk.Details,
                                ExitCode = -1
                            };
                        }
                    }

                    return item.IsSystemApp
                        ? await _appService.ForceUninstallForUserAsync(serial, item.PackageName, 0, ct)
                        : await _appService.UninstallApplicationAsync(serial, item.PackageName, ct);
                },
                refreshAfterSuccess: true);
        }

        private async Task ToggleDisableEnableSelectedAsync()
        {
            var item = SelectedApplication;
            var session = _sessionManager.CurrentSession;
            if (item == null || session.Device == null || !session.Device.IsOnline) return;

            var disabling = item.IsEnabled;
            if (disabling)
            {
                var confirmed = await _dialogService.ConfirmAsync(
                    "Disable Application",
                    "Disable '" + item.ApplicationName + "' (" + item.PackageName + ") for user 0 on " + session.Device.DisplayName + "?",
                    "Disable",
                    isDestructive: true);
                if (!confirmed) return;
            }

            await ExecutePackageActionAsync(
                (disabling ? "Disabling " : "Enabling ") + item.PackageName + "...",
                (serial, ct) => disabling
                    ? _appService.DisableApplicationAsync(serial, item.PackageName, 0, ct)
                    : _appService.EnableApplicationAsync(serial, item.PackageName, ct),
                refreshAfterSuccess: true);
        }

        private async Task BackupSelectedAsync()
        {
            var item = SelectedApplication;
            var session = _sessionManager.CurrentSession;
            if (item == null || _backupService == null || session.Device == null || !session.Device.IsOnline) return;

            await ExecutePackageActionAsync(
                "Backing up " + item.ApplicationName + "...",
                async (serial, ct) =>
                {
                    var res = await _backupService.BackupApplicationAsync(
                        serial,
                        session.Device.StableDeviceId,
                        session.Device.DisplayName,
                        item.Model,
                        markAsForceUninstalledForUser0: false,
                        cancellationToken: ct);
                    RefreshDeviceBackupCount();
                    return new AppOperationResult
                    {
                        Success = res.Success,
                        Summary = res.Summary,
                        Details = res.Details,
                        ExitCode = res.Success ? 0 : -1
                    };
                },
                refreshAfterSuccess: false);
        }

        private async Task OpenDeviceBackupsAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (_backupService == null || session.Device == null || !session.Device.IsOnline) return;

            var serial = session.Serial;
            var stableId = session.Device.StableDeviceId;
            var displayName = session.Device.DisplayName;
            var deviceBackupDir = Path.Combine(_backupService.BackupsRootDirectory, _backupService.ComputeDeviceKey(stableId));
            var restoredAny = false;

            await _dialogService.ShowDeviceBackupsDialogAsync(
                displayName,
                stableId,
                deviceBackupDir,
                () => _backupService.GetBackupsForDevice(stableId),
                ct => _appService.GetUninstalledSystemPackagesAsync(serial, 0, ct),
                async rec =>
                {
                    var res = await _backupService.RestoreBackupAsync(serial, stableId, rec, null, session.CancellationToken);
                    if (res.Success) restoredAny = true;
                    return res;
                },
                async pkg =>
                {
                    var res = await _appService.RestoreExistingPackageAsync(serial, pkg, 0, session.CancellationToken);
                    if (res.Success) restoredAny = true;
                    return res;
                },
                rec =>
                {
                    var ok = _backupService.DeleteBackup(stableId, rec);
                    RefreshDeviceBackupCount();
                    return ok;
                });

            RefreshDeviceBackupCount();
            if (restoredAny)
            {
                await RefreshAsync(forceRefreshMetadata: true);
            }
        }

        private async Task BatchBackupSelectedAsync()
        {
            var targets = _multiSelectedItems.ToList();
            var session = _sessionManager.CurrentSession;
            if (targets.Count == 0 || _backupService == null || session.Device == null || !session.Device.IsOnline) return;

            await RunBatchActionAsync(
                targets,
                "Backing up",
                async (serial, app, ct) =>
                {
                    var res = await _backupService.BackupApplicationAsync(
                        serial, session.Device.StableDeviceId, session.Device.DisplayName, app.Model, false, ct);
                    return new AppOperationResult { Success = res.Success, Summary = res.Summary, Details = res.Details };
                },
                refreshAfter: false);

            RefreshDeviceBackupCount();
        }

        private async Task BatchDisableSelectedAsync()
        {
            var targets = _multiSelectedItems.ToList();
            var session = _sessionManager.CurrentSession;
            if (targets.Count == 0 || session.Device == null || !session.Device.IsOnline) return;

            var confirmed = await _dialogService.ConfirmAsync(
                "Disable Selected Applications",
                string.Format("Disable {0} selected application(s) on {1}?", targets.Count, session.Device.DisplayName),
                "Disable All",
                isDestructive: true);
            if (!confirmed) return;

            await RunBatchActionAsync(
                targets,
                "Disabling",
                (serial, app, ct) => _appService.DisableApplicationAsync(serial, app.PackageName, 0, ct),
                refreshAfter: true);
        }

        private async Task BatchEnableSelectedAsync()
        {
            var targets = _multiSelectedItems.ToList();
            var session = _sessionManager.CurrentSession;
            if (targets.Count == 0 || session.Device == null || !session.Device.IsOnline) return;

            await RunBatchActionAsync(
                targets,
                "Enabling",
                (serial, app, ct) => _appService.EnableApplicationAsync(serial, app.PackageName, ct),
                refreshAfter: true);
        }

        private async Task BatchUninstallSelectedAsync()
        {
            var targets = _multiSelectedItems.ToList();
            var session = _sessionManager.CurrentSession;
            if (targets.Count == 0 || session.Device == null || !session.Device.IsOnline) return;

            var sysCount = targets.Count(t => t.IsSystemApp);
            var preview = string.Join("\n• ", targets.Take(8).Select(t => t.ApplicationName + " (" + t.PackageName + ")"));
            if (targets.Count > 8) preview += "\n• ... and " + (targets.Count - 8) + " more";

            var sysNote = sysCount > 0
                ? string.Format("\n\nIncludes {0} system app(s), which will be force-uninstalled for user 0 (reversible via Backups & Restore).", sysCount)
                : string.Empty;

            var confirm = await _dialogService.ConfirmWithCheckboxAsync(
                "Batch Uninstall Applications",
                string.Format("Uninstall {0} selected application(s) from {1}?\n\n• {2}{3}",
                    targets.Count, session.Device.DisplayName, preview, sysNote),
                "Back up APK(s) for " + session.Device.DisplayName + " before uninstalling",
                defaultChecked: _backupService != null,
                primaryButtonText: "Uninstall " + targets.Count + " App(s)",
                isDestructive: true);

            if (!confirm.Confirmed) return;

            await RunBatchActionAsync(
                targets,
                "Uninstalling",
                async (serial, app, ct) =>
                {
                    if (confirm.IsChecked && _backupService != null)
                    {
                        await _backupService.BackupApplicationAsync(
                            serial,
                            session.Device.StableDeviceId,
                            session.Device.DisplayName,
                            app.Model,
                            markAsForceUninstalledForUser0: app.IsSystemApp,
                            cancellationToken: ct);
                    }

                    return app.IsSystemApp
                        ? await _appService.ForceUninstallForUserAsync(serial, app.PackageName, 0, ct)
                        : await _appService.UninstallApplicationAsync(serial, app.PackageName, ct);
                },
                refreshAfter: true);

            RefreshDeviceBackupCount();
        }

        private async Task RunBatchActionAsync(
            IReadOnlyList<ApplicationItemViewModel> targets,
            string verb,
            Func<string, ApplicationItemViewModel, CancellationToken, Task<AppOperationResult>> itemAction,
            bool refreshAfter)
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline || targets.Count == 0) return;

            var targetSerial = session.Serial;
            var generation = session.Generation;
            var succeeded = 0;
            var failedItems = new List<string>();

            IsBusyOperation = true;
            OperationFailed = false;
            try
            {
                for (var i = 0; i < targets.Count; i++)
                {
                    if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;
                    var item = targets[i];
                    var progress = string.Format("{0} {1} of {2}: {3}...", verb, i + 1, targets.Count, item.ApplicationName);
                    OperationMessage = progress;
                    _statusCallback(progress);

                    var res = await itemAction(targetSerial, item, session.CancellationToken);
                    if (res.Success)
                    {
                        succeeded++;
                    }
                    else
                    {
                        failedItems.Add(item.PackageName + " (" + (string.IsNullOrWhiteSpace(res.Details) ? res.Summary : res.Details) + ")");
                    }
                }

                if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;

                OperationFailed = failedItems.Count > 0;
                OperationMessage = failedItems.Count == 0
                    ? string.Format("{0} completed: {1} of {2} application(s) succeeded.", verb, succeeded, targets.Count)
                    : string.Format("{0} finished: {1} succeeded, {2} failed. First error: {3}", verb, succeeded, failedItems.Count, failedItems[0]);
                _statusCallback(OperationMessage);

                if (refreshAfter && succeeded > 0)
                {
                    IsBusyOperation = false;
                    await RefreshAsync(forceRefreshMetadata: false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    OperationFailed = true;
                    OperationMessage = ex.Message;
                    _statusCallback("Batch operation failed: " + ex.Message);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        private async Task LaunchSelectedAsync()
        {
            var item = SelectedApplication;
            if (item == null) return;

            await ExecutePackageActionAsync(
                "Launching " + item.ApplicationName + "...",
                (serial, ct) => _appService.LaunchApplicationAsync(serial, item.PackageName, item.LaunchableActivity, ct),
                refreshAfterSuccess: false);
        }

        private async Task ForceStopSelectedAsync()
        {
            var item = SelectedApplication;
            if (item == null) return;

            await ExecutePackageActionAsync(
                "Force-stopping " + item.PackageName + "...",
                (serial, ct) => _appService.ForceStopApplicationAsync(serial, item.PackageName, ct),
                refreshAfterSuccess: false);
        }

        private async Task ClearDataSelectedAsync()
        {
            var item = SelectedApplication;
            var session = _sessionManager.CurrentSession;
            if (item == null || session.Device == null || !session.Device.IsOnline) return;

            var confirmed = await _dialogService.ConfirmAsync(
                "Clear Application Data",
                "Erase all local data, accounts, and cache for '" + item.ApplicationName + "' (" + item.PackageName + ")? This cannot be undone.",
                "Clear Data",
                isDestructive: true);

            if (!confirmed) return;

            await ExecutePackageActionAsync(
                "Clearing data for " + item.PackageName + "...",
                (serial, ct) => _appService.ClearApplicationDataAsync(serial, item.PackageName, ct),
                refreshAfterSuccess: false);
        }

        private async Task ExecutePackageActionAsync(
            string progressText,
            Func<string, CancellationToken, Task<AppOperationResult>> action,
            bool refreshAfterSuccess)
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline) return;

            var targetSerial = session.Serial;
            var generation = session.Generation;

            IsBusyOperation = true;
            OperationFailed = false;
            OperationMessage = progressText;
            _statusCallback(progressText);

            try
            {
                var res = await action(targetSerial, session.CancellationToken);
                if (!_sessionManager.IsCurrentSession(generation, targetSerial)) return;

                OperationFailed = !res.Success;
                OperationMessage = res.Success ? res.Summary : res.Details;
                _statusCallback(OperationMessage);

                if (res.Success && refreshAfterSuccess)
                {
                    IsBusyOperation = false;
                    await RefreshAsync(forceRefreshMetadata: false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    OperationFailed = true;
                    OperationMessage = ex.Message;
                    _statusCallback("Operation failed: " + ex.Message);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        private void CopyPackageName()
        {
            if (SelectedApplication == null) return;
            _dialogService.CopyToClipboard(SelectedApplication.PackageName);
            _statusCallback("Copied package name: " + SelectedApplication.PackageName);
        }

        private void CopyPackageInfo()
        {
            if (SelectedApplication == null) return;
            _dialogService.CopyToClipboard(SelectedApplication.Model.ToClipboardSummary());
            _statusCallback("Copied application metadata to clipboard.");
        }

        private void ApplyFilterAndSort()
        {
            IEnumerable<ApplicationItemViewModel> query = _allItems;

            switch (SelectedTypeFilter)
            {
                case "User Apps":
                    query = query.Where(a => !a.IsSystemApp);
                    break;
                case "System Apps":
                    query = query.Where(a => a.IsSystemApp);
                    break;
                case "Enabled":
                    query = query.Where(a => a.IsEnabled);
                    break;
                case "Disabled":
                    query = query.Where(a => !a.IsEnabled);
                    break;
            }

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                query = query.Where(a => a.Model.MatchesSearch(SearchQuery));
            }

            switch (SelectedSortBy)
            {
                case "Package ID":
                    query = query.OrderBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase);
                    break;
                case "Type":
                    query = query.OrderBy(a => a.IsSystemApp).ThenBy(a => a.ApplicationName, StringComparer.OrdinalIgnoreCase);
                    break;
                case "State":
                    query = query.OrderByDescending(a => a.IsEnabled).ThenBy(a => a.ApplicationName, StringComparer.OrdinalIgnoreCase);
                    break;
                default:
                    query = query.OrderBy(a => a.ApplicationName, StringComparer.OrdinalIgnoreCase)
                                 .ThenBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase);
                    break;
            }

            var currentSelectedPkg = SelectedApplication?.PackageName;
            FilteredApplications.Clear();
            foreach (var item in query)
            {
                FilteredApplications.Add(item);
            }

            if (!string.IsNullOrEmpty(currentSelectedPkg))
            {
                SelectedApplication = FilteredApplications.FirstOrDefault(a =>
                    string.Equals(a.PackageName, currentSelectedPkg, StringComparison.OrdinalIgnoreCase));
            }

            OnPropertyChanged(nameof(CountSummary));
            OnPropertyChanged(nameof(ShowEmptyFilterState));
        }

        private void CancelDetailsOnly()
        {
            if (_detailCts != null)
            {
                try { _detailCts.Cancel(); } catch { }
                try { _detailCts.Dispose(); } catch { }
                _detailCts = null;
            }
        }

        private void CancelDetailsAndIcons()
        {
            CancelDetailsOnly();
            if (_iconBatchCts != null)
            {
                try { _iconBatchCts.Cancel(); } catch { }
                try { _iconBatchCts.Dispose(); } catch { }
                _iconBatchCts = null;
            }
        }

        private void RaiseCommands()
        {
            RefreshCommand?.RaiseCanExecuteChanged();
            ForceRefreshMetadataCommand?.RaiseCanExecuteChanged();
            InstallBridgeCommand?.RaiseCanExecuteChanged();
            InstallApkCommand?.RaiseCanExecuteChanged();
            InstallSplitApksCommand?.RaiseCanExecuteChanged();
            UpdateSelectedAppCommand?.RaiseCanExecuteChanged();
            UninstallCommand?.RaiseCanExecuteChanged();
            ToggleDisableEnableCommand?.RaiseCanExecuteChanged();
            BackupSelectedCommand?.RaiseCanExecuteChanged();
            OpenBackupsCommand?.RaiseCanExecuteChanged();
            BatchBackupCommand?.RaiseCanExecuteChanged();
            BatchDisableCommand?.RaiseCanExecuteChanged();
            BatchEnableCommand?.RaiseCanExecuteChanged();
            BatchUninstallCommand?.RaiseCanExecuteChanged();
            LaunchCommand?.RaiseCanExecuteChanged();
            ForceStopCommand?.RaiseCanExecuteChanged();
            ClearDataCommand?.RaiseCanExecuteChanged();
            CopyPackageNameCommand?.RaiseCanExecuteChanged();
            CopyPackageInfoCommand?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(ShowBridgeBanner));
            OnPropertyChanged(nameof(CanInstallBridgeFromBanner));
        }
    }
}
