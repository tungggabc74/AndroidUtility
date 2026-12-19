using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.App.ViewModels
{
    public sealed class AdbConsoleViewModel : ViewModelBase, IDisposable
    {
        private const int MaxOutputLines = 4000;

        private readonly IAdbConsoleService _consoleService;
        private readonly IDialogService _dialogService;
        private readonly UiDispatcher _dispatcher;
        private readonly Action<string> _statusCallback;

        private readonly List<string> _history = new List<string>();
        private int _historyIndex = -1;
        private string _draftInput = string.Empty;

        private AndroidDevice _activeDevice;
        private string _commandInput = string.Empty;
        private bool _isRunning;
        private string _scopeIndicatorText = "HOST SCOPE";
        private string _scopeExplanation = "Enter an ADB command. Host commands (e.g., devices, version) run on the local ADB server.";

        public ObservableCollection<ConsoleOutputEntry> OutputEntries { get; } = new ObservableCollection<ConsoleOutputEntry>();

        public IReadOnlyList<string> QuickCommands { get; } = new[]
        {
            "devices -l",
            "version",
            "shell getprop ro.product.model",
            "shell wm size",
            "shell dumpsys battery",
            "shell pm list packages -3"
        };

        public event EventHandler ScrollToEndRequested;

        public AndroidDevice ActiveDevice
        {
            get { return _activeDevice; }
            private set
            {
                if (SetProperty(ref _activeDevice, value))
                {
                    OnPropertyChanged(nameof(ActiveDeviceLabel));
                    UpdateScopePreview();
                }
            }
        }

        public string ActiveDeviceLabel
        {
            get
            {
                if (ActiveDevice == null) return "No active device selected (host commands only)";
                return ActiveDevice.DisplayName + " [" + ActiveDevice.Serial + "] — " + ActiveDevice.StateDisplay;
            }
        }

        public string CommandInput
        {
            get { return _commandInput; }
            set
            {
                if (SetProperty(ref _commandInput, value))
                {
                    UpdateScopePreview();
                    ExecuteCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool IsRunning
        {
            get { return _isRunning; }
            private set
            {
                if (SetProperty(ref _isRunning, value))
                {
                    ExecuteCommand.RaiseCanExecuteChanged();
                    CancelCommand.RaiseCanExecuteChanged();
                    RunQuickCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public string ScopeIndicatorText
        {
            get { return _scopeIndicatorText; }
            private set { SetProperty(ref _scopeIndicatorText, value); }
        }

        public string ScopeExplanation
        {
            get { return _scopeExplanation; }
            private set { SetProperty(ref _scopeExplanation, value); }
        }

        public RelayCommand ExecuteCommand { get; }
        public RelayCommand CancelCommand { get; }
        public RelayCommand ClearOutputCommand { get; }
        public RelayCommand CopyAllOutputCommand { get; }
        public AsyncRelayCommand PasteInputCommand { get; }
        public AsyncRelayCommand SaveOutputCommand { get; }
        public RelayCommand RunQuickCommand { get; }

        public AdbConsoleViewModel(
            IAdbConsoleService consoleService,
            IDialogService dialogService,
            UiDispatcher dispatcher,
            Action<string> statusCallback)
        {
            _consoleService = consoleService ?? throw new ArgumentNullException(nameof(consoleService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _statusCallback = statusCallback ?? (_ => { });

            _consoleService.OutputReceived += OnConsoleOutputReceived;
            _consoleService.CommandFinished += OnConsoleCommandFinished;

            ExecuteCommand = new RelayCommand(ExecuteCurrentInput, () => !IsRunning && !string.IsNullOrWhiteSpace(CommandInput));
            CancelCommand = new RelayCommand(CancelRunning, () => IsRunning);
            ClearOutputCommand = new RelayCommand(() => { OutputEntries.Clear(); CopyAllOutputCommand.RaiseCanExecuteChanged(); SaveOutputCommand.RaiseCanExecuteChanged(); });
            CopyAllOutputCommand = new RelayCommand(CopyAllOutput, () => OutputEntries.Count > 0);
            PasteInputCommand = new AsyncRelayCommand(PasteIntoInputAsync);
            SaveOutputCommand = new AsyncRelayCommand(SaveOutputAsync, () => OutputEntries.Count > 0);
            RunQuickCommand = new RelayCommand(ExecuteQuickCommand, _ => !IsRunning);

            AppendOutput(new ConsoleOutputEntry(
                "ADB Console ready. Launches adb.exe directly without cmd.exe. Device commands target the selected device via '-s <serial>'.",
                ConsoleEntryKind.System));
        }

        public void SetActiveDevice(AndroidDevice device) { ActiveDevice = device; }

        public void StopActiveCommandOnDeviceSwitch()
        {
            if (IsRunning)
            {
                _consoleService.CancelRunningCommand();
                IsRunning = false;
            }
        }

        public void NavigateHistoryUp()
        {
            if (_history.Count == 0) return;
            if (_historyIndex == -1)
            {
                _draftInput = CommandInput;
                _historyIndex = _history.Count - 1;
            }
            else if (_historyIndex > 0)
            {
                _historyIndex--;
            }
            CommandInput = _history[_historyIndex];
        }

        public void NavigateHistoryDown()
        {
            if (_history.Count == 0 || _historyIndex == -1) return;
            if (_historyIndex < _history.Count - 1)
            {
                _historyIndex++;
                CommandInput = _history[_historyIndex];
            }
            else
            {
                _historyIndex = -1;
                CommandInput = _draftInput;
            }
        }

        private void ExecuteQuickCommand(object param)
        {
            var cmd = param as string;
            if (string.IsNullOrWhiteSpace(cmd)) return;
            CommandInput = cmd;
            ExecuteCurrentInput();
        }

        public void ExecuteCurrentInput()
        {
            var raw = (CommandInput ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw)) return;

            if (_history.Count == 0 || !string.Equals(_history[_history.Count - 1], raw, StringComparison.Ordinal))
            {
                _history.Add(raw);
            }
            _historyIndex = -1;
            _draftInput = string.Empty;

            var serial = ActiveDevice != null && ActiveDevice.IsOnline ? ActiveDevice.Serial : string.Empty;
            var plan = _consoleService.PlanCommand(raw, serial);

            if (!plan.CanExecute)
            {
                AppendOutput(new ConsoleOutputEntry("> " + raw, ConsoleEntryKind.Command));
                AppendOutput(new ConsoleOutputEntry(
                    plan.Explanation,
                    plan.Scope == AdbCommandScope.InteractiveUnsupported ? ConsoleEntryKind.Warning : ConsoleEntryKind.StdErr));
                return;
            }

            var scopePrefix = plan.Scope == AdbCommandScope.Host ? "[HOST] " : "[DEVICE: " + plan.TargetSerial + "] ";
            AppendOutput(new ConsoleOutputEntry(scopePrefix + plan.DisplayCommand, ConsoleEntryKind.Command));
            CommandInput = string.Empty;

            try
            {
                IsRunning = true;
                _statusCallback("Running: " + plan.DisplayCommand);
                _consoleService.ExecutePlan(plan);
            }
            catch (Exception ex)
            {
                IsRunning = false;
                AppendOutput(new ConsoleOutputEntry("Error: " + ex.Message, ConsoleEntryKind.StdErr));
                _statusCallback("Console command failed: " + ex.Message);
            }
        }

        private void CancelRunning()
        {
            _consoleService.CancelRunningCommand();
            IsRunning = false;
            _statusCallback("ADB console command cancelled.");
        }

        private void CopyAllOutput()
        {
            var sb = new StringBuilder();
            foreach (var entry in OutputEntries) sb.AppendLine(entry.Text);
            _dialogService.CopyToClipboard(sb.ToString().TrimEnd());
            _statusCallback("Copied ADB console output to clipboard.");
        }

        private async Task PasteIntoInputAsync()
        {
            var clip = await _dialogService.GetClipboardTextAsync();
            if (!string.IsNullOrEmpty(clip))
            {
                var singleLine = clip.Replace("\r", " ").Replace("\n", " ").Trim();
                CommandInput = string.IsNullOrEmpty(CommandInput) ? singleLine : CommandInput + " " + singleLine;
            }
        }

        private async Task SaveOutputAsync()
        {
            var path = await _dialogService.SaveFileAsync("Save ADB Console Output", "adb_console_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), "Text Files", new[] { ".txt", ".log" });
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
                {
                    foreach (var entry in OutputEntries)
                    {
                        writer.WriteLine(entry.Timestamp.ToString("HH:mm:ss") + " " + entry.Text);
                    }
                }
                _statusCallback("Saved console output to " + path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync("Save Failed", ex.Message);
            }
        }

        private void UpdateScopePreview()
        {
            var serial = ActiveDevice != null && ActiveDevice.IsOnline ? ActiveDevice.Serial : string.Empty;
            if (string.IsNullOrWhiteSpace(CommandInput))
            {
                ScopeIndicatorText = string.IsNullOrEmpty(serial) ? "HOST SCOPE" : "DEVICE: " + serial;
                ScopeExplanation = string.IsNullOrEmpty(serial)
                    ? "Host commands run against the local ADB server. Connect and select a device for device commands."
                    : "Device commands automatically include '-s " + serial + "'. Host commands run at server level.";
                return;
            }

            var plan = _consoleService.PlanCommand(CommandInput, serial);
            switch (plan.Scope)
            {
                case AdbCommandScope.Host:
                    ScopeIndicatorText = "HOST COMMAND";
                    ScopeExplanation = plan.DisplayCommand;
                    break;
                case AdbCommandScope.Device:
                    ScopeIndicatorText = "DEVICE: " + plan.TargetSerial;
                    ScopeExplanation = plan.DisplayCommand;
                    break;
                case AdbCommandScope.InteractiveUnsupported:
                    ScopeIndicatorText = "INTERACTIVE LIMITATION";
                    ScopeExplanation = plan.Explanation;
                    break;
                default:
                    ScopeIndicatorText = "CHECK COMMAND";
                    ScopeExplanation = plan.Explanation;
                    break;
            }
        }

        private void OnConsoleOutputReceived(object sender, ConsoleOutputEntry entry)
        {
            _dispatcher.Run(() => AppendOutput(entry));
        }

        private void OnConsoleCommandFinished(object sender, ProcessExitedEventArgs e)
        {
            _dispatcher.Run(() =>
            {
                IsRunning = false;
                AppendOutput(new ConsoleOutputEntry(
                    string.Format("[Exited with code {0} in {1:0.00}s]", e.ExitCode, e.Duration.TotalSeconds),
                    e.ExitCode == 0 ? ConsoleEntryKind.System : ConsoleEntryKind.Warning));
                _statusCallback("ADB command finished (exit code " + e.ExitCode + ").");
            });
        }

        private void AppendOutput(ConsoleOutputEntry entry)
        {
            OutputEntries.Add(entry);
            while (OutputEntries.Count > MaxOutputLines) OutputEntries.RemoveAt(0);
            CopyAllOutputCommand.RaiseCanExecuteChanged();
            SaveOutputCommand.RaiseCanExecuteChanged();
            ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _consoleService.OutputReceived -= OnConsoleOutputReceived;
            _consoleService.CommandFinished -= OnConsoleCommandFinished;
            _consoleService.CancelRunningCommand();
        }
    }
}
