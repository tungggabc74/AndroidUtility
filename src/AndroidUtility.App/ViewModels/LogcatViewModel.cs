using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using Microsoft.UI.Dispatching;

namespace AndroidUtility.App.ViewModels
{
    public sealed class LogcatViewModel : ViewModelBase, IDisposable
    {
        private const int MaxBatchPerTick = 400;

        private readonly ILogcatService _logcatService;
        private readonly IDialogService _dialogService;
        private readonly UiDispatcher _dispatcher;
        private readonly Action<string> _statusCallback;
        private readonly Action _saveSettingsCallback;

        private readonly ConcurrentQueue<LogcatEntry> _incomingQueue = new ConcurrentQueue<LogcatEntry>();
        private readonly Queue<LogcatEntry> _pausedBuffer = new Queue<LogcatEntry>();
        private readonly LinkedList<LogcatEntry> _retainedEntries = new LinkedList<LogcatEntry>();
        private DispatcherQueueTimer _drainTimer;
        private DispatcherQueueTimer _processRefreshTimer;

        private AndroidDevice _activeDevice;
        private bool _isStreaming;
        private bool _isPaused;
        private bool _autoScroll = true;
        private int _maxEntries = 10000;
        private string _searchText = string.Empty;
        private bool _caseSensitive;
        private LogcatLevel _minimumLevel = LogcatLevel.Verbose;
        private string _tagFilter = string.Empty;
        private string _pidFilter = string.Empty;
        private string _packageFilter = string.Empty;
        private string _errorMessage = string.Empty;
        private int _pausedCount;

        public ObservableCollection<LogcatEntry> DisplayedEntries { get; } = new ObservableCollection<LogcatEntry>();
        public ObservableCollection<string> KnownPackages { get; } = new ObservableCollection<string>();

        public IReadOnlyList<LogcatLevel> AvailableLevels { get; } = new[]
        {
            LogcatLevel.Verbose,
            LogcatLevel.Debug,
            LogcatLevel.Info,
            LogcatLevel.Warning,
            LogcatLevel.Error,
            LogcatLevel.Fatal
        };

        public event EventHandler ScrollToEndRequested;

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

        public bool IsStreaming
        {
            get { return _isStreaming; }
            private set
            {
                if (SetProperty(ref _isStreaming, value))
                {
                    OnPropertyChanged(nameof(StreamStatusText));
                    RaiseCommands();
                }
            }
        }

        public bool IsPaused
        {
            get { return _isPaused; }
            private set
            {
                if (SetProperty(ref _isPaused, value))
                {
                    OnPropertyChanged(nameof(StreamStatusText));
                    OnPropertyChanged(nameof(PauseResumeLabel));
                    RaiseCommands();
                }
            }
        }

        public string PauseResumeLabel { get { return IsPaused ? "Resume" : "Pause"; } }

        public string StreamStatusText
        {
            get
            {
                if (!IsStreaming) return "Stopped";
                return IsPaused ? "Paused (" + PausedCount + " buffered)" : "Streaming";
            }
        }

        public int PausedCount
        {
            get { return _pausedCount; }
            private set
            {
                if (SetProperty(ref _pausedCount, value))
                {
                    OnPropertyChanged(nameof(StreamStatusText));
                }
            }
        }

        public bool AutoScroll
        {
            get { return _autoScroll; }
            set
            {
                if (SetProperty(ref _autoScroll, value))
                {
                    _saveSettingsCallback();
                }
            }
        }

        public int MaxEntries
        {
            get { return _maxEntries; }
            set
            {
                var clamped = Math.Max(500, Math.Min(200000, value));
                if (SetProperty(ref _maxEntries, clamped))
                {
                    TrimRetainedToLimit();
                    OnPropertyChanged(nameof(EntryCountSummary));
                }
            }
        }

        public string SearchText
        {
            get { return _searchText; }
            set { if (SetProperty(ref _searchText, value)) RebuildFilteredView(); }
        }

        public bool CaseSensitive
        {
            get { return _caseSensitive; }
            set { if (SetProperty(ref _caseSensitive, value)) RebuildFilteredView(); }
        }

        public LogcatLevel MinimumLevel
        {
            get { return _minimumLevel; }
            set
            {
                if (SetProperty(ref _minimumLevel, value))
                {
                    RebuildFilteredView();
                    _saveSettingsCallback();
                }
            }
        }

