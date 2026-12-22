using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Core.Services
{
    public sealed class ScrcpyService : IScrcpyService
    {
        private const long MaxArchiveUncompressedBytes = 512L * 1024L * 1024L; // 512 MB safety ceiling
        private readonly IProcessRunner _processRunner;
        private readonly object _sessionLock = new object();
        private ILongRunningProcess _activeSession;
        private string _activeMirrorSerial = string.Empty;
        private bool _disposed;

        public string ManagedScrcpyDirectory { get; }

        public bool IsMirroring
        {
            get
            {
                lock (_sessionLock)
                {
                    return _activeSession != null && _activeSession.IsRunning;
                }
            }
        }

        public string ActiveMirrorSerial
        {
            get
            {
                lock (_sessionLock)
                {
                    return _activeMirrorSerial;
                }
            }
        }

        public int? ActiveProcessId
        {
            get
            {
                lock (_sessionLock)
                {
                    return _activeSession != null ? _activeSession.ProcessId : null;
                }
            }
        }

        public event EventHandler<ProcessOutputEventArgs> SessionOutputReceived;
        public event EventHandler<ProcessExitedEventArgs> SessionExited;

        public ScrcpyService(IProcessRunner processRunner, string managedToolsDirectory)
        {
            _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
            if (string.IsNullOrWhiteSpace(managedToolsDirectory))
            {
                throw new ArgumentException("Managed tools directory is required.", nameof(managedToolsDirectory));
            }

            ManagedScrcpyDirectory = Path.Combine(managedToolsDirectory, "scrcpy");
        }

        public ScrcpyArchiveValidationResult ValidateZipArchive(string zipFilePath)
        {
            if (string.IsNullOrWhiteSpace(zipFilePath) || !File.Exists(zipFilePath))
            {
                return new ScrcpyArchiveValidationResult
                {
                    IsValid = false,
                    ErrorMessage = "The selected scrcpy ZIP archive does not exist."
                };
            }

            if (!zipFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return new ScrcpyArchiveValidationResult
                {
                    IsValid = false,
                    ErrorMessage = "Please select an official Windows scrcpy .zip release archive."
                };
            }

            try
            {
                using (var archive = ZipFile.OpenRead(zipFilePath))
                {
                    if (archive.Entries.Count == 0)
                    {
                        return new ScrcpyArchiveValidationResult
                        {
                            IsValid = false,
                            ErrorMessage = "The selected ZIP archive is empty."
                        };
                    }

                    long totalBytes = 0;
                    var fileEntries = new List<ZipArchiveEntry>();
                    var virtualBase = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "scrcpy_validate_root"));
                    var virtualBasePrefix = virtualBase.EndsWith(Path.DirectorySeparatorChar.ToString())
                        ? virtualBase
                        : virtualBase + Path.DirectorySeparatorChar;

                    foreach (var entry in archive.Entries)
                    {
                        var rawName = entry.FullName ?? string.Empty;
                        var normalized = rawName.Replace('\\', '/');

                        // Reject traversal, rooted paths, or drive-qualified paths
                        if (normalized.StartsWith("/", StringComparison.Ordinal) ||
                            normalized.Contains(":") ||
                            normalized.Split('/').Any(seg => seg == ".."))
                        {
                            return new ScrcpyArchiveValidationResult
                            {
                                IsValid = false,
                                ErrorMessage = "Archive rejected: Unsafe file path detected ('" + rawName + "')."
                            };
                        }

                        var combinedPath = Path.GetFullPath(Path.Combine(virtualBase, normalized.Replace('/', Path.DirectorySeparatorChar)));
                        if (!combinedPath.StartsWith(virtualBasePrefix, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(combinedPath, virtualBase, StringComparison.OrdinalIgnoreCase))
                        {
                            return new ScrcpyArchiveValidationResult
                            {
                                IsValid = false,
                                ErrorMessage = "Archive rejected: Extraction path escapes target directory ('" + rawName + "')."
                            };
                        }

                        totalBytes += entry.Length;
                        if (totalBytes > MaxArchiveUncompressedBytes)
                        {
                            return new ScrcpyArchiveValidationResult
                            {
                                IsValid = false,
                                ErrorMessage = "Archive rejected: Uncompressed archive size exceeds safety limit."
                            };
                        }

                        if (!normalized.EndsWith("/", StringComparison.Ordinal) && !string.IsNullOrEmpty(entry.Name))
                        {
                            fileEntries.Add(entry);
                        }
                    }

                    if (fileEntries.Count == 0)
                    {
                        return new ScrcpyArchiveValidationResult
                        {
                            IsValid = false,
                            ErrorMessage = "The ZIP archive contains no files."
                        };
                    }

                    var exeEntry = fileEntries.FirstOrDefault(e =>
                        string.Equals(e.Name, "scrcpy.exe", StringComparison.OrdinalIgnoreCase));

                    if (exeEntry == null)
                    {
                        return new ScrcpyArchiveValidationResult
                        {
                            IsValid = false,
                            ErrorMessage = "Invalid scrcpy archive: 'scrcpy.exe' was not found. Make sure you downloaded an official Windows release ZIP."
                        };
                    }

                    var exeNormalized = exeEntry.FullName.Replace('\\', '/');
                    var lastSlash = exeNormalized.LastIndexOf('/');
                    var rootPrefix = lastSlash >= 0 ? exeNormalized.Substring(0, lastSlash + 1) : string.Empty;

                    // Verify scrcpy-server exists in the same directory as scrcpy.exe
                    var serverEntry = fileEntries.FirstOrDefault(e =>
                    {
                        var norm = e.FullName.Replace('\\', '/');
                        return string.Equals(norm, rootPrefix + "scrcpy-server", StringComparison.OrdinalIgnoreCase) ||
                               (norm.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
                                norm.IndexOf('/', rootPrefix.Length) < 0 &&
                                e.Name.StartsWith("scrcpy-server", StringComparison.OrdinalIgnoreCase));
                    });

                    if (serverEntry == null)
                    {
                        return new ScrcpyArchiveValidationResult
                        {
                            IsValid = false,
                            ErrorMessage = "Invalid scrcpy archive: 'scrcpy-server' was not found alongside 'scrcpy.exe'."
                        };
                    }

                    return new ScrcpyArchiveValidationResult
                    {
                        IsValid = true,
                        RootPrefix = rootPrefix,
                        ExecutableEntryName = exeEntry.FullName,
                        ServerEntryName = serverEntry.FullName,
                        EntryCount = fileEntries.Count,
                        TotalUncompressedBytes = totalBytes
                    };
                }
            }
            catch (InvalidDataException)
            {
                return new ScrcpyArchiveValidationResult
                {
                    IsValid = false,
                    ErrorMessage = "The selected file is not a valid or complete ZIP archive."
                };
            }
            catch (Exception ex)
            {
                return new ScrcpyArchiveValidationResult
                {
                    IsValid = false,
                    ErrorMessage = "Unable to inspect ZIP archive: " + ex.Message
                };
            }
        }

        public async Task<ScrcpyInstallationStatus> ImportFromZipAsync(
            string zipFilePath,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var validation = ValidateZipArchive(zipFilePath);
            if (!validation.IsValid)
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = validation.ErrorMessage
                };
            }

            if (IsMirroring)
            {
                StopMirroring();
            }

            var parentDir = Path.GetDirectoryName(ManagedScrcpyDirectory);
            Directory.CreateDirectory(parentDir);

            var stagingDir = Path.Combine(parentDir, "scrcpy_staging_" + Guid.NewGuid().ToString("N"));
            var backupDir = Path.Combine(parentDir, "scrcpy_backup_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(stagingDir);
                var stagingFull = Path.GetFullPath(stagingDir);
                var stagingPrefix = stagingFull.EndsWith(Path.DirectorySeparatorChar.ToString())
                    ? stagingFull
                    : stagingFull + Path.DirectorySeparatorChar;

                await Task.Run(() =>
                {
                    using (var archive = ZipFile.OpenRead(zipFilePath))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var norm = entry.FullName.Replace('\\', '/');
                            if (norm.EndsWith("/", StringComparison.Ordinal) || string.IsNullOrEmpty(entry.Name))
                            {
                                continue;
                            }

                            var relativePath = norm;
                            if (!string.IsNullOrEmpty(validation.RootPrefix) &&
                                relativePath.StartsWith(validation.RootPrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                relativePath = relativePath.Substring(validation.RootPrefix.Length);
                            }

                            if (string.IsNullOrWhiteSpace(relativePath))
                            {
                                continue;
                            }

                            var targetFile = Path.GetFullPath(Path.Combine(stagingFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                            if (!targetFile.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidOperationException("Archive entry attempted to write outside target directory.");
                            }

                            var targetDir = Path.GetDirectoryName(targetFile);
                            if (!string.IsNullOrEmpty(targetDir))
                            {
                                Directory.CreateDirectory(targetDir);
                            }

                            entry.ExtractToFile(targetFile, true);
                        }
                    }
                }, cancellationToken).ConfigureAwait(false);

                // Verify extracted binary before swapping
                var stagedExe = Path.Combine(stagingDir, "scrcpy.exe");
                if (!File.Exists(stagedExe))
                {
                    throw new InvalidOperationException("Extraction completed without producing scrcpy.exe.");
                }

                // Swap directories safely
                if (Directory.Exists(ManagedScrcpyDirectory))
                {
                    Directory.Move(ManagedScrcpyDirectory, backupDir);
                }

                Directory.Move(stagingDir, ManagedScrcpyDirectory);

                if (Directory.Exists(backupDir))
                {
                    TryDeleteDirectory(backupDir);
                }

                return await ProbeInstallationAsync(
                    Path.Combine(ManagedScrcpyDirectory, "scrcpy.exe"),
                    ScrcpyInstallMode.Managed,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Roll back backup if swap failed
                if (!Directory.Exists(ManagedScrcpyDirectory) && Directory.Exists(backupDir))
                {
                    try { Directory.Move(backupDir, ManagedScrcpyDirectory); } catch { }
                }

                TryDeleteDirectory(stagingDir);

                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = "Failed to import scrcpy archive: " + ex.Message
                };
            }
        }

        public async Task<ScrcpyInstallationStatus> ImportFromDirectoryOrExeAsync(
            string executableOrDirectoryPath,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var resolvedExe = ResolveScrcpyExecutable(executableOrDirectoryPath);
            if (string.IsNullOrWhiteSpace(resolvedExe) || !File.Exists(resolvedExe))
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = "scrcpy.exe was not found at the selected location."
                };
            }

            var sourceDir = Path.GetFullPath(Path.GetDirectoryName(resolvedExe) ?? string.Empty);
            var hasServer = Directory.GetFiles(sourceDir, "scrcpy-server*").Length > 0;
            if (!hasServer)
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = "scrcpy-server was not found next to scrcpy.exe. Select a complete scrcpy installation folder."
                };
            }

            var managedFull = Path.GetFullPath(ManagedScrcpyDirectory);
            if (string.Equals(sourceDir.TrimEnd('\\', '/'), managedFull.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                return await ProbeInstallationAsync(
                    Path.Combine(ManagedScrcpyDirectory, "scrcpy.exe"),
                    ScrcpyInstallMode.Managed,
                    cancellationToken).ConfigureAwait(false);
            }

            if (IsMirroring)
            {
                StopMirroring();
            }

            var parentDir = Path.GetDirectoryName(ManagedScrcpyDirectory);
            Directory.CreateDirectory(parentDir);

            var stagingDir = Path.Combine(parentDir, "scrcpy_staging_" + Guid.NewGuid().ToString("N"));
            var backupDir = Path.Combine(parentDir, "scrcpy_backup_" + Guid.NewGuid().ToString("N"));

            try
            {
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(stagingDir);
                    long totalBytes = 0;
                    var sourcePrefix = sourceDir.EndsWith(Path.DirectorySeparatorChar.ToString())
                        ? sourceDir
                        : sourceDir + Path.DirectorySeparatorChar;

                    foreach (var filePath in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var fullFile = Path.GetFullPath(filePath);
                        if (!fullFile.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        // Guard against copying recursively into self if user selected a parent of ManagedScrcpyDirectory
                        if (fullFile.StartsWith(managedFull, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var fi = new FileInfo(fullFile);
                        totalBytes += fi.Length;
                        if (totalBytes > MaxArchiveUncompressedBytes)
                        {
                            throw new InvalidOperationException("Selected folder exceeds the 512 MB safety ceiling. Select the dedicated scrcpy folder.");
                        }

                        var rel = fullFile.Substring(sourcePrefix.Length);
                        var destFile = Path.Combine(stagingDir, rel);
                        var destParent = Path.GetDirectoryName(destFile);
                        if (!string.IsNullOrEmpty(destParent))
                        {
                            Directory.CreateDirectory(destParent);
                        }

                        File.Copy(fullFile, destFile, true);
                    }
                }, cancellationToken).ConfigureAwait(false);

                if (!File.Exists(Path.Combine(stagingDir, "scrcpy.exe")))
                {
                    throw new InvalidOperationException("Copy completed without scrcpy.exe.");
                }

                if (Directory.Exists(ManagedScrcpyDirectory))
                {
                    Directory.Move(ManagedScrcpyDirectory, backupDir);
                }

                Directory.Move(stagingDir, ManagedScrcpyDirectory);

                if (Directory.Exists(backupDir))
                {
                    TryDeleteDirectory(backupDir);
                }

                return await ProbeInstallationAsync(
                    Path.Combine(ManagedScrcpyDirectory, "scrcpy.exe"),
                    ScrcpyInstallMode.Managed,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!Directory.Exists(ManagedScrcpyDirectory) && Directory.Exists(backupDir))
                {
                    try { Directory.Move(backupDir, ManagedScrcpyDirectory); } catch { }
                }

                TryDeleteDirectory(stagingDir);

                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = "Failed to copy scrcpy locally: " + ex.Message
                };
            }
        }

        public async Task<ScrcpyInstallationStatus> SelectExistingInstallationAsync(
            string executableOrDirectoryPath,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var resolvedExe = ResolveScrcpyExecutable(executableOrDirectoryPath);
            if (string.IsNullOrWhiteSpace(resolvedExe) || !File.Exists(resolvedExe))
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.Custom,
                    ExecutablePath = executableOrDirectoryPath ?? string.Empty,
                    ErrorMessage = "scrcpy.exe was not found at the selected location."
                };
            }

            var dir = Path.GetDirectoryName(resolvedExe);
            var hasServer = Directory.GetFiles(dir, "scrcpy-server*").Length > 0;
            if (!hasServer)
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.Custom,
                    ExecutablePath = resolvedExe,
                    DirectoryPath = dir,
                    ErrorMessage = "scrcpy-server was not found next to scrcpy.exe. Select a complete scrcpy installation folder."
                };
            }

            return await ProbeInstallationAsync(resolvedExe, ScrcpyInstallMode.Custom, cancellationToken)
                .ConfigureAwait(false);
        }

        public void RemoveManagedInstallation()
        {
            if (IsMirroring)
            {
                StopMirroring();
            }

            if (Directory.Exists(ManagedScrcpyDirectory))
            {
                Directory.Delete(ManagedScrcpyDirectory, true);
            }
        }

        public async Task<ScrcpyInstallationStatus> GetStatusAsync(
            ScrcpyInstallMode mode,
            string customPath,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (mode == ScrcpyInstallMode.Managed)
            {
                var managedExe = Path.Combine(ManagedScrcpyDirectory, "scrcpy.exe");
                if (File.Exists(managedExe))
                {
                    return await ProbeInstallationAsync(managedExe, ScrcpyInstallMode.Managed, cancellationToken)
                        .ConfigureAwait(false);
                }

                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = ScrcpyInstallMode.None,
                    ErrorMessage = "Managed scrcpy copy is not installed. Import an official Windows scrcpy ZIP archive in Settings."
                };
            }

            if (mode == ScrcpyInstallMode.Custom && !string.IsNullOrWhiteSpace(customPath))
            {
                return await SelectExistingInstallationAsync(customPath, cancellationToken).ConfigureAwait(false);
            }

            // Check if a managed copy already exists even if mode was None
            var fallbackManaged = Path.Combine(ManagedScrcpyDirectory, "scrcpy.exe");
            if (File.Exists(fallbackManaged))
            {
                return await ProbeInstallationAsync(fallbackManaged, ScrcpyInstallMode.Managed, cancellationToken)
                    .ConfigureAwait(false);
            }

            return new ScrcpyInstallationStatus
            {
                IsInstalled = false,
                Mode = ScrcpyInstallMode.None,
                ErrorMessage = "scrcpy is not configured. Import an official Windows scrcpy ZIP archive or select an existing installation in Settings."
            };
        }

        public ScrcpyCommandBuildResult BuildLaunchCommand(
            string deviceSerial,
            ScrcpyLaunchOptions options,
            ScrcpyCapabilities capabilities)
        {
            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new ArgumentException("Device serial is required to launch scrcpy.", nameof(deviceSerial));
            }

            var opts = options ?? new ScrcpyLaunchOptions();
            var caps = capabilities ?? new ScrcpyCapabilities();
            var hasFlagProbe = caps.SupportedFlags != null && caps.SupportedFlags.Count > 0;

            var args = new List<string> { "-s", deviceSerial };
            var warnings = new List<string>();

            bool IsSupported(string flag)
            {
                return !hasFlagProbe || caps.SupportsFlag(flag);
            }

            if (!string.IsNullOrWhiteSpace(opts.WindowTitle))
            {
                if (IsSupported("--window-title"))
                {
                    args.Add("--window-title=" + opts.WindowTitle.Trim());
                }
                else
                {
                    warnings.Add("Window title option (--window-title) is not supported by this scrcpy version.");
                }
            }

            if (opts.MaxResolution.HasValue && opts.MaxResolution.Value > 0)
            {
                if (IsSupported("--max-size"))
                {
                    args.Add("--max-size=" + opts.MaxResolution.Value);
                }
                else
                {
                    warnings.Add("Max resolution option (--max-size) is not supported by this scrcpy version.");
                }
            }

            if (opts.MaxFps.HasValue && opts.MaxFps.Value > 0)
            {
                if (IsSupported("--max-fps"))
                {
                    args.Add("--max-fps=" + opts.MaxFps.Value);
                }
                else
                {
                    warnings.Add("Max frame rate option (--max-fps) is not supported by this scrcpy version.");
                }
            }

            // Orientation handling across scrcpy 1.x / 2.x / 3.x
            if (!string.IsNullOrWhiteSpace(opts.Orientation) &&
                !string.Equals(opts.Orientation, "Default", StringComparison.OrdinalIgnoreCase))
            {
                var deg = opts.Orientation.Trim();
                if (caps.SupportsDisplayOrientation || (!hasFlagProbe))
                {
                    args.Add("--display-orientation=" + deg);
                }
                else if (caps.SupportsOrientation)
                {
                    args.Add("--orientation=" + deg);
                }
                else if (caps.SupportsCaptureOrientation)
                {
                    args.Add("--capture-orientation=" + deg);
                }
                else if (caps.SupportsRotation)
                {
                    var rotIndex = MapDegreesToLegacyRotation(deg);
                    if (rotIndex >= 0)
                    {
                        args.Add("--rotation=" + rotIndex);
                    }
                    else
                    {
                        warnings.Add("Orientation '" + deg + "' could not be mapped to --rotation.");
                    }
                }
                else
                {
                    warnings.Add("Screen orientation option is not supported by this scrcpy version.");
                }
            }

            // Audio forwarding
            if (!opts.EnableAudio)
            {
                if (IsSupported("--no-audio"))
                {
                    args.Add("--no-audio");
                }
                else
                {
                    warnings.Add("Audio disabling (--no-audio) is not needed or not supported by this scrcpy version.");
                }
            }
            else if (hasFlagProbe && !caps.SupportsNoAudio)
            {
                warnings.Add("This scrcpy version does not report audio forwarding support (scrcpy 2.0+ and Android 11+ are required for audio).");
            }

            // Recording
            if (!string.IsNullOrWhiteSpace(opts.RecordingPath))
            {
                if (IsSupported("--record"))
                {
                    args.Add("--record=" + opts.RecordingPath.Trim());
                    if (opts.NoWindowWhenRecording)
                    {
                        if (caps.SupportsNoWindow || !hasFlagProbe)
                        {
                            args.Add("--no-window");
                        }
                        else if (caps.SupportsNoDisplay)
                        {
                            args.Add("--no-display");
                        }
                        else
                        {
                            warnings.Add("Headless recording (--no-window / --no-display) is not supported by this scrcpy version.");
                        }
                    }
                }
                else
                {
                    warnings.Add("Recording (--record) is not supported by this scrcpy version.");
                }
            }

            // Display behavior options
            if (opts.StayAwake)
            {
                if (IsSupported("--stay-awake")) args.Add("--stay-awake");
                else warnings.Add("--stay-awake is not supported by this scrcpy version.");
            }

            if (opts.TurnScreenOff)
            {
                if (IsSupported("--turn-screen-off")) args.Add("--turn-screen-off");
                else warnings.Add("--turn-screen-off is not supported by this scrcpy version.");
            }

            if (opts.AlwaysOnTop)
            {
                if (IsSupported("--always-on-top")) args.Add("--always-on-top");
                else warnings.Add("--always-on-top is not supported by this scrcpy version.");
            }

            if (opts.Fullscreen)
            {
                if (IsSupported("--fullscreen")) args.Add("--fullscreen");
                else warnings.Add("--fullscreen is not supported by this scrcpy version.");
            }

            if (opts.Borderless)
            {
                if (IsSupported("--window-borderless")) args.Add("--window-borderless");
                else warnings.Add("--window-borderless is not supported by this scrcpy version.");
            }

            if (opts.ReadOnly)
            {
                if (IsSupported("--no-control")) args.Add("--no-control");
                else warnings.Add("--no-control is not supported by this scrcpy version.");
            }

            if (!string.IsNullOrWhiteSpace(opts.DisplayId))
            {
                var id = opts.DisplayId.Trim();
                if (caps.SupportsDisplayId || !hasFlagProbe)
                {
                    args.Add("--display-id=" + id);
                }
                else if (caps.SupportsLegacyDisplay)
                {
                    args.Add("--display=" + id);
                }
                else
                {
                    warnings.Add("Display ID selection is not supported by this scrcpy version.");
                }
            }

            return new ScrcpyCommandBuildResult
            {
                Arguments = args,
                Warnings = warnings,
                DisplayCommand = "scrcpy " + ProcessArgumentBuilder.Build(args)
            };
        }

        public ScrcpyCommandBuildResult StartMirroring(
            string deviceSerial,
            ScrcpyInstallationStatus installationStatus,
            ScrcpyLaunchOptions options,
            string adbExecutablePath)
        {
            if (installationStatus == null || !installationStatus.IsInstalled ||
                string.IsNullOrWhiteSpace(installationStatus.ExecutablePath) ||
                !File.Exists(installationStatus.ExecutablePath))
            {
                throw new InvalidOperationException("scrcpy is not installed or configured. Please configure scrcpy in Settings first.");
            }

            if (string.IsNullOrWhiteSpace(deviceSerial))
            {
                throw new InvalidOperationException("Select an online Android device before mirroring.");
            }

            StopMirroring();

            var command = BuildLaunchCommand(deviceSerial, options, installationStatus.Capabilities);
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(adbExecutablePath) && File.Exists(adbExecutablePath))
            {
                // Keep ADB executable selection consistent between this utility and scrcpy
                env["ADB"] = adbExecutablePath;
            }

            var request = new ProcessExecutionRequest(installationStatus.ExecutablePath, command.Arguments)
            {
                WorkingDirectory = Path.GetDirectoryName(installationStatus.ExecutablePath),
                EnvironmentVariables = env
            };

            ILongRunningProcess proc;
            lock (_sessionLock)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(ScrcpyService));
                }

                proc = _processRunner.CreateLongRunningProcess(request);
                _activeSession = proc;
                _activeMirrorSerial = deviceSerial;
            }

            proc.OutputReceived += OnSessionOutput;
            proc.ErrorReceived += OnSessionOutput;
            proc.Exited += OnSessionExited;

            try
            {
                proc.Start();
            }
            catch
            {
                StopMirroring();
                throw;
            }

            return command;
        }

        public void StopMirroring()
        {
            ILongRunningProcess proc;
            lock (_sessionLock)
            {
                proc = _activeSession;
                _activeSession = null;
                _activeMirrorSerial = string.Empty;
            }

            if (proc != null)
            {
                proc.OutputReceived -= OnSessionOutput;
                proc.ErrorReceived -= OnSessionOutput;
                proc.Exited -= OnSessionExited;

                try { proc.Stop(); } catch { }
                try { proc.Dispose(); } catch { }
            }
        }

        private void OnSessionOutput(object sender, ProcessOutputEventArgs e)
        {
            var handler = SessionOutputReceived;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnSessionExited(object sender, ProcessExitedEventArgs e)
        {
            ILongRunningProcess proc = null;
            lock (_sessionLock)
            {
                if (ReferenceEquals(_activeSession, sender))
                {
                    proc = _activeSession;
                    _activeSession = null;
                    _activeMirrorSerial = string.Empty;
                }
            }

            if (proc != null)
            {
                proc.OutputReceived -= OnSessionOutput;
                proc.ErrorReceived -= OnSessionOutput;
                proc.Exited -= OnSessionExited;
                try { proc.Dispose(); } catch { }
            }

            var handler = SessionExited;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private async Task<ScrcpyInstallationStatus> ProbeInstallationAsync(
            string exePath,
            ScrcpyInstallMode mode,
            CancellationToken cancellationToken)
        {
            var dir = Path.GetDirectoryName(exePath) ?? string.Empty;
            var versionReq = new ProcessExecutionRequest(exePath, new[] { "--version" })
            {
                WorkingDirectory = dir,
                Timeout = TimeSpan.FromSeconds(8)
            };

            var helpReq = new ProcessExecutionRequest(exePath, new[] { "--help" })
            {
                WorkingDirectory = dir,
                Timeout = TimeSpan.FromSeconds(8)
            };

            var versionTask = _processRunner.ExecuteAsync(versionReq, cancellationToken);
            var helpTask = _processRunner.ExecuteAsync(helpReq, cancellationToken);
            await Task.WhenAll(versionTask, helpTask).ConfigureAwait(false);

            var versionRes = versionTask.Result;
            if (versionRes.StartFailed)
            {
                return new ScrcpyInstallationStatus
                {
                    IsInstalled = false,
                    Mode = mode,
                    ExecutablePath = exePath,
                    DirectoryPath = dir,
                    ErrorMessage = "Failed to execute scrcpy.exe: " + versionRes.CombinedError
                };
            }

            var caps = ScrcpyOutputParser.ParseCapabilities(
                versionRes.StandardOutput + "\n" + versionRes.StandardError,
                helpTask.Result.StandardOutput + "\n" + helpTask.Result.StandardError);

            return new ScrcpyInstallationStatus
            {
                IsInstalled = true,
                Mode = mode,
                ExecutablePath = exePath,
                DirectoryPath = dir,
                VersionText = caps.VersionText,
                Capabilities = caps,
                ErrorMessage = string.Empty
            };
        }

        private static string ResolveScrcpyExecutable(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            var trimmed = path.Trim().Trim('"');
            if (Directory.Exists(trimmed))
            {
                return Path.Combine(trimmed, "scrcpy.exe");
            }

            return trimmed;
        }

        private static int MapDegreesToLegacyRotation(string degrees)
        {
            switch (degrees)
            {
                case "0": return 0;
                case "90": return 1;
                case "180": return 2;
                case "270": return 3;
                default: return -1;
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            lock (_sessionLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            StopMirroring();
        }
    }
}
