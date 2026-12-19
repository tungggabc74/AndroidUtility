using System;
using System.Collections.Generic;
using System.Linq;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Core.Services
{
    public sealed class AdbConsoleService : IAdbConsoleService
    {
        private static readonly HashSet<string> HostCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "devices",
            "version",
            "help",
            "--version",
            "--help",
            "start-server",
            "kill-server",
            "connect",
            "disconnect",
            "pair",
            "mdns",
            "keygen",
            "server",
            "nodaemon",
            "track-devices"
        };

        private static readonly HashSet<string> InteractiveShellBinaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sh",
            "bash",
            "ash",
            "su",
            "vi",
            "vim",
            "nano",
            "less",
            "more"
        };

        private readonly IAdbService _adbService;
        private readonly object _lock = new object();
        private ILongRunningProcess _runningProcess;
        private bool _disposed;

        public bool IsRunning
        {
            get
            {
                lock (_lock)
                {
                    return _runningProcess != null && _runningProcess.IsRunning;
                }
            }
        }

        public event EventHandler<ConsoleOutputEntry> OutputReceived;
        public event EventHandler<ProcessExitedEventArgs> CommandFinished;

        public AdbConsoleService(IAdbService adbService)
        {
            _adbService = adbService ?? throw new ArgumentNullException(nameof(adbService));
        }

        public AdbConsoleCommandPlan PlanCommand(string rawInput, string activeDeviceSerial)
        {
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = "Enter an ADB command (for example: devices, shell getprop ro.product.model, or shell pm list packages)."
                };
            }

            List<string> tokens;
            string tokenError;
            if (!ProcessArgumentBuilder.TryTokenize(rawInput, out tokens, out tokenError))
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = tokenError
                };
            }

            if (tokens.Count == 0)
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = "Enter an ADB command."
                };
            }

            // Allow beginners to type either "adb devices" or "devices"
            if (string.Equals(tokens[0], "adb", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tokens[0], "adb.exe", StringComparison.OrdinalIgnoreCase))
            {
                tokens.RemoveAt(0);
            }

            if (tokens.Count == 0)
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = "Specify an ADB subcommand after 'adb' (for example: adb devices or adb shell getprop)."
                };
            }

            // Check if user manually supplied target flags (-s, -d, -e, -t)
            for (var i = 0; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (string.Equals(tok, "-s", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= tokens.Count)
                    {
                        return new AdbConsoleCommandPlan
                        {
                            Scope = AdbCommandScope.Invalid,
                            Explanation = "Missing serial number after '-s'."
                        };
                    }

                    var requestedSerial = tokens[i + 1];
                    if (string.IsNullOrWhiteSpace(activeDeviceSerial) ||
                        !string.Equals(requestedSerial, activeDeviceSerial, StringComparison.Ordinal))
                    {
                        return new AdbConsoleCommandPlan
                        {
                            Scope = AdbCommandScope.Invalid,
                            Explanation = "Only the currently selected device can be targeted in the active session. Switch to '" +
                                          requestedSerial + "' in the device sidebar instead of passing '-s'."
                        };
                    }

                    // Remove redundant -s <activeSerial>; it will be added cleanly by the device execution path
                    tokens.RemoveAt(i + 1);
                    tokens.RemoveAt(i);
                    break;
                }

                if (tok == "-d" || tok == "-e" || tok == "-t")
                {
                    return new AdbConsoleCommandPlan
                    {
                        Scope = AdbCommandScope.Invalid,
                        Explanation = "Device selector flags (-d, -e, -t) are managed automatically. Select the target device in the sidebar."
                    };
                }
            }

            if (tokens.Count == 0)
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = "Specify an ADB subcommand to run."
                };
            }

            var subcommand = tokens[0];

            // Detect interactive commands that cannot work without an attached PTY/stdin
            var interactiveWarning = CheckInteractiveLimitation(tokens);
            if (!string.IsNullOrEmpty(interactiveWarning))
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.InteractiveUnsupported,
                    Explanation = interactiveWarning
                };
            }

            // Host-level ADB commands
            if (HostCommands.Contains(subcommand))
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Host,
                    EffectiveArguments = tokens,
                    TargetSerial = string.Empty,
                    DisplayCommand = "adb " + ProcessArgumentBuilder.Build(tokens),
                    Explanation = "Host-level ADB command (applies to the local ADB server, not a single device)."
                };
            }

            // Device-specific command: require active selected device
            if (string.IsNullOrWhiteSpace(activeDeviceSerial))
            {
                return new AdbConsoleCommandPlan
                {
                    Scope = AdbCommandScope.Invalid,
                    Explanation = "This is a device-specific command ('" + subcommand +
                                  "'), but no Android device is currently selected. Select a device in the sidebar first, or run a host command such as 'devices' or 'version'."
                };
            }

            var fullArgsForDisplay = new List<string> { "-s", activeDeviceSerial };
            fullArgsForDisplay.AddRange(tokens);

            return new AdbConsoleCommandPlan
            {
                Scope = AdbCommandScope.Device,
                EffectiveArguments = tokens,
                TargetSerial = activeDeviceSerial,
                DisplayCommand = "adb " + ProcessArgumentBuilder.Build(fullArgsForDisplay),
                Explanation = "Device-targeted ADB command routed explicitly to " + activeDeviceSerial + "."
            };
        }

        public void ExecutePlan(AdbConsoleCommandPlan plan)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (!plan.CanExecute)
            {
                throw new InvalidOperationException(plan.Explanation);
            }

            CancelRunningCommand();

            ILongRunningProcess proc;
            lock (_lock)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(AdbConsoleService));
                }

                proc = plan.Scope == AdbCommandScope.Host
                    ? _adbService.CreateHostProcess(plan.EffectiveArguments)
                    : _adbService.CreateDeviceProcess(plan.TargetSerial, plan.EffectiveArguments);
                _runningProcess = proc;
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
                CleanupProcess(proc);
                EmitOutput(new ConsoleOutputEntry("Failed to execute ADB: " + ex.Message, ConsoleEntryKind.StdErr));
                throw;
            }
        }

        public void CancelRunningCommand()
        {
            ILongRunningProcess proc;
            lock (_lock)
            {
                proc = _runningProcess;
                _runningProcess = null;
            }

            if (proc != null)
            {
                proc.OutputReceived -= OnProcessOutput;
                proc.ErrorReceived -= OnProcessError;
                proc.Exited -= OnProcessExited;
                try { proc.Stop(); } catch { }
                try { proc.Dispose(); } catch { }
                EmitOutput(new ConsoleOutputEntry("[Command cancelled by user]", ConsoleEntryKind.Warning));
            }
        }

        private static string CheckInteractiveLimitation(IReadOnlyList<string> tokens)
        {
            if (tokens == null || tokens.Count == 0)
            {
                return null;
            }

            if (string.Equals(tokens[0], "shell", StringComparison.OrdinalIgnoreCase))
            {
                if (tokens.Count == 1)
                {
                    return "Interactive 'adb shell' sessions are not supported in the built-in console because standard input is non-interactive. " +
                           "Pass a command directly, such as 'shell getprop ro.product.model' or 'shell ls -la /sdcard'.";
                }

                var shellCmd = tokens[1];
                if (InteractiveShellBinaries.Contains(shellCmd) &&
                    !tokens.Any(t => t == "-c" || t == "--help" || t == "-v"))
                {
                    return "Interactive shell command '" + shellCmd + "' requires terminal input, which is not supported in this embedded console. " +
                           "Use non-interactive flags (for example: 'shell su -c id') or an external terminal.";
                }

                if (string.Equals(shellCmd, "top", StringComparison.OrdinalIgnoreCase) &&
                    !tokens.Any(t => t == "-n" || t == "-b" || t.StartsWith("-n", StringComparison.Ordinal)))
                {
                    return "Running 'shell top' interactively is not supported without batch flags. Try 'shell top -b -n 1' instead.";
                }
            }

            return null;
        }

        private void OnProcessOutput(object sender, ProcessOutputEventArgs e)
        {
            EmitOutput(new ConsoleOutputEntry(e.Line, ConsoleEntryKind.StdOut));
        }

        private void OnProcessError(object sender, ProcessOutputEventArgs e)
        {
            EmitOutput(new ConsoleOutputEntry(e.Line, ConsoleEntryKind.StdErr));
        }

        private void OnProcessExited(object sender, ProcessExitedEventArgs e)
        {
            ILongRunningProcess proc = null;
            lock (_lock)
            {
                if (ReferenceEquals(_runningProcess, sender))
                {
                    proc = _runningProcess;
                    _runningProcess = null;
                }
            }

            CleanupProcess(proc);

            var handler = CommandFinished;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void CleanupProcess(ILongRunningProcess proc)
        {
            if (proc == null) return;
            proc.OutputReceived -= OnProcessOutput;
            proc.ErrorReceived -= OnProcessError;
            proc.Exited -= OnProcessExited;
            try { proc.Dispose(); } catch { }
        }

        private void EmitOutput(ConsoleOutputEntry entry)
        {
            var handler = OutputReceived;
            if (handler != null)
            {
                handler(this, entry);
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

            CancelRunningCommand();
        }
    }
}
