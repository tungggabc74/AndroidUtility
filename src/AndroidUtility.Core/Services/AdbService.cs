using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Services
{
    public sealed class AdbService : IAdbService
    {
        private readonly IProcessRunner _processRunner;
        private readonly Func<string, bool> _fileExists;
        private readonly Func<string, bool> _directoryExists;
        private string _configuredAdbPath = string.Empty;
        private string _resolvedAdbPath = string.Empty;

        public string ConfiguredAdbPath { get { return _configuredAdbPath; } }
        public string ResolvedAdbPath { get { return _resolvedAdbPath; } }

        public AdbService(
            IProcessRunner processRunner,
            Func<string, bool> fileExists = null,
            Func<string, bool> directoryExists = null)
        {
            _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
            _fileExists = fileExists ?? File.Exists;
            _directoryExists = directoryExists ?? Directory.Exists;
        }

        public void SetConfiguredAdbPath(string path)
        {
            _configuredAdbPath = NormalizeAdbCandidate(path);
            _resolvedAdbPath = ResolveEffectivePath(_configuredAdbPath);
        }

        public IReadOnlyList<string> DetectLocalAdbInstallations()
        {
            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidate(string candidatePath)
            {
                var normalized = NormalizeAdbCandidate(candidatePath);
                if (!string.IsNullOrWhiteSpace(normalized) && _fileExists(normalized) && seen.Add(normalized))
                {
                    candidates.Add(normalized);
                }
            }

            // 1. Configured path
            if (!string.IsNullOrWhiteSpace(_configuredAdbPath))
            {
                AddCandidate(_configuredAdbPath);
            }

            // 2. PATH environment variable
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var segment in pathEnv.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = segment.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    try
                    {
                        AddCandidate(Path.Combine(trimmed, "adb.exe"));
                    }
                    catch
                    {
                        // Ignore malformed PATH entries
                    }
                }
            }

            // 3. ANDROID_HOME / ANDROID_SDK_ROOT
            foreach (var envName in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT", "ADB" })
            {
                var val = Environment.GetEnvironmentVariable(envName);
                if (!string.IsNullOrWhiteSpace(val))
                {
                    if (string.Equals(envName, "ADB", StringComparison.OrdinalIgnoreCase))
                    {
                        AddCandidate(val);
                    }
                    else
                    {
                        AddCandidate(Path.Combine(val.Trim().Trim('"'), "platform-tools", "adb.exe"));
                    }
                }
            }

            // 4. LocalAppData Android SDK and WinGet Platform Tools
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                AddCandidate(Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe"));

                var wingetDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
                if (_directoryExists(wingetDir))
                {
                    try
                    {
                        foreach (var pkgDir in Directory.GetDirectories(wingetDir, "Google.PlatformTools*"))
                        {
                            AddCandidate(Path.Combine(pkgDir, "platform-tools", "adb.exe"));
                        }
                    }
                    catch
                    {
                    }
                }
            }

            // 5. Common manual locations
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                AddCandidate(Path.Combine(userProfile, "platform-tools", "adb.exe"));
                AddCandidate(Path.Combine(userProfile, "scoop", "shims", "adb.exe"));
                AddCandidate(Path.Combine(userProfile, "AppData", "Local", "Android", "Sdk", "platform-tools", "adb.exe"));
            }

            AddCandidate(@"C:\platform-tools\adb.exe");
            AddCandidate(@"C:\Android\platform-tools\adb.exe");
            AddCandidate(@"C:\Android\Sdk\platform-tools\adb.exe");
            AddCandidate(@"C:\ProgramData\chocolatey\bin\adb.exe");

            return candidates;
        }

        public async Task<AdbEnvironmentInfo> ValidateAdbAsync(
            string explicitPath = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            string targetPath;
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                targetPath = NormalizeAdbCandidate(explicitPath);
            }
            else if (!string.IsNullOrWhiteSpace(_configuredAdbPath))
            {
                targetPath = NormalizeAdbCandidate(_configuredAdbPath);
            }
            else
            {
                targetPath = ResolveEffectivePath(string.Empty);
            }

            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return new AdbEnvironmentInfo
                {
                    ExecutablePath = string.Empty,
                    IsAvailable = false,
                    VersionText = AppConstants.Unavailable,
                    ErrorMessage = "ADB executable was not found. Select adb.exe or the Android Platform Tools folder."
                };
            }

            if (!_fileExists(targetPath))
            {
                return new AdbEnvironmentInfo
                {
                    ExecutablePath = targetPath,
                    IsAvailable = false,
                    VersionText = AppConstants.Unavailable,
                    ErrorMessage = "Configured ADB executable does not exist at: " + targetPath
                };
            }

            var request = new ProcessExecutionRequest(targetPath, new[] { "version" })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };

            var result = await _processRunner.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return new AdbEnvironmentInfo
                {
                    ExecutablePath = targetPath,
                    IsAvailable = false,
                    VersionText = AppConstants.Unavailable,
                    ErrorMessage = "Failed to verify ADB executable: " + result.CombinedError
                };
            }

            var versionText = ParseAdbVersion(result.StandardOutput);
            _resolvedAdbPath = targetPath;

            return new AdbEnvironmentInfo
            {
                ExecutablePath = targetPath,
                IsAvailable = true,
                VersionText = versionText,
                ErrorMessage = string.Empty
            };
        }

        public Task<ProcessExecutionResult> ExecuteHostCommandAsync(
            IReadOnlyList<string> arguments,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var adbPath = EnsureResolvedAdbPath();
            if (string.IsNullOrWhiteSpace(adbPath))
            {
                return Task.FromResult(CreateMissingAdbResult(arguments));
            }

            var request = new ProcessExecutionRequest(adbPath, arguments ?? Array.Empty<string>())
            {
                Timeout = timeout ?? TimeSpan.FromSeconds(20)
            };

            return _processRunner.ExecuteAsync(request, cancellationToken);
        }

        public Task<ProcessExecutionResult> ExecuteDeviceCommandAsync(
            string deviceSerial,
            IReadOnlyList<string> arguments,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                return Task.FromResult(new ProcessExecutionResult
                {
                    FilePath = _resolvedAdbPath ?? string.Empty,
                    ExitCode = -1,
                    StartFailed = true,
                    StartErrorMessage = "No active Android device is selected."
                });
            }

            var adbPath = EnsureResolvedAdbPath();
            if (string.IsNullOrWhiteSpace(adbPath))
            {
                return Task.FromResult(CreateMissingAdbResult(arguments));
            }

            var targetedArgs = BuildDeviceArguments(deviceSerial, arguments);
            var request = new ProcessExecutionRequest(adbPath, targetedArgs)
            {
                Timeout = timeout ?? TimeSpan.FromSeconds(25)
            };

            return _processRunner.ExecuteAsync(request, cancellationToken);
        }

        public ILongRunningProcess CreateHostProcess(IReadOnlyList<string> arguments)
        {
            var adbPath = EnsureResolvedAdbPath();
            if (string.IsNullOrWhiteSpace(adbPath))
            {
                throw new InvalidOperationException("ADB executable is not configured or could not be found.");
            }

            return _processRunner.CreateLongRunningProcess(
                new ProcessExecutionRequest(adbPath, arguments ?? Array.Empty<string>()));
        }

        public ILongRunningProcess CreateDeviceProcess(string deviceSerial, IReadOnlyList<string> arguments)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new ArgumentException("A target device serial number is required.", nameof(deviceSerial));
            }

            var adbPath = EnsureResolvedAdbPath();
            if (string.IsNullOrWhiteSpace(adbPath))
            {
                throw new InvalidOperationException("ADB executable is not configured or could not be found.");
            }

            var targetedArgs = BuildDeviceArguments(deviceSerial, arguments);
            return _processRunner.CreateLongRunningProcess(new ProcessExecutionRequest(adbPath, targetedArgs));
        }

        private string EnsureResolvedAdbPath()
        {
            if (!string.IsNullOrWhiteSpace(_resolvedAdbPath) && _fileExists(_resolvedAdbPath))
            {
                return _resolvedAdbPath;
            }

            _resolvedAdbPath = ResolveEffectivePath(_configuredAdbPath);
            return _resolvedAdbPath;
        }

        private string ResolveEffectivePath(string configuredPath)
        {
            var normalized = NormalizeAdbCandidate(configuredPath);
            if (!string.IsNullOrWhiteSpace(normalized) && _fileExists(normalized))
            {
                return normalized;
            }

            // Only auto-fallback when user hasn't explicitly configured a broken path
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                var detected = DetectLocalAdbInstallations();
                if (detected.Count > 0)
                {
                    return detected[0];
                }
            }

            return string.Empty;
        }

        public string NormalizeAdbCandidate(string inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                return string.Empty;
            }

            var trimmed = inputPath.Trim().Trim('"');
            if (_directoryExists(trimmed))
            {
                var directAdb = Path.Combine(trimmed, "adb.exe");
                if (_fileExists(directAdb))
                {
                    return directAdb;
                }

                var nestedPlatformTools = Path.Combine(trimmed, "platform-tools", "adb.exe");
                if (_fileExists(nestedPlatformTools))
                {
                    return nestedPlatformTools;
                }

                return directAdb;
            }

            return trimmed;
        }

        private static IReadOnlyList<string> BuildDeviceArguments(string deviceSerial, IReadOnlyList<string> arguments)
        {
            var list = new List<string>(2 + (arguments != null ? arguments.Count : 0))
            {
                "-s",
                deviceSerial
            };

            if (arguments != null)
            {
                list.AddRange(arguments);
            }

            return list;
        }

        private static ProcessExecutionResult CreateMissingAdbResult(IReadOnlyList<string> arguments)
        {
            return new ProcessExecutionResult
            {
                FilePath = string.Empty,
                ExitCode = -1,
                StartFailed = true,
                StartErrorMessage = "ADB executable is missing or not configured. Please select the official Android Platform Tools folder in Settings."
            };
        }

        public static string ParseAdbVersion(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
            {
                return AppConstants.Unavailable;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                              .Select(l => l.Trim())
                              .ToList();

            var bridgeLine = lines.FirstOrDefault(l => l.StartsWith("Android Debug Bridge", StringComparison.OrdinalIgnoreCase));
            var versionLine = lines.FirstOrDefault(l => l.StartsWith("Version ", StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrEmpty(bridgeLine) && !string.IsNullOrEmpty(versionLine))
            {
                return bridgeLine + " (" + versionLine + ")";
            }

            return lines.Count > 0 ? lines[0] : AppConstants.Unavailable;
        }
    }
}
