using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace AndroidUtility.App.ViewModels
{
    public sealed class MainViewModel : ViewModelBase, IDisposable
    {
        private readonly IProcessRunner _processRunner;
        private readonly IAdbService _adbService;
        private readonly IDeviceConnectionManager _connectionManager;
        private readonly IAndroidBridgeService _bridgeService;
        private readonly ISettingsService _settingsService;
        private readonly IScrcpyService _scrcpyService;
        private readonly DeviceSessionManager _sessionManager;
        private readonly IDialogService _dialogService;
        private readonly UiDispatcher _dispatcher;
        private readonly SemaphoreSlim _pollGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _shutdownCts = new CancellationTokenSource();
        private volatile bool _isShuttingDown;

        private DispatcherQueueTimer _devicePollTimer;
        private AppSettings _settings;
        private NavigationSection _selectedSection = NavigationSection.Dashboard;
        private AndroidDevice _selectedDevice;
        private bool _isSuppressingSelectionCallback;
        private bool _isRefreshingDevices;
        private bool _isAdbAvailable;
        private bool _isAdbSetupVisible;
        private string _adbBannerText = "Checking ADB...";
        private string _statusMessage = "Starting Android Utility...";
        private string _infoBarTitle = string.Empty;
        private string _infoBarMessage = string.Empty;
        private InfoBarSeverity _infoBarSeverity = InfoBarSeverity.Informational;
        private bool _isInfoBarOpen;

        public ObservableCollection<AndroidDevice> Devices { get; } = new ObservableCollection<AndroidDevice>();

        public DashboardViewModel Dashboard { get; }
        public ApplicationsViewModel Applications { get; }
        public MirroringViewModel Mirroring { get; }
        public LogcatViewModel Logcat { get; }
        public AdbConsoleViewModel Console { get; }
        public SettingsViewModel Settings { get; }

        public AppSettings CurrentSettings { get { return _settings; } }

        public event EventHandler<AppAppearanceMode> AppearanceChanged;
        public event EventHandler<NavigationSection> NavigationRequested;

        public NavigationSection SelectedSection
        {
            get { return _selectedSection; }
            set
            {
                if (SetProperty(ref _selectedSection, value))
                {
                    NavigationRequested?.Invoke(this, value);
                }
            }
        }

        public AndroidDevice SelectedDevice
        {
            get { return _selectedDevice; }
            set
            {
                if (ReferenceEquals(_selectedDevice, value)) return;

                _selectedDevice = value;
                OnPropertyChanged();
                NotifyDeviceHeaderChanged();

                if (!_isSuppressingSelectionCallback)
                {
                    _sessionManager.SelectDevice(value);
                }
            }
        }

        public bool HasSelectedDevice { get { return SelectedDevice != null; } }
        public bool HasNoDevices { get { return Devices.Count == 0; } }
        public bool CanDisconnectSelected { get { return SelectedDevice != null && SelectedDevice.CanDisconnect; } }
        public bool CanReconnectSelected { get { return SelectedDevice != null && SelectedDevice.CanReconnect; } }
        public bool CanForgetSelected { get { return SelectedDevice != null && SelectedDevice.IsSavedEndpoint; } }

        public string ActiveDeviceBannerTitle
        {
            get { return SelectedDevice != null ? SelectedDevice.DisplayName : "No Active Device"; }
        }

        public string ActiveDeviceBannerSubtitle
        {
            get
            {
                if (SelectedDevice == null)
                {
                    return IsAdbAvailable
                        ? "Connect a USB device, start an emulator, or click Connect Wi-Fi."
                        : "Configure Android Platform Tools (ADB) to begin.";
                }

                return string.Format("{0}  •  {1}  •  {2}  •  {3}",
                    SelectedDevice.Serial,
                    SelectedDevice.StateDisplay,
                    SelectedDevice.AndroidSummary,
                    SelectedDevice.ConnectionTypeDisplay);
            }
        }

        public bool IsRefreshingDevices
        {
            get { return _isRefreshingDevices; }
            private set { SetProperty(ref _isRefreshingDevices, value); }
        }

        public bool IsAdbAvailable
        {
            get { return _isAdbAvailable; }
            private set { if (SetProperty(ref _isAdbAvailable, value)) RaiseHeaderCommands(); }
        }

        public bool IsAdbSetupVisible
        {
            get { return _isAdbSetupVisible; }
            private set { SetProperty(ref _isAdbSetupVisible, value); }
        }

        public string AdbBannerText
        {
            get { return _adbBannerText; }
            private set { SetProperty(ref _adbBannerText, value); }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            private set { SetProperty(ref _statusMessage, value); }
        }

        public string InfoBarTitle
        {
            get { return _infoBarTitle; }
            private set { SetProperty(ref _infoBarTitle, value); }
        }

        public string InfoBarMessage
        {
            get { return _infoBarMessage; }
            private set { SetProperty(ref _infoBarMessage, value); }
        }

        public InfoBarSeverity InfoBarSeverity
        {
            get { return _infoBarSeverity; }
            private set { SetProperty(ref _infoBarSeverity, value); }
        }

        public bool IsInfoBarOpen
        {
            get { return _isInfoBarOpen; }
            set { SetProperty(ref _isInfoBarOpen, value); }
        }

        public AsyncRelayCommand RefreshDevicesCommand { get; }
        public AsyncRelayCommand ConnectWirelessDialogCommand { get; }
        public AsyncRelayCommand DisconnectSelectedCommand { get; }
        public AsyncRelayCommand ReconnectSelectedCommand { get; }
        public AsyncRelayCommand ForgetSelectedCommand { get; }
        public AsyncRelayCommand QuickMirrorHeaderCommand { get; }

        public MainViewModel(
            IProcessRunner processRunner,
            IAdbService adbService,
            IDeviceDiscoveryService discoveryService,
            IDeviceConnectionManager connectionManager,
            IDeviceInfoService deviceInfoService,
            IAppManagementService appManagementService,
            IAppBackupService appBackupService,
            IAndroidBridgeService bridgeService,
            ILogcatService logcatService,
            IScrcpyService scrcpyService,
            IAdbConsoleService consoleService,
            ISettingsService settingsService,
            IDialogService dialogService,
            UiDispatcher dispatcher)
        {
            _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _bridgeService = bridgeService ?? throw new ArgumentNullException(nameof(bridgeService));
            _scrcpyService = scrcpyService ?? throw new ArgumentNullException(nameof(scrcpyService));
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

            _sessionManager = new DeviceSessionManager();
            _sessionManager.SessionChanged += OnDeviceSessionChanged;
            _connectionManager.DeviceDisconnecting += OnConnectionManagerDeviceDisconnecting;
            _connectionManager.DevicesUpdated += OnConnectionManagerDevicesUpdated;

            _settings = _settingsService.Load();
            _connectionManager.MaxTransientRetries = _settings.MaxTransientRetries;
            _connectionManager.LoadSavedEndpoints(_settings.SavedWirelessEndpoints);

            Dashboard = new DashboardViewModel(
                deviceInfoService,
                discoveryService,
                _sessionManager,
                dialogService,
                SetStatus,
                section => SelectedSection = section,
                () => _ = QuickMirrorAsync());

            Applications = new ApplicationsViewModel(
                appManagementService,
                appBackupService,
                bridgeService,
                _sessionManager,
                dialogService,
                SetStatus,
                () => NavigateToSettingsSection(SettingsSectionTarget.Bridge),
                () => _settings.CustomBridgeApkPath);

            Mirroring = new MirroringViewModel(
                scrcpyService,
                adbService,
                dialogService,
                dispatcher,
                SetStatus,
                SaveAllSettings,
                () => NavigateToSettingsSection(SettingsSectionTarget.Scrcpy));

            Logcat = new LogcatViewModel(
                logcatService,
                dialogService,
                dispatcher,
                SetStatus,
                SaveAllSettings);

            Console = new AdbConsoleViewModel(
                consoleService,
                dialogService,
                dispatcher,
                SetStatus);

            Settings = new SettingsViewModel(
                adbService,
                scrcpyService,
                bridgeService,
                settingsService,
                dialogService,
                SetStatus,
                OnAdbConfigurationChangedAsync,
                OnScrcpyStatusChanged,
                OnAppearanceOrPreferencesChanged,
                InstallBridgeFromSettingsAsync,
                RefreshMetadataFromSettingsAsync,
                ForgetEndpointAsync);

            Settings.LoadFromSettings(_settings);
            Mirroring.LoadOptions(_settings.ScrcpyOptions);
            Logcat.ApplySettings(_settings);

            RefreshDevicesCommand = new AsyncRelayCommand(() => RefreshDevicesAsync(manual: true), () => IsAdbAvailable);
            ConnectWirelessDialogCommand = new AsyncRelayCommand(ConnectWirelessPromptAsync, () => IsAdbAvailable);
            DisconnectSelectedCommand = new AsyncRelayCommand(DisconnectSelectedAsync, () => CanDisconnectSelected);
            ReconnectSelectedCommand = new AsyncRelayCommand(ReconnectSelectedAsync, () => CanReconnectSelected);
            ForgetSelectedCommand = new AsyncRelayCommand(() => ForgetEndpointAsync(SelectedDevice?.Serial), () => CanForgetSelected);
            QuickMirrorHeaderCommand = new AsyncRelayCommand(QuickMirrorAsync, () => SelectedDevice != null && SelectedDevice.IsOnline);
        }

        public void AttachDispatcher(DispatcherQueue queue)
        {
            _dispatcher.Attach(queue);
            Logcat.AttachDispatcher(queue);

            _devicePollTimer = queue.CreateTimer();
            _devicePollTimer.Interval = TimeSpan.FromSeconds(_settings.DevicePollIntervalSeconds);
            _devicePollTimer.Tick += async (s, e) => await RefreshDevicesAsync(manual: false);
        }

        public async Task InitializeAsync()
        {
            AppearanceChanged?.Invoke(this, _settings.AppearanceMode);
            _adbService.SetConfiguredAdbPath(_settings.AdbExecutablePath);

            var adbEnvTask = _adbService.ValidateAdbAsync();
            var scrcpyTask = _scrcpyService.GetStatusAsync(_settings.ScrcpyMode, _settings.ScrcpyCustomPath);
            await Task.WhenAll(adbEnvTask, scrcpyTask);

            var adbEnv = adbEnvTask.Result;
            ApplyAdbEnvironment(adbEnv);

            var scrcpyStatus = scrcpyTask.Result;
            Settings.UpdateScrcpyStatus(scrcpyStatus);
            Mirroring.UpdateInstallationStatus(scrcpyStatus);

            if (adbEnv.IsAvailable)
            {
                await RefreshDevicesAsync(manual: true);
                ConfigureDevicePolling();
            }
            else
            {
                IsAdbSetupVisible = true;
                ShowBanner("ADB Not Configured", adbEnv.ErrorMessage, InfoBarSeverity.Warning);
                SelectedSection = NavigationSection.Settings;
                SetStatus("ADB was not found. Configure Platform Tools in Settings.");
            }
        }

        private void NavigateToSettingsSection(SettingsSectionTarget target)
        {
            Settings.RequestScrollToSection(target);
            SelectedSection = NavigationSection.Settings;
        }

        private async Task QuickMirrorAsync()
        {
            if (Mirroring.IsScrcpyInstalled)
            {
                await Mirroring.StartMirroringAsync();
            }
            else
            {
                SelectedSection = NavigationSection.Mirroring;
            }
        }

        private async Task ConnectWirelessPromptAsync()
        {
            if (_isShuttingDown) return;

            var dialogResult = await _dialogService.PromptWirelessConnectionAsync(
                ct => _connectionManager.DiscoverWirelessServicesAsync(ct));

            if (_isShuttingDown || dialogResult == null) return;

            if (dialogResult.Action == WirelessDialogAction.PairAndConnect)
            {
                SetStatus("Pairing with " + dialogResult.PairingEndpoint + "...");
                WirelessPairingResult pairRes;
                try
                {
                    pairRes = await _connectionManager.PairAndConnectWirelessAsync(
                        dialogResult.PairingEndpoint,
                        dialogResult.PairingCode,
                        dialogResult.ConnectEndpoint,
                        _shutdownCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_isShuttingDown) return;

                SaveSavedEndpoints();

                if (pairRes.PairSucceeded && pairRes.ConnectedAfterPairing)
                {
                    ShowBanner("Paired & Connected", pairRes.Message, InfoBarSeverity.Success);
                    var target = Devices.FirstOrDefault(d =>
                        string.Equals(d.Serial, pairRes.ConnectedEndpoint, StringComparison.OrdinalIgnoreCase));
                    if (target != null) SelectedDevice = target;
                }
                else if (pairRes.PairSucceeded)
                {
                    ShowBanner("Paired Successfully", pairRes.Message, InfoBarSeverity.Informational);
                }
                else
                {
                    ShowBanner("Pairing Failed", pairRes.Message, InfoBarSeverity.Error);
                }

                SetStatus(pairRes.Message);
                return;
            }

            if (string.IsNullOrWhiteSpace(dialogResult.ConnectEndpoint)) return;

            SetStatus("Connecting to " + dialogResult.ConnectEndpoint + "...");
            ConnectionOperationResult res;
            try
            {
                res = await _connectionManager.ConnectWirelessAsync(dialogResult.ConnectEndpoint, _shutdownCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_isShuttingDown) return;

            SaveSavedEndpoints();

            var matched = Devices.FirstOrDefault(d => string.Equals(d.Serial, res.Endpoint, StringComparison.OrdinalIgnoreCase));
            if (res.Success)
            {
                ShowBanner("Connected", res.Message, InfoBarSeverity.Success);
                if (matched != null) SelectedDevice = matched;
            }
            else
            {
                ShowBanner("Connection Failed", res.Message, InfoBarSeverity.Error);
                if (matched != null && (SelectedDevice == null || !SelectedDevice.IsOnline))
                {
                    SelectedDevice = matched;
                }
            }

            SetStatus(res.Message);
        }

        public async Task DisconnectSelectedAsync()
        {
            var dev = SelectedDevice;
            if (_isShuttingDown || dev == null || !dev.CanDisconnect) return;

            SetStatus("Disconnecting " + dev.Serial + "...");
            ConnectionOperationResult res;
            try
            {
                res = await _connectionManager.DisconnectWirelessAsync(dev.Serial, _shutdownCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_isShuttingDown) return;

            SaveSavedEndpoints();

            if (res.Success)
            {
                ShowBanner("Disconnected", "Disconnected " + res.Endpoint + ". Other connected devices were not affected.", InfoBarSeverity.Informational);
            }
            else
            {
                ShowBanner("Disconnect Error", res.Message, InfoBarSeverity.Warning);
            }
            SetStatus(res.Message);
        }

        public async Task ReconnectSelectedAsync()
        {
            var dev = SelectedDevice;
            if (_isShuttingDown || dev == null || !dev.CanReconnect) return;

            SetStatus("Reconnecting to " + dev.Serial + "...");
            ConnectionOperationResult res;
            try
            {
                res = await _connectionManager.ReconnectWirelessAsync(dev.Serial, _shutdownCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_isShuttingDown) return;

            SaveSavedEndpoints();

            if (res.Success)
            {
                ShowBanner("Reconnected", res.Message, InfoBarSeverity.Success);
                var target = Devices.FirstOrDefault(d => string.Equals(d.Serial, res.Endpoint, StringComparison.OrdinalIgnoreCase));
                if (target != null) SelectedDevice = target;
            }
            else
            {
                ShowBanner("Reconnect Failed", res.Message, InfoBarSeverity.Error);
            }
            SetStatus(res.Message);
        }

        private async Task ForgetEndpointAsync(string endpoint)
        {
            if (_isShuttingDown || string.IsNullOrWhiteSpace(endpoint)) return;

            var confirmed = await _dialogService.ConfirmAsync(
                "Forget Saved Device",
                "Remove " + endpoint + " from saved wireless endpoints? If currently connected in Android Utility, it will be disconnected first.",
                "Forget",
                isDestructive: true);

            if (_isShuttingDown || !confirmed) return;

            ConnectionOperationResult res;
            try
            {
                res = await _connectionManager.ForgetEndpointAsync(endpoint, _shutdownCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_isShuttingDown) return;

            SaveSavedEndpoints();
            ShowBanner("Device Forgotten", res.Message, InfoBarSeverity.Informational);
            SetStatus(res.Message);
        }

        private void OnConnectionManagerDeviceDisconnecting(object sender, string serial)
        {
            _dispatcher.Run(() =>
            {
                // Stop ONLY operations belonging to the disconnecting device (never disturb other devices!)
                Logcat.StopIfTargetingDevice(serial);
                Mirroring.StopIfTargetingDevice(serial);

                if (string.Equals(_sessionManager.ActiveSerial, serial, StringComparison.OrdinalIgnoreCase))
                {
                    Console.StopActiveCommandOnDeviceSwitch();
                    _sessionManager.ClearSelection();
                }
            });
        }

        private void OnConnectionManagerDevicesUpdated(object sender, IReadOnlyList<AndroidDevice> devices)
        {
            _dispatcher.Run(() => ApplyDeviceListToUi(devices));
        }

        public async Task RefreshDevicesAsync(bool manual)
        {
            if (_isShuttingDown || !IsAdbAvailable) return;
            if (!await _pollGate.WaitAsync(0)) return;

            try
            {
                if (_isShuttingDown) return;

                if (manual)
                {
                    IsRefreshingDevices = true;
                    SetStatus("Scanning ADB devices...");
                }

                await _connectionManager.RefreshAsync(manualRefresh: manual, _shutdownCts.Token);
                if (_isShuttingDown) return;

                SaveSavedEndpoints();

                if (manual)
                {
                    var onlineCount = Devices.Count(d => d.IsOnline);
                    SetStatus(Devices.Count == 0
                        ? "No Android devices detected."
                        : string.Format("{0} connected device(s), {1} total tracked.", onlineCount, Devices.Count));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_isShuttingDown && manual)
                {
                    ShowBanner("Device Scan Failed", ex.Message, InfoBarSeverity.Error);
                    SetStatus("Device scan failed: " + ex.Message);
                }
            }
            finally
            {
                if (!_isShuttingDown) IsRefreshingDevices = false;
                _pollGate.Release();
            }
        }

        private void ApplyDeviceListToUi(IReadOnlyList<AndroidDevice> updatedDevices)
        {
            if (_isShuttingDown) return;

            var activeSerialBefore = _sessionManager.ActiveSerial;
            var uiSelectedSerialBefore = _selectedDevice?.Serial;

            _isSuppressingSelectionCallback = true;
            try
            {
                SyncDevicesCollection(updatedDevices);
                OnPropertyChanged(nameof(HasNoDevices));

                var snapshot = _sessionManager.ReconcileDevices(Devices.ToList(), autoSelectFirstIfNone: true);

                // If user had explicitly clicked a disconnected/offline saved endpoint to inspect/reconnect it, preserve UI selection without making it an active online session
                if (snapshot.Device == null && !string.IsNullOrEmpty(uiSelectedSerialBefore))
                {
                    _selectedDevice = Devices.FirstOrDefault(d => string.Equals(d.Serial, uiSelectedSerialBefore, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    _selectedDevice = snapshot.Device;
                }

                OnPropertyChanged(nameof(SelectedDevice));
                NotifyDeviceHeaderChanged();

                if (snapshot.Device != null && string.Equals(snapshot.Serial, activeSerialBefore, StringComparison.Ordinal))
                {
                    Dashboard.UpdateDeviceMetadata(snapshot.Device);
                    Applications.UpdateDeviceMetadata(snapshot.Device);
                    Mirroring.SetActiveDevice(snapshot.Device);
                    Logcat.UpdateDeviceMetadata(snapshot.Device);
                    Console.SetActiveDevice(snapshot.Device);
                }
                else if (snapshot.Device == null && _selectedDevice != null && !_selectedDevice.IsOnline)
                {
                    // Surface accurate offline / disconnected / shared-ADB / connection-failed guidance on Dashboard without starting an active session
                    Dashboard.ClearForSessionChange(_selectedDevice);
                    Applications.ClearForSessionChange(_selectedDevice);
                    Mirroring.SetActiveDevice(_selectedDevice);
                    Console.SetActiveDevice(_selectedDevice);
                }
            }
            finally
            {
                _isSuppressingSelectionCallback = false;
            }
        }

        private void SyncDevicesCollection(IReadOnlyList<AndroidDevice> discovered)
        {
            var discoveredBySerial = discovered.ToDictionary(d => d.Serial, StringComparer.OrdinalIgnoreCase);

            for (var i = Devices.Count - 1; i >= 0; i--)
            {
                if (!discoveredBySerial.ContainsKey(Devices[i].Serial))
                {
                    Devices.RemoveAt(i);
                }
            }

            foreach (var fresh in discovered)
            {
                var idx = -1;
                for (var i = 0; i < Devices.Count; i++)
                {
                    if (string.Equals(Devices[i].Serial, fresh.Serial, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }

                if (idx < 0)
                {
                    Devices.Add(fresh);
                }
                else
                {
                    var cur = Devices[idx];
                    var changed =
                        cur.State != fresh.State ||
                        cur.BatteryPercentage != fresh.BatteryPercentage ||
                        cur.IsExplicitlyDisconnected != fresh.IsExplicitlyDisconnected ||
                        cur.IsConnectedInSharedAdb != fresh.IsConnectedInSharedAdb ||
                        cur.RetryLimitReached != fresh.RetryLimitReached ||
                        !string.Equals(cur.DisplayName, fresh.DisplayName, StringComparison.Ordinal) ||
                        !string.Equals(cur.AndroidSummary, fresh.AndroidSummary, StringComparison.Ordinal);

                    if (changed)
                    {
                        Devices[idx] = fresh;
                    }
                }
            }
        }

        private void OnDeviceSessionChanged(object sender, DeviceSessionChangedEventArgs e)
        {
            var nextDevice = e.NewSession.Device;

            Logcat.StopAndClearForSessionChange(nextDevice);
            Console.StopActiveCommandOnDeviceSwitch();

            Dashboard.ClearForSessionChange(nextDevice);
            Applications.ClearForSessionChange(nextDevice);
            Mirroring.SetActiveDevice(nextDevice);
            Console.SetActiveDevice(nextDevice);
            Settings.HasOnlineDevice = nextDevice != null && nextDevice.IsOnline;

            NotifyDeviceHeaderChanged();

            if (nextDevice != null && nextDevice.IsOnline)
            {
                SetStatus("Active device: " + nextDevice.DisplayName + " (" + nextDevice.Serial + ").");
                _ = LoadActiveDeviceViewsAsync(e.NewSession);
            }
            else if (nextDevice != null)
            {
                Settings.UpdateBridgeStatus(new BridgeStatusInfo
                {
                    State = BridgeState.Unavailable,
                    Message = "Device is currently " + nextDevice.StateDisplay + "."
                });
                SetStatus(nextDevice.DisplayName + ": " + nextDevice.StateGuidance);
            }
            else if (e.PreviousSession.Device != null)
            {
                Settings.UpdateBridgeStatus(new BridgeStatusInfo { State = BridgeState.Unavailable, Message = "No active connected device." });
                SetStatus("No active device selected.");
            }
        }

        private async Task LoadActiveDeviceViewsAsync(DeviceSessionSnapshot session)
        {
            var bridgeStatusTask = _bridgeService.GetStatusAsync(session.Serial, 0, _settings.CustomBridgeApkPath, session.CancellationToken);
            await Dashboard.RefreshAsync();

            try
            {
                var bridgeStatus = await bridgeStatusTask;
                if (_sessionManager.IsCurrentSession(session.Generation, session.Serial))
                {
                    Settings.UpdateBridgeStatus(bridgeStatus);
                }
            }
            catch
            {
            }

            if (_sessionManager.IsCurrentSession(session.Generation, session.Serial))
            {
                await Applications.RefreshAsync(forceRefreshMetadata: false);
                if (_sessionManager.IsCurrentSession(session.Generation, session.Serial))
                {
                    Settings.UpdateBridgeStatus(Applications.BridgeStatus);
                }
            }
        }

        private async Task InstallBridgeFromSettingsAsync()
        {
            Settings.IsBusyBridge = true;
            try
            {
                await Applications.InstallBridgeAsync();
                Settings.UpdateBridgeStatus(Applications.BridgeStatus);
            }
            finally
            {
                Settings.IsBusyBridge = false;
            }
        }

        private async Task RefreshMetadataFromSettingsAsync()
        {
            Settings.IsBusyBridge = true;
            try
            {
                await Applications.RefreshAsync(forceRefreshMetadata: true);
                Settings.UpdateBridgeStatus(Applications.BridgeStatus);
            }
            finally
            {
                Settings.IsBusyBridge = false;
            }
        }

        private async Task OnAdbConfigurationChangedAsync()
        {
            var env = await _adbService.ValidateAdbAsync(_adbService.ConfiguredAdbPath);
            ApplyAdbEnvironment(env);
            SaveAllSettings();

            if (env.IsAvailable)
            {
                IsAdbSetupVisible = false;
                IsInfoBarOpen = false;
                await RefreshDevicesAsync(manual: true);
                ConfigureDevicePolling();
            }
            else
            {
                _devicePollTimer?.Stop();
            }
        }

        private void ApplyAdbEnvironment(AdbEnvironmentInfo env)
        {
            IsAdbAvailable = env.IsAvailable;
            Settings.UpdateAdbEnvironment(env);
            AdbBannerText = env.IsAvailable ? env.VersionText : "ADB not configured";
        }

        private void OnScrcpyStatusChanged(ScrcpyInstallationStatus status)
        {
            Mirroring.UpdateInstallationStatus(status);
            SaveAllSettings();
        }

        private void OnAppearanceOrPreferencesChanged()
        {
            SaveAllSettings();
            _connectionManager.MaxTransientRetries = _settings.MaxTransientRetries;
            Logcat.ApplySettings(_settings);
            AppearanceChanged?.Invoke(this, _settings.AppearanceMode);
            ConfigureDevicePolling();
        }

        private void ConfigureDevicePolling()
        {
            if (_devicePollTimer == null) return;
            _devicePollTimer.Interval = TimeSpan.FromSeconds(_settings.DevicePollIntervalSeconds);
            if (_settings.AutoDetectDevices && IsAdbAvailable)
            {
                if (!_devicePollTimer.IsRunning) _devicePollTimer.Start();
            }
            else
            {
                _devicePollTimer.Stop();
            }
        }

        private void SaveSavedEndpoints()
        {
            var saved = _connectionManager.GetSavedEndpoints();
            _settings.SavedWirelessEndpoints = saved.ToList();
            Settings.UpdateSavedEndpoints(saved);
            SaveAllSettings();
        }

        public void SaveWindowGeometry(double width, double height, double left, double top, bool isMaximized)
        {
            _settings.WindowWidth = width;
            _settings.WindowHeight = height;
            _settings.WindowLeft = left;
            _settings.WindowTop = top;
            _settings.IsWindowMaximized = isMaximized;
            SaveAllSettings();
        }

        public void SaveAllSettings()
        {
            try
            {
                Settings.ApplyToSettings(_settings);
                _settings.ScrcpyOptions = Mirroring.GetOptionsSnapshot();
                _settings.LogcatAutoScroll = Logcat.AutoScroll;
                _settings.LogcatDefaultMinLevel = Logcat.MinimumLevel;
                _settingsService.Save(_settings);
            }
            catch
            {
            }
        }

        public void ShowBanner(string title, string message, InfoBarSeverity severity)
        {
            if (_isShuttingDown) return;
            InfoBarTitle = title;
            InfoBarMessage = message;
            InfoBarSeverity = severity;
            IsInfoBarOpen = true;
        }

        private void NotifyDeviceHeaderChanged()
        {
            if (_isShuttingDown) return;
            OnPropertyChanged(nameof(HasSelectedDevice));
            OnPropertyChanged(nameof(ActiveDeviceBannerTitle));
            OnPropertyChanged(nameof(ActiveDeviceBannerSubtitle));
            OnPropertyChanged(nameof(CanDisconnectSelected));
            OnPropertyChanged(nameof(CanReconnectSelected));
            OnPropertyChanged(nameof(CanForgetSelected));
            RaiseHeaderCommands();
        }

        private void RaiseHeaderCommands()
        {
            if (_isShuttingDown) return;
            RefreshDevicesCommand?.RaiseCanExecuteChanged();
            ConnectWirelessDialogCommand?.RaiseCanExecuteChanged();
            DisconnectSelectedCommand?.RaiseCanExecuteChanged();
            ReconnectSelectedCommand?.RaiseCanExecuteChanged();
            ForgetSelectedCommand?.RaiseCanExecuteChanged();
            QuickMirrorHeaderCommand?.RaiseCanExecuteChanged();
        }

        private void SetStatus(string message)
        {
            if (_isShuttingDown) return;
            StatusMessage = message ?? string.Empty;
        }

        public void Shutdown()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;

            _devicePollTimer?.Stop();
            _connectionManager.DeviceDisconnecting -= OnConnectionManagerDeviceDisconnecting;
            _connectionManager.DevicesUpdated -= OnConnectionManagerDevicesUpdated;
            _dispatcher.Detach();
            try { _shutdownCts.Cancel(); } catch { }

            SaveAllSettings();
            Logcat.Dispose();
            Console.Dispose();
            _scrcpyService.Dispose();
            _sessionManager.Dispose();
            _processRunner.StopAllManagedProcesses();
            _processRunner.Dispose();
            try { _shutdownCts.Dispose(); } catch { }
        }

        public void Dispose() { Shutdown(); }
    }
}
