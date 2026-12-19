using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using AndroidUtility.Core.Services;
using AndroidUtility.Core.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class ScrcpyConsoleAndSettingsTests
    {
        [TestMethod]
        public void ScrcpyArchiveValidator_AcceptsValidNestedArchiveAndRejectsInvalidOrTraversalArchives()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_ScrcpyTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var runner = new FakeProcessRunner(_ => new ProcessExecutionResult
                {
                    ExitCode = 0,
                    StandardOutput = "scrcpy 3.1\n--window-title --max-size --max-fps --display-orientation --no-audio --record --stay-awake --display-id"
                });
                var service = new ScrcpyService(runner, tempDir);

                // 1. Valid official-style nested archive
                var validZip = Path.Combine(tempDir, "scrcpy-win64-v3.1.zip");
                using (var z = ZipFile.Open(validZip, ZipArchiveMode.Create))
                {
                    AddEntry(z, "scrcpy-win64-v3.1/scrcpy.exe", "MZ");
                    AddEntry(z, "scrcpy-win64-v3.1/scrcpy-server", "SERVER");
                    AddEntry(z, "scrcpy-win64-v3.1/SDL2.dll", "DLL");
                }
                var validResult = service.ValidateZipArchive(validZip);
                Assert.IsTrue(validResult.IsValid, validResult.ErrorMessage);
                Assert.AreEqual("scrcpy-win64-v3.1/", validResult.RootPrefix);

                // 2. Missing scrcpy-server
                var missingServerZip = Path.Combine(tempDir, "missing-server.zip");
                using (var z = ZipFile.Open(missingServerZip, ZipArchiveMode.Create))
                {
                    AddEntry(z, "scrcpy.exe", "MZ");
                }
                var missingServerResult = service.ValidateZipArchive(missingServerZip);
                Assert.IsFalse(missingServerResult.IsValid);
                Assert.IsTrue(missingServerResult.ErrorMessage.Contains("scrcpy-server"));

                // 3. Zip-Slip path traversal attack
                var traversalZip = Path.Combine(tempDir, "traversal.zip");
                using (var z = ZipFile.Open(traversalZip, ZipArchiveMode.Create))
                {
                    AddEntry(z, "scrcpy.exe", "MZ");
                    AddEntry(z, "scrcpy-server", "SERVER");
                    AddEntry(z, "../../evil.dll", "BAD");
                }
                var traversalResult = service.ValidateZipArchive(traversalZip);
                Assert.IsFalse(traversalResult.IsValid);
                Assert.IsTrue(traversalResult.ErrorMessage.Contains("Unsafe file path"));

                // 4. Corrupt ZIP
                var corruptZip = Path.Combine(tempDir, "corrupt.zip");
                File.WriteAllText(corruptZip, "not a zip file");
                var corruptResult = service.ValidateZipArchive(corruptZip);
                Assert.IsFalse(corruptResult.IsValid);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public async Task ScrcpyService_ImportsExtractsBuildsVersionAwareCommandAndPassesAdbEnv()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_ScrcpyImport_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var fakeAdb = Path.Combine(tempDir, "my platform tools", "adb.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(fakeAdb));
                File.WriteAllText(fakeAdb, "fake");

                var zipPath = Path.Combine(tempDir, "scrcpy-win64-v3.1.zip");
                using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    AddEntry(z, "scrcpy-win64-v3.1/scrcpy.exe", "MZ");
                    AddEntry(z, "scrcpy-win64-v3.1/scrcpy-server", "SERVER");
                }

                var runner = new FakeProcessRunner(req =>
                {
                    if (req.Arguments.Contains("--version"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "scrcpy 3.1 <https://github.com/Genymobile/scrcpy>" };
                    }
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "--window-title --max-size --max-fps --display-orientation --no-audio --record --no-window --stay-awake --turn-screen-off --display-id"
                    };
                });

                using (var service = new ScrcpyService(runner, tempDir))
                {
                    var status = await service.ImportFromZipAsync(zipPath);
                    Assert.IsTrue(status.IsInstalled, status.ErrorMessage);
                    Assert.AreEqual(ScrcpyInstallMode.Managed, status.Mode);
                    Assert.AreEqual("scrcpy 3.1", status.VersionText);
                    Assert.IsTrue(File.Exists(Path.Combine(service.ManagedScrcpyDirectory, "scrcpy.exe")));

                    var launchOpts = new ScrcpyLaunchOptions
                    {
                        WindowTitle = "Pixel 8 Pro",
                        MaxResolution = 1280,
                        MaxFps = 60,
                        Orientation = "90",
                        EnableAudio = false,
                        RecordingPath = Path.Combine(tempDir, "my recording.mp4"),
                        NoWindowWhenRecording = true,
                        StayAwake = true,
                        DisplayId = "1"
                    };

                    var built = service.StartMirroring("PIXEL-SERIAL", status, launchOpts, fakeAdb);
                    Assert.IsTrue(service.IsMirroring);
                    Assert.AreEqual("PIXEL-SERIAL", service.ActiveMirrorSerial);
                    Assert.AreEqual("-s", built.Arguments[0]);
                    Assert.AreEqual("PIXEL-SERIAL", built.Arguments[1]);
                    Assert.IsTrue(built.Arguments.Contains("--max-size=1280"));
                    Assert.IsTrue(built.Arguments.Contains("--max-fps=60"));
                    Assert.IsTrue(built.Arguments.Contains("--display-orientation=90"));
                    Assert.IsTrue(built.Arguments.Contains("--no-audio"));
                    Assert.IsTrue(built.Arguments.Contains("--no-window"));
                    Assert.IsTrue(built.Arguments.Contains("--display-id=1"));

                    var startedProc = runner.CreatedLongRunning.Last();
                    Assert.IsNotNull(startedProc.Request.EnvironmentVariables);
                    Assert.AreEqual(fakeAdb, startedProc.Request.EnvironmentVariables["ADB"]);

                    // Verify legacy scrcpy 1.x gracefully maps orientation & warns on audio
                    var capsV1 = ScrcpyOutputParser.ParseCapabilities("scrcpy 1.25", "--window-title --max-size --rotation --display");
                    var legacyCmd = service.BuildLaunchCommand("SER1", new ScrcpyLaunchOptions
                    {
                        Orientation = "90",
                        EnableAudio = true,
                        DisplayId = "2"
                    }, capsV1);
                    Assert.IsTrue(legacyCmd.Arguments.Contains("--rotation=1"));
                    Assert.IsTrue(legacyCmd.Arguments.Contains("--display=2"));
                    Assert.IsTrue(legacyCmd.Warnings.Any(w => w.Contains("audio")));

                    service.RemoveManagedInstallation();
                    Assert.IsFalse(Directory.Exists(service.ManagedScrcpyDirectory));
                }
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public void AdbConsoleService_PlansHostDeviceQuotedPathsAndInteractiveLimitations()
        {
            var runner = new FakeProcessRunner(_ => new ProcessExecutionResult { ExitCode = 0 });
            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");

            using (var console = new AdbConsoleService(adb))
            {
                // Host command works without active device
                var hostPlan = console.PlanCommand("adb devices -l", string.Empty);
                Assert.AreEqual(AdbCommandScope.Host, hostPlan.Scope);
                Assert.IsTrue(hostPlan.CanExecute);
                CollectionAssert.AreEqual(new[] { "devices", "-l" }, hostPlan.EffectiveArguments);

                // Device command without active device is blocked cleanly
                var noDevPlan = console.PlanCommand("shell getprop ro.product.model", string.Empty);
                Assert.AreEqual(AdbCommandScope.Invalid, noDevPlan.Scope);
                Assert.IsFalse(noDevPlan.CanExecute);

                // Device command with spaces & quoted path routes to active device
                var pushPlan = console.PlanCommand("push \"C:\\My Builds\\app release.apk\" \"/sdcard/My Folder/app.apk\"", "SER-99");
                Assert.AreEqual(AdbCommandScope.Device, pushPlan.Scope);
                Assert.AreEqual("SER-99", pushPlan.TargetSerial);
                Assert.AreEqual(3, pushPlan.EffectiveArguments.Count);
                Assert.AreEqual(@"C:\My Builds\app release.apk", pushPlan.EffectiveArguments[1]);
                Assert.AreEqual("/sdcard/My Folder/app.apk", pushPlan.EffectiveArguments[2]);

                // Mismatched manual -s is rejected to uphold single-device session invariant
                var wrongTarget = console.PlanCommand("-s OTHER-DEV shell id", "SER-99");
                Assert.AreEqual(AdbCommandScope.Invalid, wrongTarget.Scope);

                // Interactive bare shell produces clear explanation
                var interactive = console.PlanCommand("shell", "SER-99");
                Assert.AreEqual(AdbCommandScope.InteractiveUnsupported, interactive.Scope);
                Assert.IsTrue(interactive.Explanation.Contains("non-interactive"));
            }
        }

        [TestMethod]
        public void SettingsService_PersistsAndRecoversFromMissingOrCorruptFile()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_Settings_" + Guid.NewGuid().ToString("N"));
            try
            {
                var svc = new SettingsService(tempDir, isPortableMode: true);

                // Missing file returns valid defaults
                var initial = svc.Load();
                Assert.AreEqual(10000, initial.LogcatMaxEntries);
                Assert.AreEqual(AppAppearanceMode.System, initial.AppearanceMode);

                // Round-trip save and load
                initial.AdbExecutablePath = @"C:\Tools With Spaces\platform-tools\adb.exe";
                initial.AppearanceMode = AppAppearanceMode.Dark;
                initial.LogcatMaxEntries = 25000;
                initial.WindowWidth = 1440;
                initial.ScrcpyOptions.MaxFps = 60;
                initial.SavedWirelessEndpoints.Add(new SavedWirelessEndpoint
                {
                    Endpoint = "192.168.1.50:5555",
                    LastKnownName = "VNPT SmartBox 2x",
                    AutoReconnect = false
                });
                svc.Save(initial);

                var reloaded = svc.Load();
                Assert.AreEqual(initial.AdbExecutablePath, reloaded.AdbExecutablePath);
                Assert.AreEqual(AppAppearanceMode.Dark, reloaded.AppearanceMode);
                Assert.AreEqual(25000, reloaded.LogcatMaxEntries);
                Assert.AreEqual(1440, reloaded.WindowWidth);
                Assert.AreEqual(60, reloaded.ScrcpyOptions.MaxFps);
                Assert.AreEqual(1, reloaded.SavedWirelessEndpoints.Count);
                Assert.AreEqual("192.168.1.50:5555", reloaded.SavedWirelessEndpoints[0].Endpoint);

                // Corrupt JSON falls back cleanly without crashing
                File.WriteAllText(svc.SettingsFilePath, "{corrupt json!!!");
                var recovered = svc.Load();
                Assert.AreEqual(10000, recovered.LogcatMaxEntries);

                // Clean portable bin/ subfolder layout resolves Data/ next to portable.mode in parent folder
                var binDir = Path.Combine(tempDir, "bin");
                Directory.CreateDirectory(binDir);
                File.WriteAllText(Path.Combine(tempDir, AppConstants.PortableMarkerFileName), "portable");
                var detected = SettingsService.DetectDataDirectory(binDir, out var isPortableDetected);
                Assert.IsTrue(isPortableDetected);
                Assert.AreEqual(Path.Combine(tempDir, "Data"), detected);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public async Task ProcessRunner_AndAdbService_HandleMissingExecutableAndFailuresGracefully()
        {
            using (var realRunner = new ProcessRunner())
            {
                var missingRes = await realRunner.ExecuteAsync(
                    new ProcessExecutionRequest(@"C:\NonExistent_AndroidUtility_Dir\missing_adb.exe", new[] { "version" }));

                Assert.IsFalse(missingRes.IsSuccess);
                Assert.IsTrue(missingRes.StartFailed);
                Assert.IsFalse(string.IsNullOrWhiteSpace(missingRes.CombinedError));

                // Missing ADB service validation returns readable error
                var adb = new AdbService(realRunner);
                adb.SetConfiguredAdbPath(@"C:\NonExistent_AndroidUtility_Dir\adb.exe");
                var env = await adb.ValidateAdbAsync();
                Assert.IsFalse(env.IsAvailable);
                Assert.IsTrue(env.ErrorMessage.Contains("does not exist"));

                // Real ProcessArgumentBuilder handles trailing backslashes and spaces cleanly
                var quoted = ProcessArgumentBuilder.QuoteArgument(@"C:\My Folder\");
                Assert.AreEqual("\"C:\\My Folder\\\\\"", quoted);
            }
        }

        private static void AddEntry(ZipArchive archive, string fullName, string content)
        {
            var entry = archive.CreateEntry(fullName);
            using (var writer = new StreamWriter(entry.Open()))
            {
                writer.Write(content);
            }
        }
    }
}
