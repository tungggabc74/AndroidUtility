using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.App.ViewModels
{
    public sealed class MirroringViewModel : ViewModelBase
    {
        private readonly IScrcpyService _scrcpyService;
        private readonly IAdbService _adbService;
        private readonly IDialogService _dialogService;
        private readonly UiDispatcher _dispatcher;
        private readonly Action<string> _statusCallback;
        private readonly Action _saveSettingsCallback;
        private readonly Action _openSettingsCallback;

        private AndroidDevice _activeDevice;
        private ScrcpyInstallationStatus _installationStatus = new ScrcpyInstallationStatus();
        private ScrcpyLaunchOptions _options = new ScrcpyLaunchOptions();
        private bool _isMirroring;
        private string _activeMirrorTarget = string.Empty;
        private string _sessionStatusText = "Idle";
        private string _commandPreview = string.Empty;
        private string _compatibilityWarningsText = string.Empty;
        private string _selectedResolutionPreset = "Native (Default)";
        private string _selectedFpsPreset = "Default";

        public ObservableCollection<string> OutputLines { get; } = new ObservableCollection<string>();
        public IReadOnlyList<string> ResolutionPresets { get; } = new[] { "Native (Default)", "720", "1024", "1280", "1600", "1920" };
        public IReadOnlyList<string> FpsPresets { get; } = new[] { "Default", "30", "60", "90", "120" };
        public IReadOnlyList<string> OrientationPresets { get; } = new[] { "Default", "0", "90", "180", "270" };

        public AndroidDevice ActiveDevice
        {
            get { return _activeDevice; }
            private set
            {
                if (SetProperty(ref _activeDevice, value))
                {
                    OnPropertyChanged(nameof(IsDeviceOnline));
                    OnPropertyChanged(nameof(CanStartMirroring));
                    UpdateCommandPreview();
                    RaiseCommands();
                }
            }
        }

        public ScrcpyInstallationStatus InstallationStatus
        {
            get { return _installationStatus; }
            private set
            {
                if (SetProperty(ref _installationStatus, value))
                {
                    OnPropertyChanged(nameof(IsScrcpyInstalled));
                    OnPropertyChanged(nameof(CanStartMirroring));
                    UpdateCommandPreview();
                    RaiseCommands();
                }
            }
        }

        public bool IsScrcpyInstalled { get { return InstallationStatus != null && InstallationStatus.IsInstalled; } }
        public bool IsDeviceOnline { get { return ActiveDevice != null && ActiveDevice.IsOnline; } }
        public bool CanStartMirroring { get { return IsScrcpyInstalled && IsDeviceOnline && !IsMirroring; } }

        public bool IsMirroring
        {
            get { return _isMirroring; }
            private set
            {
                if (SetProperty(ref _isMirroring, value))
                {
                    OnPropertyChanged(nameof(CanStartMirroring));
                    RaiseCommands();
                }
            }
        }

        public string ActiveMirrorTarget
        {
            get { return _activeMirrorTarget; }
            private set { SetProperty(ref _activeMirrorTarget, value); }
        }

        public string SessionStatusText
        {
            get { return _sessionStatusText; }
            private set { SetProperty(ref _sessionStatusText, value); }
        }

        public string CommandPreview
        {
            get { return _commandPreview; }
            private set { SetProperty(ref _commandPreview, value); }
        }

        public string CompatibilityWarningsText
        {
            get { return _compatibilityWarningsText; }
            private set
            {
                if (SetProperty(ref _compatibilityWarningsText, value))
                {
                    OnPropertyChanged(nameof(HasCompatibilityWarnings));
                }
            }
        }

        public bool HasCompatibilityWarnings { get { return !string.IsNullOrWhiteSpace(CompatibilityWarningsText); } }

        public string WindowTitle
        {
            get { return _options.WindowTitle; }
            set { if (_options.WindowTitle != value) { _options.WindowTitle = value ?? string.Empty; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public string SelectedResolutionPreset
        {
            get { return _selectedResolutionPreset; }
            set
            {
                if (SetProperty(ref _selectedResolutionPreset, value))
                {
                    _options.MaxResolution = int.TryParse(value, out var parsed) ? (int?)parsed : null;
                    OnOptionsChanged();
                }
            }
        }

        public string SelectedFpsPreset
        {
            get { return _selectedFpsPreset; }
            set
            {
                if (SetProperty(ref _selectedFpsPreset, value))
                {
                    _options.MaxFps = int.TryParse(value, out var parsed) ? (int?)parsed : null;
                    OnOptionsChanged();
                }
            }
        }

        public string SelectedOrientation
        {
            get { return _options.Orientation; }
            set { if (_options.Orientation != value) { _options.Orientation = value ?? "Default"; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool EnableAudio
        {
            get { return _options.EnableAudio; }
            set { if (_options.EnableAudio != value) { _options.EnableAudio = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public string RecordingPath
        {
            get { return _options.RecordingPath; }
            set { if (_options.RecordingPath != value) { _options.RecordingPath = value ?? string.Empty; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool NoWindowWhenRecording
        {
            get { return _options.NoWindowWhenRecording; }
            set { if (_options.NoWindowWhenRecording != value) { _options.NoWindowWhenRecording = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool StayAwake
        {
            get { return _options.StayAwake; }
            set { if (_options.StayAwake != value) { _options.StayAwake = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool TurnScreenOff
        {
            get { return _options.TurnScreenOff; }
            set { if (_options.TurnScreenOff != value) { _options.TurnScreenOff = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool AlwaysOnTop
        {
            get { return _options.AlwaysOnTop; }
            set { if (_options.AlwaysOnTop != value) { _options.AlwaysOnTop = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool Fullscreen
        {
            get { return _options.Fullscreen; }
            set { if (_options.Fullscreen != value) { _options.Fullscreen = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool Borderless
        {
            get { return _options.Borderless; }
            set { if (_options.Borderless != value) { _options.Borderless = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public bool ReadOnly
        {
            get { return _options.ReadOnly; }
            set { if (_options.ReadOnly != value) { _options.ReadOnly = value; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public string DisplayId
        {
            get { return _options.DisplayId; }
            set { if (_options.DisplayId != value) { _options.DisplayId = value ?? string.Empty; OnPropertyChanged(); OnOptionsChanged(); } }
        }

        public AsyncRelayCommand StartMirroringCommand { get; }
        public RelayCommand StopMirroringCommand { get; }
        public AsyncRelayCommand BrowseRecordingPathCommand { get; }
        public RelayCommand ClearRecordingPathCommand { get; }
        public RelayCommand OpenScrcpySettingsCommand { get; }
        public RelayCommand ClearOutputCommand { get; }
        public RelayCommand CopyOutputCommand { get; }

        public MirroringViewModel(
            IScrcpyService scrcpyService,
            IAdbService adbService,
            IDialogService dialogService,
            UiDispatcher dispatcher,
            Action<string> statusCallback,
            Action saveSettingsCallback,
            Action openSettingsCallback)
        {
            _scrcpyService = scrcpyService ?? throw new ArgumentNullException(nameof(scrcpyService));
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _statusCallback = statusCallback ?? (_ => { });
            _saveSettingsCallback = saveSettingsCallback ?? (() => { });
            _openSettingsCallback = openSettingsCallback ?? (() => { });

            _scrcpyService.SessionOutputReceived += OnSessionOutputReceived;
            _scrcpyService.SessionExited += OnSessionExited;

            StartMirroringCommand = new AsyncRelayCommand(StartMirroringAsync, () => CanStartMirroring);
            StopMirroringCommand = new RelayCommand(StopMirroring, () => IsMirroring);
            BrowseRecordingPathCommand = new AsyncRelayCommand(BrowseRecordingPathAsync);
            ClearRecordingPathCommand = new RelayCommand(() => RecordingPath = string.Empty);
            OpenScrcpySettingsCommand = new RelayCommand(() => _openSettingsCallback());
            ClearOutputCommand = new RelayCommand(() => OutputLines.Clear());
            CopyOutputCommand = new RelayCommand(CopyOutput, () => OutputLines.Count > 0);
        }

        public void LoadOptions(ScrcpyLaunchOptions options)
        {
            _options = options ?? new ScrcpyLaunchOptions();
            _selectedResolutionPreset = _options.MaxResolution.HasValue ? _options.MaxResolution.Value.ToString() : "Native (Default)";
            _selectedFpsPreset = _options.MaxFps.HasValue ? _options.MaxFps.Value.ToString() : "Default";

            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(SelectedResolutionPreset));
            OnPropertyChanged(nameof(SelectedFpsPreset));
            OnPropertyChanged(nameof(SelectedOrientation));
            OnPropertyChanged(nameof(EnableAudio));
            OnPropertyChanged(nameof(RecordingPath));
            OnPropertyChanged(nameof(NoWindowWhenRecording));
            OnPropertyChanged(nameof(StayAwake));
            OnPropertyChanged(nameof(TurnScreenOff));
            OnPropertyChanged(nameof(AlwaysOnTop));
            OnPropertyChanged(nameof(Fullscreen));
            OnPropertyChanged(nameof(Borderless));
            OnPropertyChanged(nameof(ReadOnly));
            OnPropertyChanged(nameof(DisplayId));
            UpdateCommandPreview();
        }

        public ScrcpyLaunchOptions GetOptionsSnapshot() { return _options.Clone(); }
        public void UpdateInstallationStatus(ScrcpyInstallationStatus status) { InstallationStatus = status ?? new ScrcpyInstallationStatus(); }
        public void SetActiveDevice(AndroidDevice device) { ActiveDevice = device; }

        public void StopIfTargetingDevice(string serial)
        {
            if (IsMirroring && !string.IsNullOrWhiteSpace(serial) &&
                string.Equals(_scrcpyService.ActiveMirrorSerial, serial, StringComparison.OrdinalIgnoreCase))
            {
                StopMirroring();
            }
        }

        public async Task StartMirroringAsync()
        {
            if (!IsScrcpyInstalled)
            {
                await _dialogService.ShowInfoAsync(
                    "scrcpy Not Configured",
                    "Import an official Windows scrcpy ZIP archive or select an existing scrcpy.exe in Settings first.");
                _openSettingsCallback();
                return;
            }

            if (ActiveDevice == null || !ActiveDevice.IsOnline)
            {
                await _dialogService.ShowErrorAsync("No Connected Device", "Select a connected Android device before mirroring.");
                return;
            }

            try
            {
                OutputLines.Clear();
                var effectiveOptions = _options.Clone();
                if (string.IsNullOrWhiteSpace(effectiveOptions.WindowTitle))
                {
                    effectiveOptions.WindowTitle = ActiveDevice.DisplayName + " (" + ActiveDevice.Serial + ")";
                }

                var cmd = _scrcpyService.StartMirroring(
                    ActiveDevice.Serial,
                    InstallationStatus,
                    effectiveOptions,
                    _adbService.ResolvedAdbPath);

                IsMirroring = true;
                ActiveMirrorTarget = ActiveDevice.DisplayName + " (" + ActiveDevice.Serial + ")";
                SessionStatusText = "Running (PID " + (_scrcpyService.ActiveProcessId?.ToString() ?? "?") + ")";

                OutputLines.Add("[Android Utility] Launched: " + cmd.DisplayCommand);
                if (!string.IsNullOrWhiteSpace(_adbService.ResolvedAdbPath))
                {
                    OutputLines.Add("[Android Utility] Using ADB: " + _adbService.ResolvedAdbPath);
                }

                foreach (var warn in cmd.Warnings)
                {
                    OutputLines.Add("[Warning] " + warn);
                }

                _statusCallback("Mirroring " + ActiveMirrorTarget + " via scrcpy.");
            }
            catch (Exception ex)
            {
                IsMirroring = false;
                SessionStatusText = "Failed";
                OutputLines.Add("[Error] " + ex.Message);
                _statusCallback("Failed to start scrcpy: " + ex.Message);
                await _dialogService.ShowErrorAsync("scrcpy Launch Failed", ex.Message);
            }
        }

        public void StopMirroring()
        {
            if (!IsMirroring) return;

            _scrcpyService.StopMirroring();
            IsMirroring = false;
            SessionStatusText = "Stopped";
            OutputLines.Add("[Android Utility] scrcpy session stopped.");
            _statusCallback("Stopped scrcpy mirroring session.");
        }

        private void OnSessionOutputReceived(object sender, ProcessOutputEventArgs e)
        {
            _dispatcher.Run(() =>
            {
                if (OutputLines.Count > 500) OutputLines.RemoveAt(0);
                OutputLines.Add(e.Line);
                CopyOutputCommand.RaiseCanExecuteChanged();
            });
        }

        private void OnSessionExited(object sender, ProcessExitedEventArgs e)
        {
            _dispatcher.Run(() =>
            {
                IsMirroring = false;
                SessionStatusText = e.ExitCode == 0
                    ? "Exited cleanly (" + e.Duration.ToString(@"hh\:mm\:ss") + ")"
                    : "Exited with code " + e.ExitCode;
                OutputLines.Add("[Android Utility] scrcpy exited with code " + e.ExitCode + ".");
                _statusCallback("scrcpy session ended (exit code " + e.ExitCode + ").");
            });
        }

        private async Task BrowseRecordingPathAsync()
        {
            var defaultName = "scrcpy_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var path = await _dialogService.SaveFileAsync("Choose Recording Destination", defaultName, "Video Files", new[] { ".mp4", ".mkv" });
            if (!string.IsNullOrWhiteSpace(path))
            {
                RecordingPath = path;
            }
        }

        private void CopyOutput()
        {
            var sb = new StringBuilder();
            foreach (var line in OutputLines) sb.AppendLine(line);
            _dialogService.CopyToClipboard(sb.ToString());
            _statusCallback("Copied scrcpy output to clipboard.");
        }

        private void OnOptionsChanged()
        {
            UpdateCommandPreview();
            _saveSettingsCallback();
        }

        private void UpdateCommandPreview()
        {
            var serial = ActiveDevice != null ? ActiveDevice.Serial : "<selected-device>";
            var previewOpts = _options.Clone();
            if (string.IsNullOrWhiteSpace(previewOpts.WindowTitle) && ActiveDevice != null)
            {
                previewOpts.WindowTitle = ActiveDevice.DisplayName + " (" + ActiveDevice.Serial + ")";
            }

            var build = _scrcpyService.BuildLaunchCommand(serial, previewOpts, InstallationStatus?.Capabilities);
            CommandPreview = build.DisplayCommand;
            CompatibilityWarningsText = build.Warnings.Count > 0
                ? string.Join(Environment.NewLine, build.Warnings.Select(w => "• " + w))
                : string.Empty;
        }

        private void RaiseCommands()
        {
            StartMirroringCommand?.RaiseCanExecuteChanged();
            StopMirroringCommand?.RaiseCanExecuteChanged();
            CopyOutputCommand?.RaiseCanExecuteChanged();
        }
    }
}
