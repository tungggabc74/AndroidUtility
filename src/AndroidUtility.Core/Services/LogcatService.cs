using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;

namespace AndroidUtility.Core.Services
{
    public sealed class LogcatService : ILogcatService
    {
        private readonly IAdbService _adbService;
        private readonly object _lock = new object();
        private readonly ConcurrentDictionary<int, string> _pidPackageCache = new ConcurrentDictionary<int, string>();
        private string _cachedProcessMapSerial = string.Empty;
        private ILongRunningProcess _process;
        private string _activeSerial = string.Empty;
        private long _sequenceCounter;
        private bool _disposed;

        public bool IsStreaming
        {
            get
            {
                lock (_lock)
                {
                    return _process != null && _process.IsRunning;
                }
            }
        }

        public string ActiveSerial
        {
            get
            {
                lock (_lock)
                {
                    return _activeSerial;
                }
            }
        }

        public event EventHandler<LogcatEntry> EntryReceived;
        public event EventHandler<string> ErrorOccurred;
        public event EventHandler<ProcessExitedEventArgs> StreamStopped;

        public LogcatService(IAdbService adbService)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
        }

        public void Start(string deviceSerial)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new ArgumentException("A target device serial is required to start logcat.", nameof(deviceSerial));
            }

            Stop();

            ILongRunningProcess proc;
            lock (_lock)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(LogcatService));
                }

                if (!string.Equals(_cachedProcessMapSerial, deviceSerial, StringComparison.Ordinal))
                {
                    _pidPackageCache.Clear();
                    _cachedProcessMapSerial = deviceSerial;
                }
                _activeSerial = deviceSerial;
                proc = _adbService.CreateDeviceProcess(deviceSerial, new[] { "logcat", "-v", "threadtime" });
                _process = proc;
            }

            proc.OutputReceived += OnProcessOutput;
            proc.ErrorReceived += OnProcessError;
            proc.Exited += OnProcessExited;

            try
            {
                proc.Start();
            }
            catch (Exception ex)
            {
                Stop();
                var errHandler = ErrorOccurred;
                if (errHandler != null)
                {
                    errHandler(this, "Failed to start logcat: " + ex.Message);
                }
                throw;
            }
        }

        public void Stop()
        {
            ILongRunningProcess procToStop;
            lock (_lock)
            {
                procToStop = _process;
                _process = null;
                _activeSerial = string.Empty;
            }

            if (procToStop != null)
            {
                procToStop.OutputReceived -= OnProcessOutput;
                procToStop.ErrorReceived -= OnProcessError;
                procToStop.Exited -= OnProcessExited;

                try { procToStop.Stop(); } catch { }
                try { procToStop.Dispose(); } catch { }
            }
        }

        public async Task<IDictionary<int, string>> GetProcessMapAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return new Dictionary<int, string>();
            }

            var res = await _adbService.ExecuteDeviceCommandAsync(
                deviceSerial,
                new[] { "shell", "ps -A -o PID,ARGS 2>/dev/null || ps -A -o PID,NAME 2>/dev/null || ps 2>/dev/null" },
                TimeSpan.FromSeconds(8),
                cancellationToken).ConfigureAwait(false);

            if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StandardOutput))
            {
                return new Dictionary<int, string>();
            }

            var parsed = LogcatLineParser.ParseProcessTable(res.StandardOutput);
            lock (_lock)
            {
                if (!string.Equals(_cachedProcessMapSerial, deviceSerial, StringComparison.Ordinal))
                {
                    _pidPackageCache.Clear();
                    _cachedProcessMapSerial = deviceSerial;
                }
            }

            foreach (var kvp in parsed)
            {
                _pidPackageCache[kvp.Key] = kvp.Value;
            }

            return parsed;
        }

        private void OnProcessOutput(object sender, ProcessOutputEventArgs e)
        {
            var seq = Interlocked.Increment(ref _sequenceCounter);
            var entry = LogcatLineParser.ParseLine(e.Line, seq, _pidPackageCache);
            var handler = EntryReceived;
            if (handler != null)
            {
                handler(this, entry);
            }
        }

        private void OnProcessError(object sender, ProcessOutputEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(e.Line))
            {
                var handler = ErrorOccurred;
                if (handler != null)
                {
                    handler(this, e.Line);
                }
            }
        }

        private void OnProcessExited(object sender, ProcessExitedEventArgs e)
        {
            ILongRunningProcess proc = null;
            lock (_lock)
            {
                if (ReferenceEquals(_process, sender))
                {
                    proc = _process;
                    _process = null;
                    _activeSerial = string.Empty;
                }
            }

            if (proc != null)
            {
                proc.OutputReceived -= OnProcessOutput;
                proc.ErrorReceived -= OnProcessError;
                proc.Exited -= OnProcessExited;
                try { proc.Dispose(); } catch { }
            }

            var handler = StreamStopped;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            Stop();
        }
    }
}
