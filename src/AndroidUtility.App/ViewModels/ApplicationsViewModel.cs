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
        private readonly IAndroidBridgeService _bridgeService;
        private readonly DeviceSessionManager _sessionManager;
        private readonly IDialogService _dialogService;
        private readonly Action<string> _statusCallback;
        private readonly Action _openSettingsCallback;
        private readonly Func<string> _getCustomBridgeApkPath;

        private readonly List<ApplicationItemViewModel> _allItems = new List<ApplicationItemViewModel>();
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
            get { return IsDeviceOnline && BridgeStatus != null && !BridgeStatus.IsReady; }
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
                    RaiseCommands();
                    _ = LoadSelectedAppDetailsAsync(value);
                }
            }
        }

        public bool HasSelectedApplication { get { return SelectedApplication != null; } }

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
        public AsyncRelayCommand LaunchCommand { get; }
        public AsyncRelayCommand ForceStopCommand { get; }
        public AsyncRelayCommand ClearDataCommand { get; }
        public RelayCommand CopyPackageNameCommand { get; }
        public RelayCommand CopyPackageInfoCommand { get; }
        public RelayCommand OpenBridgeSettingsCommand { get; }

        public ApplicationsViewModel(
            IAppManagementService appService,
            IAndroidBridgeService bridgeService,
            DeviceSessionManager sessionManager,
            IDialogService dialogService,
            Action<string> statusCallback,
            Action openSettingsCallback,
            Func<string> getCustomBridgeApkPath)
        {
            _appService = appService ?? throw new ArgumentNullException(nameof(appService));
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
            FilteredApplications.Clear();
            SelectedApplication = null;
            BridgeStatus = new BridgeStatusInfo();
            OperationMessage = string.Empty;
            OperationFailed = false;
            IsLoading = false;
            IsBusyOperation = false;
            OnPropertyChanged(nameof(CountSummary));
            OnPropertyChanged(nameof(ShowEmptyFilterState));
            OnPropertyChanged(nameof(ShowBridgeBanner));
        }

        public void UpdateDeviceMetadata(AndroidDevice updatedDevice)
        {
            ActiveDevice = updatedDevice;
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
            if (paths == null || paths.Count == 0 || !IsDeviceOnline || IsBusyOperation) return;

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

            var warning = item.IsSystemApp
                ? "\n\nNote: This is a system application; Android may block standard uninstallation."
                : string.Empty;

            var confirmed = await _dialogService.ConfirmAsync(
                "Uninstall Application",
                "Uninstall '" + item.ApplicationName + "' (" + item.PackageName + ") from " + session.Device.DisplayName + "?" + warning,
                "Uninstall",
                isDestructive: true);

            if (!confirmed) return;

            await ExecutePackageActionAsync(
                "Uninstalling " + item.PackageName + "...",
                (serial, ct) => _appService.UninstallApplicationAsync(serial, item.PackageName, ct),
                refreshAfterSuccess: true);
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