        public string TagFilter
        {
            get { return _tagFilter; }
            set { if (SetProperty(ref _tagFilter, value)) RebuildFilteredView(); }
        }

        public string PidFilter
        {
            get { return _pidFilter; }
            set { if (SetProperty(ref _pidFilter, value)) RebuildFilteredView(); }
        }

        public string PackageFilter
        {
            get { return _packageFilter; }
            set { if (SetProperty(ref _packageFilter, value)) RebuildFilteredView(); }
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

        public string EntryCountSummary
        {
            get
            {
                return string.Format("Showing {0:N0} of {1:N0} retained (max {2:N0})",
                    DisplayedEntries.Count, _retainedEntries.Count, MaxEntries);
            }
        }

        public RelayCommand StartCommand { get; }
        public RelayCommand StopCommand { get; }
        public RelayCommand TogglePauseCommand { get; }
        public RelayCommand ClearDisplayCommand { get; }
        public RelayCommand ClearFiltersCommand { get; }
        public AsyncRelayCommand ExportCommand { get; }

        public LogcatViewModel(
            ILogcatService logcatService,
            IDialogService dialogService,
            UiDispatcher dispatcher,
            Action<string> statusCallback,
            Action saveSettingsCallback)
        {
            _logcatService = logcatService ?? throw new ArgumentNullException(nameof(logcatService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _statusCallback = statusCallback ?? (_ => { });
            _saveSettingsCallback = saveSettingsCallback ?? (() => { });

            _logcatService.EntryReceived += OnEntryReceived;
            _logcatService.ErrorOccurred += OnErrorOccurred;
            _logcatService.StreamStopped += OnStreamStopped;

            StartCommand = new RelayCommand(StartStreaming, () => IsDeviceOnline && !IsStreaming);
            StopCommand = new RelayCommand(StopStreaming, () => IsStreaming);
            TogglePauseCommand = new RelayCommand(TogglePause, () => IsStreaming);
            ClearDisplayCommand = new RelayCommand(ClearDisplayedEntries);
            ClearFiltersCommand = new RelayCommand(ClearFilters);
            ExportCommand = new AsyncRelayCommand(ExportDisplayedLogsAsync, () => DisplayedEntries.Count > 0);
        }

        public void AttachDispatcher(DispatcherQueue queue)
        {
            if (queue == null) return;
            _drainTimer = queue.CreateTimer();
            _drainTimer.Interval = TimeSpan.FromMilliseconds(85);
            _drainTimer.Tick += (s, e) => OnDrainTimerTick();

            _processRefreshTimer = queue.CreateTimer();
            _processRefreshTimer.Interval = TimeSpan.FromSeconds(8);
            _processRefreshTimer.Tick += async (s, e) => await RefreshProcessMapAsync();
        }

        public void ApplySettings(AppSettings settings)
        {
            if (settings == null) return;
            _maxEntries = settings.LogcatMaxEntries;
            _autoScroll = settings.LogcatAutoScroll;
            _minimumLevel = settings.LogcatDefaultMinLevel;
            OnPropertyChanged(nameof(MaxEntries));
            OnPropertyChanged(nameof(AutoScroll));
            OnPropertyChanged(nameof(MinimumLevel));
            OnPropertyChanged(nameof(EntryCountSummary));
        }

        public void StopAndClearForSessionChange(AndroidDevice newDevice)
        {
            StopStreaming();
            ClearDisplayedEntries();
            KnownPackages.Clear();
            ErrorMessage = string.Empty;
            ActiveDevice = newDevice;
        }

        public void StopIfTargetingDevice(string serial)
        {
            if (IsStreaming && !string.IsNullOrWhiteSpace(serial) &&
                string.Equals(_logcatService.ActiveSerial, serial, StringComparison.OrdinalIgnoreCase))
            {
                StopStreaming();
            }
        }

        public void UpdateDeviceMetadata(AndroidDevice updatedDevice)
        {
            ActiveDevice = updatedDevice;
        }

        public async void StartStreaming()
        {
            if (ActiveDevice == null || !ActiveDevice.IsOnline) return;

            ErrorMessage = string.Empty;
            IsPaused = false;
            PausedCount = 0;
            _pausedBuffer.Clear();
            while (_incomingQueue.TryDequeue(out _)) { }

            var serial = ActiveDevice.Serial;
            try
            {
                await RefreshProcessMapAsync();
                if (ActiveDevice == null || !string.Equals(ActiveDevice.Serial, serial, StringComparison.Ordinal))
                {
                    return;
                }

                _logcatService.Start(serial);
                IsStreaming = true;
                _drainTimer?.Start();
                _processRefreshTimer?.Start();
                _statusCallback("Started live Logcat stream for " + ActiveDevice.DisplayName + ".");
            }
            catch (Exception ex)
            {
                IsStreaming = false;
                ErrorMessage = ex.Message;
                _statusCallback("Failed to start Logcat: " + ex.Message);
            }
        }

        public void StopStreaming()
        {
            _drainTimer?.Stop();
            _processRefreshTimer?.Stop();
            _logcatService.Stop();
            IsStreaming = false;
            IsPaused = false;
            PausedCount = 0;
            _pausedBuffer.Clear();
            while (_incomingQueue.TryDequeue(out _)) { }
        }

        private void TogglePause()
        {
            if (!IsStreaming) return;
            IsPaused = !IsPaused;

            if (!IsPaused && _pausedBuffer.Count > 0)
            {
                var filter = BuildCurrentFilter();
                var addedAny = false;
                while (_pausedBuffer.Count > 0)
                {
                    if (AppendEntryCore(_pausedBuffer.Dequeue(), filter))
                    {
                        addedAny = true;
                    }
                }

                PausedCount = 0;
                OnPropertyChanged(nameof(EntryCountSummary));
                ExportCommand.RaiseCanExecuteChanged();
                if (addedAny && AutoScroll) ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public void ClearDisplayedEntries()
        {
            _retainedEntries.Clear();
            _pausedBuffer.Clear();
            DisplayedEntries.Clear();
            PausedCount = 0;
            OnPropertyChanged(nameof(EntryCountSummary));
            ExportCommand.RaiseCanExecuteChanged();
        }

        private void ClearFilters()
        {
            _searchText = string.Empty;
            _tagFilter = string.Empty;
            _pidFilter = string.Empty;
            _packageFilter = string.Empty;
            _minimumLevel = LogcatLevel.Verbose;
            _caseSensitive = false;

            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(TagFilter));
            OnPropertyChanged(nameof(PidFilter));
            OnPropertyChanged(nameof(PackageFilter));
            OnPropertyChanged(nameof(MinimumLevel));
            OnPropertyChanged(nameof(CaseSensitive));
            RebuildFilteredView();
        }

        public void CopySelectedEntries(IList selectedItems)
        {
            if (selectedItems == null || selectedItems.Count == 0) return;

            var sb = new StringBuilder();
            foreach (var item in selectedItems)
            {
                if (item is LogcatEntry entry)
                {
                    sb.AppendLine(entry.FormatForExport());
                }
            }

            if (sb.Length > 0)
            {
                _dialogService.CopyToClipboard(sb.ToString().TrimEnd());
                _statusCallback("Copied " + selectedItems.Count + " log entries to clipboard.");
            }
        }

        private async Task ExportDisplayedLogsAsync()
        {
            if (DisplayedEntries.Count == 0) return;

            var serialPart = ActiveDevice != null ? ActiveDevice.Serial.Replace(':', '_') : "device";
            var defaultName = "logcat_" + serialPart + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var path = await _dialogService.SaveFileAsync("Export Displayed Logcat Entries", defaultName, "Text Files", new[] { ".txt", ".log" });
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
                {
                    foreach (var entry in DisplayedEntries)
                    {
                        writer.WriteLine(entry.FormatForExport());
                    }
                }
                _statusCallback("Exported " + DisplayedEntries.Count + " log entries to " + path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync("Export Failed", ex.Message);
            }
        }

        private async Task RefreshProcessMapAsync()
        {
            var dev = ActiveDevice;
            if (dev == null || !dev.IsOnline) return;

            try
            {
                var map = await _logcatService.GetProcessMapAsync(dev.Serial, CancellationToken.None);
                if (ActiveDevice == null || !string.Equals(ActiveDevice.Serial, dev.Serial, StringComparison.Ordinal)) return;

                var packages = map.Values
                    .Where(v => !string.IsNullOrWhiteSpace(v) && v.Contains("."))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                KnownPackages.Clear();
                foreach (var pkg in packages) KnownPackages.Add(pkg);
            }
            catch
            {
            }
        }

        private void OnEntryReceived(object sender, LogcatEntry entry)
        {
            if (_incomingQueue.Count > MaxEntries * 2) _incomingQueue.TryDequeue(out _);
            _incomingQueue.Enqueue(entry);
        }

        private void OnErrorOccurred(object sender, string message)
        {
            _dispatcher.Run(() => ErrorMessage = message);
        }

        private void OnStreamStopped(object sender, ProcessExitedEventArgs e)
        {
            _dispatcher.Run(() =>
            {
                _drainTimer?.Stop();
                _processRefreshTimer?.Stop();
                IsStreaming = false;
                IsPaused = false;
                if (e.ExitCode != 0 && ActiveDevice != null)
                {
                    _statusCallback("Logcat stream ended (exit code " + e.ExitCode + ").");
                }
            });
        }

        private void OnDrainTimerTick()
        {
            if (_incomingQueue.IsEmpty) return;

            var processed = 0;
            var addedToDisplay = false;
            var filter = BuildCurrentFilter();

            while (processed < MaxBatchPerTick && _incomingQueue.TryDequeue(out var entry))
            {
                processed++;
                if (IsPaused)
                {
                    _pausedBuffer.Enqueue(entry);
                    while (_pausedBuffer.Count > MaxEntries) _pausedBuffer.Dequeue();
                }
                else if (AppendEntryCore(entry, filter))
                {
                    addedToDisplay = true;
                }
            }

            if (IsPaused)
            {
                PausedCount = _pausedBuffer.Count;
            }
            else if (processed > 0)
            {
                OnPropertyChanged(nameof(EntryCountSummary));
                ExportCommand.RaiseCanExecuteChanged();
                if (addedToDisplay && AutoScroll) ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        private bool AppendEntryCore(LogcatEntry entry, LogcatFilter filter)
        {
            _retainedEntries.AddLast(entry);
            while (_retainedEntries.Count > MaxEntries)
            {
                var removed = _retainedEntries.First.Value;
                _retainedEntries.RemoveFirst();
                if (DisplayedEntries.Count > 0 && ReferenceEquals(DisplayedEntries[0], removed))
                {
                    DisplayedEntries.RemoveAt(0);
                }
            }

            if (filter.Matches(entry))
            {
                DisplayedEntries.Add(entry);
                while (DisplayedEntries.Count > MaxEntries) DisplayedEntries.RemoveAt(0);
                return true;
            }

            return false;
        }

        private void TrimRetainedToLimit()
        {
            while (_retainedEntries.Count > MaxEntries) _retainedEntries.RemoveFirst();
            RebuildFilteredView();
        }

        private void RebuildFilteredView()
        {
            var filter = BuildCurrentFilter();
            DisplayedEntries.Clear();
            foreach (var entry in _retainedEntries)
            {
                if (filter.Matches(entry)) DisplayedEntries.Add(entry);
            }
            OnPropertyChanged(nameof(EntryCountSummary));
            ExportCommand.RaiseCanExecuteChanged();
            if (AutoScroll && DisplayedEntries.Count > 0) ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
        }

        private LogcatFilter BuildCurrentFilter()
        {
            return new LogcatFilter
            {
                SearchText = SearchText,
                CaseSensitive = CaseSensitive,
                MinimumLevel = MinimumLevel,
                TagFilter = TagFilter,
                PidFilter = PidFilter,
                PackageFilter = PackageFilter
            };
        }

        private void RaiseCommands()
        {
            StartCommand?.RaiseCanExecuteChanged();
            StopCommand?.RaiseCanExecuteChanged();
            TogglePauseCommand?.RaiseCanExecuteChanged();
            ExportCommand?.RaiseCanExecuteChanged();
        }

        public void Dispose()
        {
            StopStreaming();
            _logcatService.EntryReceived -= OnEntryReceived;
            _logcatService.ErrorOccurred -= OnErrorOccurred;
            _logcatService.StreamStopped -= OnStreamStopped;
        }
    }
}
