using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using AndroidUtility.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class V110FeaturesTests
    {
        [TestMethod]
        public async Task DeviceInfoService_SafeEditsValidateBoundsAndRunTargetedAdbCommands()
        {
            var commands = new List<string>();
            var runner = new FakeProcessRunner(req =>
            {
                commands.Add(string.Join(" ", req.Arguments));
                return new ProcessExecutionResult { ExitCode = 0, StandardOutput = string.Empty };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var svc = new DeviceInfoService(adb);

            // Out-of-bounds resolution and density must be rejected before invoking ADB
            var badRes = await svc.SetDisplayResolutionAsync("DEV-1", 10, 10);
            Assert.IsFalse(badRes.Success);
            var badDpi = await svc.SetDisplayDensityAsync("DEV-1", 2000);
            Assert.IsFalse(badDpi.Success);
            Assert.AreEqual(0, commands.Count);

            // Valid edits + resets target exact device serial
            Assert.IsTrue((await svc.SetDisplayResolutionAsync("DEV-1", 1920, 1080)).Success);
            Assert.IsTrue((await svc.ResetDisplayResolutionAsync("DEV-1")).Success);
            Assert.IsTrue((await svc.SetDisplayDensityAsync("DEV-1", 320)).Success);
            Assert.IsTrue((await svc.ResetDisplayDensityAsync("DEV-1")).Success);
            Assert.IsTrue((await svc.SetDeviceNameAsync("DEV-1", "Living Room TV")).Success);

            CollectionAssert.Contains(commands, "-s DEV-1 shell wm size 1920x1080");
            CollectionAssert.Contains(commands, "-s DEV-1 shell wm size reset");
            CollectionAssert.Contains(commands, "-s DEV-1 shell wm density 320");
            CollectionAssert.Contains(commands, "-s DEV-1 shell wm density reset");
            Assert.IsTrue(commands.Any(c => c.StartsWith("-s DEV-1 shell settings put global device_name 'Living Room TV'")));

            // DisplayInfo parser extracts numeric physical & override dimensions
            var disp = DeviceInfoParser.ParseDisplayInfo(
                "Physical size: 1280x720\nOverride size: 1920x1080\n",
                "Physical density: 160\nOverride density: 240\n",
                string.Empty,
                new Dictionary<string, string>());
            Assert.AreEqual(1280, disp.PhysicalWidth);
            Assert.AreEqual(720, disp.PhysicalHeight);
            Assert.AreEqual(1920, disp.OverrideWidth);
            Assert.AreEqual(1080, disp.OverrideHeight);
            Assert.AreEqual(160, disp.PhysicalDensity);
            Assert.AreEqual(240, disp.OverrideDensity);
            Assert.AreEqual(1920, disp.EffectiveWidth);
            Assert.AreEqual(240, disp.EffectiveDensity);
        }

        [TestMethod]
        public async Task AppBackupService_StrictlyBindsBackupsToDeviceAndRestoresSplitAndSystemApps()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "AndroidUtility_BackupTest_" + Guid.NewGuid().ToString("N"));
            var commands = new List<string>();
            try
            {
                var runner = new FakeProcessRunner(req =>
                {
                    var joined = string.Join(" ", req.Arguments);
                    commands.Add(joined);

                    if (joined.Contains("pm path com.example.splitapp"))
                    {
                        return new ProcessExecutionResult
                        {
                            ExitCode = 0,
                            StandardOutput = "package:/data/app/com.example.splitapp/base.apk\npackage:/data/app/com.example.splitapp/split_config.arm64.apk\n"
                        };
                    }

                    if (req.Arguments.Count >= 5 && req.Arguments[2] == "pull")
                    {
                        var destLocal = req.Arguments[4];
                        File.WriteAllBytes(destLocal, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x01, 0x02 });
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "1 file pulled." };
                    }

                    if (joined.Contains("install-multiple"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "Success" };
                    }

                    if (joined.Contains("cmd package install-existing --user 0 com.oem.bloat"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "Package com.oem.bloat installed for user: 0" };
                    }

                    if (joined.Contains("pm enable com.oem.bloat"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "Package com.oem.bloat new state: enabled" };
                    }

                    if (joined.Contains("pm list packages -u -s"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "package:com.android.settings\npackage:com.oem.bloat\n" };
                    }

                    if (joined.Contains("pm list packages -s"))
                    {
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "package:com.android.settings\n" };
                    }

                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "Success" };
                });

                var adb = new AdbService(runner, _ => true, _ => false);
                adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
                var appSvc = new AppManagementService(adb);
                var backupSvc = new AppBackupService(adb, appSvc, tempRoot);

                // 1. Back up a split-APK user app on Device A (connected via Wi-Fi, hardware serial HW-DEV-A)
                var splitApp = new InstalledApplication
                {
                    PackageName = "com.example.splitapp",
                    ApplicationName = "Split App",
                    VersionName = "3.2.1",
                    IsSystemApp = false
                };

                var bkRes = await backupSvc.BackupApplicationAsync(
                    "192.168.1.3:5555", "HW-DEV-A", "Rockchip Box", splitApp, markAsForceUninstalledForUser0: false);
                Assert.IsTrue(bkRes.Success);
                Assert.AreEqual(2, bkRes.Record.ApkFileNames.Count);

                // 2. Backups are strictly visible ONLY on HW-DEV-A (never on HW-DEV-B!)
                var devABackups = backupSvc.GetBackupsForDevice("HW-DEV-A");
                var devBBackups = backupSvc.GetBackupsForDevice("HW-DEV-B");
                Assert.AreEqual(1, devABackups.Count);
                Assert.AreEqual(0, devBBackups.Count);

                // 3. Cross-device restore attempt MUST be rejected
                var crossRestore = await backupSvc.RestoreBackupAsync("USB-DEV-B", "HW-DEV-B", devABackups[0]);
                Assert.IsFalse(crossRestore.Success);
                Assert.IsTrue(crossRestore.Details.IndexOf("cannot be restored", StringComparison.OrdinalIgnoreCase) >= 0);

                // 4. Same-device restore succeeds via install-multiple (even when connected over USB instead of Wi-Fi!)
                var sameRestore = await backupSvc.RestoreBackupAsync("HW-DEV-A", "HW-DEV-A", devABackups[0]);
                Assert.IsTrue(sameRestore.Success);
                Assert.IsTrue(commands.Any(c => c.StartsWith("-s HW-DEV-A install-multiple")));

                // 5. Force-uninstalled system app backup & restore via install-existing + enable
                var sysApp = new InstalledApplication
                {
                    PackageName = "com.oem.bloat",
                    ApplicationName = "OEM Bloat",
                    IsSystemApp = true
                };
                var sysBk = await backupSvc.BackupApplicationAsync("192.168.1.3:5555", "HW-DEV-A", "Rockchip Box", sysApp, markAsForceUninstalledForUser0: true);
                Assert.IsTrue(sysBk.Success);
                var sysRestore = await backupSvc.RestoreBackupAsync("192.168.1.3:5555", "HW-DEV-A", sysBk.Record);
                Assert.IsTrue(sysRestore.Success);
                Assert.IsTrue(commands.Any(c => c.Contains("cmd package install-existing --user 0 com.oem.bloat")));

                // 6. Uninstalled system packages detection accurately returns only removed system apps
                var uninstalledSys = await appSvc.GetUninstalledSystemPackagesAsync("192.168.1.3:5555");
                CollectionAssert.AreEqual(new[] { "com.oem.bloat" }, uninstalledSys.ToList());

                // 7. Disable / Enable / ForceUninstall commands target exact device
                Assert.IsTrue((await appSvc.DisableApplicationAsync("192.168.1.3:5555", "com.oem.bloat")).Success);
                Assert.IsTrue((await appSvc.EnableApplicationAsync("192.168.1.3:5555", "com.oem.bloat")).Success);
                Assert.IsTrue((await appSvc.ForceUninstallForUserAsync("192.168.1.3:5555", "com.oem.bloat")).Success);
                Assert.IsTrue(commands.Any(c => c == "-s 192.168.1.3:5555 shell pm disable-user --user 0 com.oem.bloat"));
                Assert.IsTrue(commands.Any(c => c == "-s 192.168.1.3:5555 shell pm uninstall --user 0 com.oem.bloat"));

                // 8. Delete backup rejects wrong device and succeeds for owning device
                Assert.IsFalse(backupSvc.DeleteBackup("HW-DEV-B", devABackups[0]));
                Assert.IsTrue(backupSvc.DeleteBackup("HW-DEV-A", devABackups[0]));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public async Task ScrcpyService_ImportFromDirectoryOrExe_CopiesLocallyAndSurvivesSourceDeletion()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "AndroidUtility_ScrcpyCopy_" + Guid.NewGuid().ToString("N"));
            var externalDir = Path.Combine(tempRoot, "Downloads", "scrcpy-win64-v3.1");
            var managedTools = Path.Combine(tempRoot, "AppData", "tools");

            try
            {
                Directory.CreateDirectory(externalDir);
                File.WriteAllText(Path.Combine(externalDir, "scrcpy.exe"), "fake-exe");
                File.WriteAllText(Path.Combine(externalDir, "scrcpy-server"), "fake-server");
                File.WriteAllText(Path.Combine(externalDir, "SDL2.dll"), "fake-sdl2");

                var runner = new FakeProcessRunner(req =>
                {
                    if (req.Arguments.Contains("--version"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "scrcpy 3.1 <https://github.com/Genymobile/scrcpy>" };
                    if (req.Arguments.Contains("--help"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "--window-title --max-size --max-fps --no-audio" };
                    return new ProcessExecutionResult { ExitCode = 0 };
                });

                using (var svc = new ScrcpyService(runner, managedTools))
                {
                    var status = await svc.ImportFromDirectoryOrExeAsync(Path.Combine(externalDir, "scrcpy.exe"));
                    Assert.IsTrue(status.IsInstalled);
                    Assert.AreEqual(ScrcpyInstallMode.Managed, status.Mode);
                    Assert.AreEqual("scrcpy 3.1", status.VersionText);
                    Assert.IsTrue(status.ExecutablePath.StartsWith(svc.ManagedScrcpyDirectory, StringComparison.OrdinalIgnoreCase));
                    Assert.IsTrue(File.Exists(Path.Combine(svc.ManagedScrcpyDirectory, "SDL2.dll")));

                    // Delete the original external Downloads folder — managed local copy MUST remain completely intact!
                    Directory.Delete(externalDir, true);
                    Assert.IsFalse(Directory.Exists(externalDir));

                    var statusAfterDelete = await svc.GetStatusAsync(ScrcpyInstallMode.Managed, string.Empty);
                    Assert.IsTrue(statusAfterDelete.IsInstalled);
                    Assert.AreEqual("scrcpy 3.1", statusAfterDelete.VersionText);
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }
    }
}
