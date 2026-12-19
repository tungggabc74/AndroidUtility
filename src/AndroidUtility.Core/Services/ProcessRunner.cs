using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Core.Services
{
    public sealed class ProcessRunner : IProcessRunner
    {
        private readonly object _activeLock = new object();
        private readonly HashSet<ILongRunningProcess> _activeLongRunning = new HashSet<ILongRunningProcess>();
        private readonly HashSet<Process> _activeShortProcesses = new HashSet<Process>();
        private bool _disposed;

        public async Task<ProcessExecutionResult> ExecuteAsync(
            ProcessExecutionRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var formattedArgs = ProcessArgumentBuilder.Build(request.Arguments);
            var stopwatch = Stopwatch.StartNew();

            if (string.IsNullOrWhiteSpace(request.FilePath))
            {
                return new ProcessExecutionResult
                {
                    FilePath = string.Empty,
                    FormattedArguments = formattedArgs,
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "Executable path is not configured.",
                    Duration = stopwatch.Elapsed
                };
            }

            var startInfo = BuildStartInfo(request, formattedArgs);
            Process process = null;

            try
            {
                process = new Process
                {
                    StartInfo = startInfo,
                    EnableRaisingEvents = true
                };

                var stdoutBuilder = new StringBuilder();
                var stderrBuilder = new StringBuilder();
                var stdoutDone = new TaskCompletionSource<bool>();
                var stderrDone = new TaskCompletionSource<bool>();
                var exitTcs = new TaskCompletionSource<int>();

                process.OutputDataReceived += (sender, e) =>
                {
                    if (e.Data == null)
                    {
                        stdoutDone.TrySetResult(true);
                    }
                    else
                    {
                        lock (stdoutBuilder)
                        {
                            stdoutBuilder.AppendLine(e.Data);
                        }
                    }
                };

                process.ErrorDataReceived += (sender, e) =>
                {
                    if (e.Data == null)
                    {
                        stderrDone.TrySetResult(true);
                    }
                    else
                    {
                        lock (stderrBuilder)
                        {
                            stderrBuilder.AppendLine(e.Data);
                        }
                    }
                };

                process.Exited += (sender, e) =>
                {
                    try
                    {
                        exitTcs.TrySetResult(process.ExitCode);
                    }
                    catch
                    {
                        exitTcs.TrySetResult(-1);
                    }
                };

                lock (_activeLock)
                {
                    if (_disposed)
                    {
                        return new ProcessExecutionResult
                        {
                            FilePath = request.FilePath,
                            FormattedArguments = formattedArgs,
                            ExitCode = -1,
                            Cancelled = true,
                            Duration = stopwatch.Elapsed
                        };
                    }

                    _activeShortProcesses.Add(process);
                }

                if (!process.Start())
                {
                    return new ProcessExecutionResult
                    {
                        FilePath = request.FilePath,
                        FormattedArguments = formattedArgs,
                        ExitCode = -1,
                        StartFailed = true,
                        StartErrorMessage = "Failed to start process: " + request.FilePath,
                        Duration = stopwatch.Elapsed
                    };
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                var timedOut = false;
                var cancelled = false;

                using (var timeoutCts = request.Timeout.HasValue
                    ? new CancellationTokenSource(request.Timeout.Value)
                    : new CancellationTokenSource())
                using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token))
                {
                    var waitTask = Task.WhenAll(exitTcs.Task, stdoutDone.Task, stderrDone.Task);
                    var cancelTcs = new TaskCompletionSource<bool>();

                    using (linkedCts.Token.Register(() => cancelTcs.TrySetResult(true)))
                    {
                        var completed = await Task.WhenAny(waitTask, cancelTcs.Task).ConfigureAwait(false);
                        if (completed != waitTask)
                        {
                            if (cancellationToken.IsCancellationRequested)
                            {
                                cancelled = true;
                            }
                            else if (request.Timeout.HasValue && timeoutCts.IsCancellationRequested)
                            {
                                timedOut = true;
                            }

                            SafeKillProcess(process);
                            // Wait briefly for streams to flush after kill
                            await Task.WhenAny(waitTask, Task.Delay(500)).ConfigureAwait(false);
                        }
                    }
                }

                stopwatch.Stop();

                var exitCode = -1;
                if (exitTcs.Task.IsCompleted && !exitTcs.Task.IsFaulted)
                {
                    exitCode = exitTcs.Task.Result;
                }

                string stdoutText;
                string stderrText;
                lock (stdoutBuilder) { stdoutText = stdoutBuilder.ToString(); }
                lock (stderrBuilder) { stderrText = stderrBuilder.ToString(); }

                return new ProcessExecutionResult
                {
                    FilePath = request.FilePath,
                    FormattedArguments = formattedArgs,
                    ExitCode = exitCode,
                    StandardOutput = stdoutText,
                    StandardError = stderrText,
                    Duration = stopwatch.Elapsed,
                    TimedOut = timedOut,
                    Cancelled = cancelled
                };
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                return new ProcessExecutionResult
                {
                    FilePath = request.FilePath,
                    FormattedArguments = formattedArgs,
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = ex.Message,
                    Duration = stopwatch.Elapsed
                };
            }
            finally
            {
                if (process != null)
                {
                    lock (_activeLock)
                    {
                        _activeShortProcesses.Remove(process);
                    }

                    try { process.Dispose(); } catch { }
                }
            }
        }

        public ILongRunningProcess CreateLongRunningProcess(ProcessExecutionRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var managed = new ManagedLongRunningProcess(request, UnregisterLongRunning);
            lock (_activeLock)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(ProcessRunner));
                }

                _activeLongRunning.Add(managed);
            }

            return managed;
        }

        public void StopAllManagedProcesses()
        {
            List<ILongRunningProcess> longRunningSnapshot;
            List<Process> shortSnapshot;

            lock (_activeLock)
            {
                longRunningSnapshot = new List<ILongRunningProcess>(_activeLongRunning);
                shortSnapshot = new List<Process>(_activeShortProcesses);
                _activeLongRunning.Clear();
                _activeShortProcesses.Clear();
            }

            foreach (var proc in longRunningSnapshot)
            {
                try { proc.Stop(); } catch { }
                try { proc.Dispose(); } catch { }
            }

            foreach (var proc in shortSnapshot)
            {
                SafeKillProcess(proc);
            }
        }

        private void UnregisterLongRunning(ILongRunningProcess process)
        {
            lock (_activeLock)
            {
                _activeLongRunning.Remove(process);
            }
        }

        internal static ProcessStartInfo BuildStartInfo(ProcessExecutionRequest request, string formattedArgs)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = request.FilePath,
                Arguments = formattedArgs,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (!string.IsNullOrWhiteSpace(request.WorkingDirectory) && Directory.Exists(request.WorkingDirectory))
            {
                startInfo.WorkingDirectory = request.WorkingDirectory;
            }
            else if (File.Exists(request.FilePath))
            {
                var dir = Path.GetDirectoryName(request.FilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    startInfo.WorkingDirectory = dir;
                }
            }

            if (request.EnvironmentVariables != null)
            {
                foreach (var kvp in request.EnvironmentVariables)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key))
                    {
                        startInfo.EnvironmentVariables[kvp.Key] = kvp.Value ?? string.Empty;
                    }
                }
            }

            return startInfo;
        }

        internal static void SafeKillProcess(Process process)
        {
            if (process == null)
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch
            {
                // Process already exited or inaccessible
            }
        }

        public void Dispose()
        {
            lock (_activeLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            StopAllManagedProcesses();
        }

        private sealed class ManagedLongRunningProcess : ILongRunningProcess
        {
            private readonly ProcessExecutionRequest _request;
            private readonly Action<ILongRunningProcess> _onDisposed;
            private readonly object _lock = new object();
            private readonly Stopwatch _stopwatch = new Stopwatch();
            private Process _process;
            private bool _disposed;
            private bool _exitRaised;

            public string FilePath { get; }
            public string FormattedArguments { get; }

            public int? ProcessId
            {
                get
                {
                    lock (_lock)
                    {
                        try
                        {
                            return _process != null && !_process.HasExited ? (int?)_process.Id : null;
                        }
                        catch
                        {
                            return null;
                        }
                    }
                }
            }

            public bool IsRunning
            {
                get
                {
                    lock (_lock)
                    {
                        try
                        {
                            return _process != null && !_process.HasExited;
                        }
                        catch
                        {
                            return false;
                        }
                    }
                }
            }

            public event EventHandler<ProcessOutputEventArgs> OutputReceived;
            public event EventHandler<ProcessOutputEventArgs> ErrorReceived;
            public event EventHandler<ProcessExitedEventArgs> Exited;

            public ManagedLongRunningProcess(ProcessExecutionRequest request, Action<ILongRunningProcess> onDisposed)
            {
                _request = request;
                _onDisposed = onDisposed;
                FilePath = request.FilePath ?? string.Empty;
                FormattedArguments = ProcessArgumentBuilder.Build(request.Arguments);
            }

            public void Start()
            {
                lock (_lock)
                {
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(ManagedLongRunningProcess));
                    }

                    if (_process != null)
                    {
                        throw new InvalidOperationException("Process has already been started.");
                    }

                    if (string.IsNullOrWhiteSpace(_request.FilePath))
                    {
                        throw new InvalidOperationException("Executable path is not configured.");
                    }

                    var startInfo = BuildStartInfo(_request, FormattedArguments);
                    var proc = new Process
                    {
                        StartInfo = startInfo,
                        EnableRaisingEvents = true
                    };

                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            var handler = OutputReceived;
                            if (handler != null)
                            {
                                handler(this, new ProcessOutputEventArgs(e.Data, false));
                            }
                        }
                    };

                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            var handler = ErrorReceived;
                            if (handler != null)
                            {
                                handler(this, new ProcessOutputEventArgs(e.Data, true));
                            }
                        }
                    };

                    proc.Exited += (s, e) =>
                    {
                        int code = -1;
                        try { code = proc.ExitCode; } catch { }
                        RaiseExitedOnce(code);
                    };

                    _stopwatch.Restart();
                    if (!proc.Start())
                    {
                        proc.Dispose();
                        throw new InvalidOperationException("Unable to start process: " + _request.FilePath);
                    }

                    _process = proc;
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                }
            }

            public void Stop()
            {
                Process procToKill;
                lock (_lock)
                {
                    procToKill = _process;
                }

                if (procToKill != null)
                {
                    SafeKillProcess(procToKill);
                }
            }

            private void RaiseExitedOnce(int exitCode)
            {
                lock (_lock)
                {
                    if (_exitRaised)
                    {
                        return;
                    }

                    _exitRaised = true;
                    _stopwatch.Stop();
                }

                var handler = Exited;
                if (handler != null)
                {
                    handler(this, new ProcessExitedEventArgs(exitCode, _stopwatch.Elapsed));
                }
            }

            public void Dispose()
            {
                Process procToDispose;
                lock (_lock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    procToDispose = _process;
                    _process = null;
                }

                if (procToDispose != null)
                {
                    SafeKillProcess(procToDispose);
                    try { procToDispose.Dispose(); } catch { }
                }

                if (_onDisposed != null)
                {
                    _onDisposed(this);
                }
            }
        }
    }
}
