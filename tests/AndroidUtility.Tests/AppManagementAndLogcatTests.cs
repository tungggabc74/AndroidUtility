using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using AndroidUtility.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class AppManagementAndLogcatTests
    {
        [TestMethod]
        public void PackageInfoParser_ParsesPathsContainingEqualsAndDumpsysMetadata()
        {
            const string pmListF =
                "package:/data/app/~~abc==/com.example.demo-xyz==/base.apk=com.example.demo\n" +
                "package:/system/priv-app/Settings/Settings.apk=com.android.settings\n";

            var pathMap = PackageInfoParser.ParsePackagesWithPaths(pmListF);
            Assert.AreEqual(2, pathMap.Count);
            Assert.AreEqual("/data/app/~~abc==/com.example.demo-xyz==/base.apk", pathMap["com.example.demo"]);
            Assert.AreEqual("/system/priv-app/Settings/Settings.apk", pathMap["com.android.settings"]);

            const string dumpsys =
                "  Package [com.example.demo] (12345):\n" +
                "    userId=10234\n" +
                "    codePath=/data/app/~~abc==/com.example.demo-xyz==\n" +
                "    versionCode=42 minSdk=24 targetSdk=34\n" +
                "    versionName=2.4.1\n" +
                "    firstInstallTime=2025-01-01 10:00:00\n" +
                "    lastUpdateTime=2025-06-15 14:22:10\n" +
                "    installerPackageName=com.android.vending\n" +
                "    User 0: ceDataInode=100 installed=true hidden=false enabled=0\n";

            var metaMap = PackageInfoParser.ParseDumpsysPackages(dumpsys);
            Assert.IsTrue(metaMap.ContainsKey("com.example.demo"));
            var meta = metaMap["com.example.demo"];
            Assert.AreEqual("2.4.1", meta.VersionName);
            Assert.AreEqual("42", meta.VersionCode);
            Assert.AreEqual("34", meta.TargetSdk);
            Assert.AreEqual("24", meta.MinSdk);
            Assert.AreEqual("com.android.vending", meta.InstallerPackageName);
            Assert.AreEqual(true, meta.IsEnabledFlag);

            var resolved = PackageInfoParser.ParseResolvedActivity("priority=0 preferredOrder=0\ncom.example.demo/.MainActivity\n");
            Assert.AreEqual("com.example.demo/.MainActivity", resolved);

            var friendlyErr = PackageInfoParser.TranslateAdbError("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Signatures do not match]", "fallback");
            Assert.IsTrue(friendlyErr.Contains("signature"));
        }

        [TestMethod]
        public async Task AppManagementService_InstallSplitApksWithSpacesTargetsSelectedDevice()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "AndroidUtility Test APKs " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var apk1 = Path.Combine(tempDir, "base app.apk");
            var apk2 = Path.Combine(tempDir, "split config arm64.apk");
            File.WriteAllText(apk1, "fake");
            File.WriteAllText(apk2, "fake");

            try
            {
                var runner = new FakeProcessRunner(req => new ProcessExecutionResult
                {
                    ExitCode = 0,
                    StandardOutput = "Success"
                });

                var adb = new AdbService(runner, _ => true, _ => false);
                adb.SetConfiguredAdbPath(@"C:\Tools With Spaces\adb.exe");
                var service = new AppManagementService(adb);

                var res = await service.InstallMultipleApksAsync("TARGET-SER", new[] { apk1, apk2 }, new ApkInstallOptions
                {
                    ReplaceExisting = true,
                    AllowDowngrade = true
                });

                Assert.IsTrue(res.Success);
                Assert.AreEqual(1, runner.RecordedRequests.Count);
                var args = runner.RecordedRequests[0].Arguments;
                Assert.AreEqual("-s", args[0]);
                Assert.AreEqual("TARGET-SER", args[1]);
                Assert.AreEqual("install-multiple", args[2]);
                Assert.IsTrue(args.Contains("-r"));
                Assert.IsTrue(args.Contains("-d"));
                Assert.IsTrue(args.Contains(apk1));
                Assert.IsTrue(args.Contains(apk2));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public void AppManagementService_ExtractsLauncherPngIconFromApkZip()
        {
            var tempApk = Path.Combine(Path.GetTempPath(), "icon_test_" + Guid.NewGuid().ToString("N") + ".apk");
            try
            {
                using (var archive = ZipFile.Open(tempApk, ZipArchiveMode.Create))
                {
                    var lowRes = archive.CreateEntry("res/mipmap-mdpi/ic_launcher.png");
                    using (var s = lowRes.Open()) s.Write(new byte[] { 1, 2, 3 }, 0, 3);

                    var hiRes = archive.CreateEntry("res/mipmap-xxxhdpi/ic_launcher.png");
                    using (var s = hiRes.Open()) s.Write(new byte[] { 137, 80, 78, 71, 99 }, 0, 5);
                }

                var extracted = AppManagementService.ExtractBestLauncherPngFromApk(tempApk);
                Assert.IsNotNull(extracted);
                Assert.AreEqual(5, extracted.Length);
                Assert.AreEqual((byte)99, extracted[4]);
            }
            finally
            {
                if (File.Exists(tempApk)) File.Delete(tempApk);
            }
        }

        [TestMethod]
        public void LogcatLineParser_ParsesThreadtimeAndFiltersAccurately()
        {
            var pidMap = new System.Collections.Generic.Dictionary<int, string>
            {
                { 1234, "com.example.shop" }
            };

            const string line1 = "12-20 02:15:30.123  1234  1289 E NetworkClient: Failed to connect: timeout";
            const string line2 = "2026-12-20 02:15:31.004   512   512 I ActivityManager: Start proc com.example.shop";
            const string line3 = "--------- beginning of main";

            var e1 = LogcatLineParser.ParseLine(line1, 1, pidMap);
            Assert.AreEqual("12-20 02:15:30.123", e1.TimestampText);
            Assert.AreEqual(1234, e1.Pid);
            Assert.AreEqual(1289, e1.Tid);
            Assert.AreEqual(LogcatLevel.Error, e1.Level);
            Assert.AreEqual("NetworkClient", e1.Tag);
            Assert.AreEqual("Failed to connect: timeout", e1.Message);
            Assert.AreEqual("com.example.shop", e1.PackageName);

            var e2 = LogcatLineParser.ParseLine(line2, 2, pidMap);
            Assert.AreEqual(LogcatLevel.Info, e2.Level);
            Assert.AreEqual("ActivityManager", e2.Tag);
            Assert.IsTrue(e2.Timestamp.HasValue);

            var e3 = LogcatLineParser.ParseLine(line3, 3, pidMap);
            Assert.AreEqual("logcat", e3.Tag);

            var filter = new LogcatFilter
            {
                MinimumLevel = LogcatLevel.Warning,
                TagFilter = "network",
                PidFilter = "1234",
                PackageFilter = "shop",
                SearchText = "timeout"
            };

            Assert.IsTrue(filter.Matches(e1));
            Assert.IsFalse(filter.Matches(e2));
        }

        [TestMethod]
        public void LogcatService_TargetsSelectedDevicePreservesProcessCacheAndStopsCleanly()
        {
            var runner = new FakeProcessRunner(req => new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = "  PID ARGS\n  100 com.example.targetapp\n  200 /system/bin/surfaceflinger --flag\n"
            });
            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");

            using (var logcat = new LogcatService(adb))
            {
                LogcatEntry received = null;
                logcat.EntryReceived += (s, entry) => received = entry;

                var procMap = logcat.GetProcessMapAsync("DEV-01").GetAwaiter().GetResult();
                Assert.AreEqual("com.example.targetapp", procMap[100]);
                Assert.AreEqual("surfaceflinger", procMap[200]);

                logcat.Start("DEV-01");
                Assert.IsTrue(logcat.IsStreaming);
                Assert.AreEqual("DEV-01", logcat.ActiveSerial);
                Assert.AreEqual(1, runner.CreatedLongRunning.Count);
                Assert.AreEqual("-s DEV-01 logcat -v threadtime", runner.CreatedLongRunning[0].FormattedArguments);

                runner.CreatedLongRunning[0].EmitOutput("12-20 02:15:30.123  100  101 W MyTag: Hello log");
                Assert.IsNotNull(received);
                Assert.AreEqual(LogcatLevel.Warning, received.Level);
                Assert.AreEqual("MyTag", received.Tag);
                Assert.AreEqual("com.example.targetapp", received.PackageName);

                logcat.Stop();
                Assert.IsFalse(logcat.IsStreaming);
                Assert.IsTrue(runner.CreatedLongRunning[0].WasStopped);
            }
        }
    }
}
