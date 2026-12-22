using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.App.ViewModels
{
    public sealed class DashboardViewModel : ViewModelBase
    {
        private readonly IDeviceInfoService _deviceInfoService;
        private readonly IDeviceDiscoveryService _discoveryService;
        private readonly DeviceSessionManager _sessionManager;
        private readonly IDialogService _dialogService;
        private readonly Action<string> _statusCallback;
        private readonly Action<NavigationSection> _navigateCallback;
        private readonly Action _mirrorAction;

        private AndroidDevice _activeDevice;
        private DeviceFullInfo _deviceInfo;
        private bool _isLoading;
        private string _errorMessage = string.Empty;
        private string _lastUpdatedText = "Not loaded";

        public ObservableCollection<StorageVolumeInfo> StorageVolumes { get; } = new ObservableCollection<StorageVolumeInfo>();

        public AndroidDevice ActiveDevice
        {
            get { return _activeDevice; }
            private set
            {
                if (SetProperty(ref _activeDevice, value))
                {
                    OnPropertyChanged(nameof(HasActiveDevice));
                    OnPropertyChanged(nameof(IsDeviceOnline));
                    OnPropertyChanged(nameof(ShowOfflineGuidance));
                    RaiseCommands();
                }
            }
        }

        public DeviceFullInfo DeviceInfo
        {
            get { return _deviceInfo; }
            private set
            {
                if (SetProperty(ref _deviceInfo, value))
                {
                    OnPropertyChanged(nameof(HasDeviceInfo));
                    OnPropertyChanged(nameof(PrimaryStorage));
                    OnPropertyChanged(nameof(MemoryUsagePercent));
                    OnPropertyChanged(nameof(BatteryLevelPercent));
                    RaiseCommands();
                }
            }
        }

        public bool IsLoading
        {
            get { return _isLoading; }
            private set
            {
                if (SetProperty(ref _isLoading, value))
                {
                    RaiseCommands();
                }
            }
        }

        public string ErrorMessage
        {
            get { return _errorMessage; }
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(HasError));
                }
            }
        }

        public bool HasError { get { return !string.IsNullOrWhiteSpace(ErrorMessage); } }
        public bool HasActiveDevice { get { return ActiveDevice != null; } }
        public bool IsDeviceOnline { get { return ActiveDevice != null && ActiveDevice.IsOnline; } }
        public bool ShowOfflineGuidance { get { return ActiveDevice != null && !ActiveDevice.IsOnline; } }
        public bool HasDeviceInfo { get { return DeviceInfo != null; } }
        public StorageVolumeInfo PrimaryStorage { get { return StorageVolumes.FirstOrDefault(); } }
        public double MemoryUsagePercent { get { return DeviceInfo?.Memory.UsagePercent ?? 0; } }
        public int BatteryLevelPercent { get { return DeviceInfo?.Battery.LevelPercent ?? 0; } }

        public string LastUpdatedText
        {
            get { return _lastUpdatedText; }
            private set { SetProperty(ref _lastUpdatedText, value); }
        }

        public AsyncRelayCommand RefreshCommand { get; }
        public RelayCommand CopyFullReportCommand { get; }
        public RelayCommand CopySectionCommand { get; }
        public RelayCommand CopyValueCommand { get; }
        public RelayCommand OpenLogcatCommand { get; }
        public RelayCommand OpenConsoleCommand { get; }
        public RelayCommand OpenAppsCommand { get; }
        public RelayCommand OpenDeviceInfoCommand { get; }
        public RelayCommand QuickMirrorCommand { get; }
        public AsyncRelayCommand EnableWirelessTcpIpCommand { get; }
        public AsyncRelayCommand EditDisplayCommand { get; }
        public AsyncRelayCommand EditDeviceNameCommand { get; }

        public DashboardViewModel(
            IDeviceInfoService deviceInfoService,
            IDeviceDiscoveryService discoveryService,
            DeviceSessionManager sessionManager,
            IDialogService dialogService,
            Action<string> statusCallback,
            Action<NavigationSection> navigateCallback,
            Action mirrorAction)
        {
            _deviceInfoService = deviceInfoService ?? throw new ArgumentNullException(nameof(deviceInfoService));
            _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
            _sessionManager = sessionManager ?? throw new ArgumentNullException(nameof(sessionManager));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _statusCallback = statusCallback ?? (_ => { });
            _navigateCallback = navigateCallback ?? (_ => { });
            _mirrorAction = mirrorAction ?? (() => { });

            RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => IsDeviceOnline && !IsLoading);
            CopyFullReportCommand = new RelayCommand(CopyFullReport, () => HasDeviceInfo);
            CopySectionCommand = new RelayCommand(CopySection, _ => HasDeviceInfo);
            CopyValueCommand = new RelayCommand(CopyValue);
            OpenLogcatCommand = new RelayCommand(() => _navigateCallback(NavigationSection.Logcat));
            OpenConsoleCommand = new RelayCommand(() => _navigateCallback(NavigationSection.Console));
            OpenAppsCommand = new RelayCommand(() => _navigateCallback(NavigationSection.Applications));
            OpenDeviceInfoCommand = new RelayCommand(() => _navigateCallback(NavigationSection.DeviceInfo));
            QuickMirrorCommand = new RelayCommand(() => _mirrorAction(), () => IsDeviceOnline);
            EnableWirelessTcpIpCommand = new AsyncRelayCommand(EnableTcpIpAsync, () => IsDeviceOnline && !IsLoading);
            EditDisplayCommand = new AsyncRelayCommand(EditDisplayAsync, () => IsDeviceOnline && HasDeviceInfo && !IsLoading);
            EditDeviceNameCommand = new AsyncRelayCommand(EditDeviceNameAsync, () => IsDeviceOnline && HasDeviceInfo && !IsLoading);
        }

        public void ClearForSessionChange(AndroidDevice newDevice)
        {
            ActiveDevice = newDevice;
            DeviceInfo = null;
            StorageVolumes.Clear();
            ErrorMessage = string.Empty;
            LastUpdatedText = "Not loaded";
            IsLoading = false;
        }

        public void UpdateDeviceMetadata(AndroidDevice updatedDevice)
        {
            ActiveDevice = updatedDevice;
        }

        public async Task RefreshAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline)
            {
                return;
            }

            var targetSerial = session.Serial;
            var generation = session.Generation;

            IsLoading = true;
            ErrorMessage = string.Empty;
            _statusCallback("Loading device information for " + targetSerial + "...");

            try
            {
                var info = await _deviceInfoService.GetDeviceInfoAsync(targetSerial, session.CancellationToken);
                if (!_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    return;
                }

                DeviceInfo = info;
                StorageVolumes.Clear();
                foreach (var vol in info.StorageVolumes)
                {
                    StorageVolumes.Add(vol);
                }
                OnPropertyChanged(nameof(PrimaryStorage));

                LastUpdatedText = "Updated " + info.CollectedAt.ToString("HH:mm:ss");
                _statusCallback("Device information loaded for " + session.Device.DisplayName + ".");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    ErrorMessage = ex.Message;
                    _statusCallback("Failed to load device information: " + ex.Message);
                }
            }
            finally
            {
                if (_sessionManager.IsCurrentSession(generation, targetSerial))
                {
                    IsLoading = false;
                }
            }
        }

        private async Task EnableTcpIpAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline)
            {
                return;
            }

            _statusCallback("Enabling ADB TCP/IP mode on port 5555 for " + session.Serial + "...");
            var res = await _discoveryService.EnableTcpIpAsync(session.Serial, 5555, session.CancellationToken);
            if (res.IsSuccess)
            {
                _statusCallback("ADB TCP/IP enabled on port 5555.");
                await _dialogService.ShowInfoAsync(
                    "Wireless ADB Ready",
                    "ADB over TCP/IP has been enabled on port 5555 for " + session.Device.DisplayName + ".\n\n" +
                    "Use 'Connect Wi-Fi' in the top bar with <device-ip>:5555 to connect wirelessly.");
            }
            else
            {
                _statusCallback("Failed to enable TCP/IP: " + res.CombinedError);
                await _dialogService.ShowErrorAsync("Wireless ADB Error", res.CombinedError);
            }
        }

        private async Task EditDisplayAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline || DeviceInfo == null) return;

            var edit = await _dialogService.PromptDisplayEditAsync(DeviceInfo.Display);
            if (edit == null || !edit.ApplyRequested) return;

            var messages = new System.Collections.Generic.List<string>();
            var hadError = false;

            IsLoading = true;
            try
            {
                if (edit.ResetResolution)
                {
                    var r = await _deviceInfoService.ResetDisplayResolutionAsync(session.Serial, session.CancellationToken);
                    messages.Add(r.Success ? r.Summary : r.Details);
                    if (!r.Success) hadError = true;
                }
                else if (edit.Width.HasValue && edit.Height.HasValue &&
                         (edit.Width != DeviceInfo.Display.EffectiveWidth || edit.Height != DeviceInfo.Display.EffectiveHeight))
                {
                    var r = await _deviceInfoService.SetDisplayResolutionAsync(session.Serial, edit.Width.Value, edit.Height.Value, session.CancellationToken);
                    messages.Add(r.Success ? r.Summary : r.Details);
                    if (!r.Success) hadError = true;
                }

                if (edit.ResetDensity)
                {
                    var r = await _deviceInfoService.ResetDisplayDensityAsync(session.Serial, session.CancellationToken);
                    messages.Add(r.Success ? r.Summary : r.Details);
                    if (!r.Success) hadError = true;
                }
                else if (edit.DensityDpi.HasValue && edit.DensityDpi != DeviceInfo.Display.EffectiveDensity)
                {
                    var r = await _deviceInfoService.SetDisplayDensityAsync(session.Serial, edit.DensityDpi.Value, session.CancellationToken);
                    messages.Add(r.Success ? r.Summary : r.Details);
                    if (!r.Success) hadError = true;
                }
            }
            finally
            {
                IsLoading = false;
            }

            if (messages.Count > 0)
            {
                var summary = string.Join(" ", messages);
                _statusCallback(summary);
                if (hadError)
                {
                    await _dialogService.ShowErrorAsync("Display Update", summary);
                }
                await RefreshAsync();
            }
        }

        private async Task EditDeviceNameAsync()
        {
            var session = _sessionManager.CurrentSession;
            if (session.Device == null || !session.Device.IsOnline || DeviceInfo == null) return;

            var initial = DeviceInfo.Device.DeviceName != AppConstants.Unavailable
                ? DeviceInfo.Device.DeviceName
                : DeviceInfo.Device.Model;

            var newName = await _dialogService.PromptTextAsync(
                "Edit Device Name",
                "Update the Android device_name global setting for " + session.Device.DisplayName + ":",
                "My Android Device",
                "Save",
                initial);

            if (string.IsNullOrWhiteSpace(newName)) return;

            IsLoading = true;
            AppOperationResult res;
            try
            {
                res = await _deviceInfoService.SetDeviceNameAsync(session.Serial, newName, session.CancellationToken);
            }
            finally
            {
                IsLoading = false;
            }

            _statusCallback(res.Success ? res.Summary : res.Details);
            if (!res.Success)
            {
                await _dialogService.ShowErrorAsync("Edit Device Name Failed", res.Details);
                return;
            }

            await RefreshAsync();
        }

        private void CopyFullReport()
        {
            if (DeviceInfo == null) return;
            _dialogService.CopyToClipboard(DeviceInfo.ToFormattedReport());
            _statusCallback("Copied full device report to clipboard.");
        }

        private void CopySection(object param)
        {
            if (DeviceInfo == null) return;
            var section = (param as string ?? string.Empty).Trim();
            var sb = new StringBuilder();

            switch (section)
            {
                case "Device":
                    sb.AppendLine("Manufacturer: " + DeviceInfo.Device.Manufacturer);
                    sb.AppendLine("Brand: " + DeviceInfo.Device.Brand);
                    sb.AppendLine("Model: " + DeviceInfo.Device.Model);
                    sb.AppendLine("Product Name: " + DeviceInfo.Device.ProductName);
                    sb.AppendLine("Device Codename: " + DeviceInfo.Device.DeviceCodename);
                    sb.AppendLine("Hardware Platform: " + DeviceInfo.Device.HardwarePlatform);
                    sb.AppendLine("Serial Number: " + DeviceInfo.Device.SerialNumber);
                    sb.AppendLine("Build Information: " + DeviceInfo.Device.BuildInformation);
                    break;
                case "Android":
                    sb.AppendLine("Android Version: " + DeviceInfo.Android.AndroidVersion);
                    sb.AppendLine("API Level: " + DeviceInfo.Android.ApiLevelText);
                    sb.AppendLine("Build ID: " + DeviceInfo.Android.BuildId);
                    sb.AppendLine("Build Fingerprint: " + DeviceInfo.Android.BuildFingerprint);
                    sb.AppendLine("Build Date: " + DeviceInfo.Android.BuildDate);
                    sb.AppendLine("Security Patch Date: " + DeviceInfo.Android.SecurityPatchDate);
                    sb.AppendLine("Supported ABIs: " + DeviceInfo.Android.SupportedAbis);
                    break;
                case "CPU":
                    sb.AppendLine("Architecture: " + DeviceInfo.Cpu.Architecture);
                    sb.AppendLine("Processor Info: " + DeviceInfo.Cpu.ProcessorInfo);
                    sb.AppendLine("Core Count: " + DeviceInfo.Cpu.CoreCount);
                    sb.AppendLine("CPU Frequency Info: " + DeviceInfo.Cpu.FrequencyInfo);
                    sb.AppendLine("Supported Instruction Architectures: " + DeviceInfo.Cpu.SupportedInstructionArchitectures);
                    break;
                case "GPU":
                    sb.AppendLine("Vendor: " + DeviceInfo.Gpu.Vendor);
                    sb.AppendLine("Renderer: " + DeviceInfo.Gpu.Renderer);
                    sb.AppendLine("OpenGL ES Version: " + DeviceInfo.Gpu.OpenGlEsVersion);
                    sb.AppendLine("Additional Graphics Info: " + DeviceInfo.Gpu.AdditionalGraphicsInfo);
                    break;
                case "Memory":
                    sb.AppendLine("Total RAM: " + DeviceInfo.Memory.TotalRamDisplay);
                    sb.AppendLine("Available RAM: " + DeviceInfo.Memory.AvailableRamDisplay);
                    sb.AppendLine("Memory Usage: " + DeviceInfo.Memory.MemoryUsageDisplay);
                    sb.AppendLine("Swap: " + DeviceInfo.Memory.SwapDisplay);
                    break;
                case "Storage":
                    foreach (var v in DeviceInfo.StorageVolumes)
                    {
                        sb.AppendLine(v.Label + " (" + v.MountPoint + "): " + v.UsageSummary);
                    }
                    break;
                case "Display":
                    sb.AppendLine("Screen Resolution: " + DeviceInfo.Display.ScreenResolution);
                    sb.AppendLine("Display Density: " + DeviceInfo.Display.DisplayDensity);
                    sb.AppendLine("Refresh Rate: " + DeviceInfo.Display.RefreshRate);
                    break;
                case "Battery":
                    sb.AppendLine("Level: " + DeviceInfo.Battery.LevelDisplay);
                    sb.AppendLine("Charging State: " + DeviceInfo.Battery.ChargingState);
                    sb.AppendLine("Power Source: " + DeviceInfo.Battery.PowerSource);
                    sb.AppendLine("Temperature: " + DeviceInfo.Battery.Temperature);
                    sb.AppendLine("Voltage: " + DeviceInfo.Battery.Voltage);
                    sb.AppendLine("Health: " + DeviceInfo.Battery.Health);
                    sb.AppendLine("Technology: " + DeviceInfo.Battery.Technology);
                    break;
                default:
                    sb.Append(DeviceInfo.ToFormattedReport());
                    break;
            }

            _dialogService.CopyToClipboard(sb.ToString().TrimEnd());
            _statusCallback("Copied " + section + " information to clipboard.");
        }

        private void CopyValue(object param)
        {
            var text = param as string;
            if (!string.IsNullOrWhiteSpace(text))
            {
                _dialogService.CopyToClipboard(text);
                _statusCallback("Copied to clipboard.");
            }
        }

        private void RaiseCommands()
        {
            RefreshCommand?.RaiseCanExecuteChanged();
            CopyFullReportCommand?.RaiseCanExecuteChanged();
            CopySectionCommand?.RaiseCanExecuteChanged();
            QuickMirrorCommand?.RaiseCanExecuteChanged();
            EnableWirelessTcpIpCommand?.RaiseCanExecuteChanged();
            EditDisplayCommand?.RaiseCanExecuteChanged();
            EditDeviceNameCommand?.RaiseCanExecuteChanged();
        }
    }
}
