using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class AppMetadataAndBridgeTests
    {
        private const string SamplePmListF =
            "package:/data/app/com.kt.apps.media.xemtv.beta-1/base.apk=com.kt.apps.media.xemtv.beta\n" +
            "package:/product/app/WebViewGoogle/WebViewGoogle.apk=com.google.android.webview\n" +
            "package:/data/app/com.example.nolabel/base.apk=com.example.nolabel\n" +
            "package:/data/app/com.dup.one/base.apk=com.dup.one\n" +
            "package:/data/app/com.dup.two/base.apk=com.dup.two\n";

        private const string SamplePmSystem =
            "package:com.google.android.webview\n";

        private const string SampleBridgeStatusReady =
            "{\"protocolVersion\":1,\"companionVersion\":\"1.0.0\",\"companionVersionCode\":1,\"androidApi\":30,\"locale\":\"en-US\",\"userId\":0,\"hasQueryAllPackages\":true,\"status\":\"ready\"}";

        private const string SampleBridgePackagesJson =
            "{" +
            "\"protocolVersion\":1,\"companionVersion\":\"1.0.0\",\"locale\":\"en-US\",\"userId\":0,\"partial\":false,\"warnings\":[]," +
            "\"packages\":[" +
            "{\"packageName\":\"com.kt.apps.media.xemtv.beta\",\"hasLabel\":true,\"label\":\"iMedia TV\",\"versionName\":\"2.5.1\",\"versionCode\":251,\"isSystem\":false,\"isEnabled\":true,\"sourceDir\":\"/data/app/com.kt.apps.media.xemtv.beta-1/base.apk\",\"splitSourceDirs\":[\"/data/app/com.kt.apps.media.xemtv.beta-1/split_config.arm64.apk\"],\"launchers\":[{\"component\":\"com.kt.apps.media.xemtv.beta/.TvMainActivity\",\"label\":\"iMedia TV Live\"}]}," +
            "{\"packageName\":\"com.google.android.webview\",\"hasLabel\":true,\"label\":\"Android System WebView\",\"versionName\":\"131.0.6778.135\",\"versionCode\":677813533,\"isSystem\":true,\"isEnabled\":true,\"sourceDir\":\"/product/app/WebViewGoogle/WebViewGoogle.apk\",\"splitSourceDirs\":[],\"launchers\":[]}," +
            "{\"packageName\":\"com.example.nolabel\",\"hasLabel\":false,\"label\":\"\",\"versionName\":\"1.0\",\"versionCode\":1,\"isSystem\":false,\"isEnabled\":true,\"sourceDir\":\"/data/app/com.example.nolabel/base.apk\",\"splitSourceDirs\":[],\"launchers\":[]}," +
            "{\"packageName\":\"com.dup.one\",\"hasLabel\":true,\"label\":\"Camera\",\"versionName\":\"1.0\",\"versionCode\":1,\"isSystem\":false,\"isEnabled\":true,\"sourceDir\":\"/data/app/com.dup.one/base.apk\",\"splitSourceDirs\":[],\"launchers\":[]}," +
            "{\"packageName\":\"com.dup.two\",\"hasLabel\":true,\"label\":\"Camera\",\"versionName\":\"2.0\",\"versionCode\":2,\"isSystem\":false,\"isEnabled\":true,\"sourceDir\":\"/data/app/com.dup.two/base.apk\",\"splitSourceDirs\":[],\"launchers\":[]}" +
            "]}";

        [TestMethod]
        public async Task BridgeReady_ResolvesRealLabels_IMediaTvAndWebView_AndSupportsSearch()
        {
            var tempCacheDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_BridgeTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var runner = new FakeProcessRunner(req =>
                {
                    var joined = string.Join(" ", req.Arguments);
                    if (joined.Contains("pm path " + AppConstants.BridgePackageName))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "package:/data/app/com.androidutility.bridge/base.apk" };
                    if (joined.Contains("/v1/status"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SampleBridgeStatusReady };
                    if (joined.Contains("/v1/packages"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SampleBridgePackagesJson };
                    if (joined.Contains("pm list packages -f"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SamplePmListF };
                    if (joined.Contains("pm list packages -s"))
                        return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SamplePmSystem };
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = string.Empty };
                });

                var adb = new AdbService(runner, _ => true, _ => false);
                adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
                var bridge = new AndroidBridgeService(adb, _ => true);
                var cache = new AppMetadataCacheService(tempCacheDir);
                var appSvc = new AppManagementService(adb, bridge, cache);

                var res = await appSvc.LoadApplicationsAsync("DEV-A", forceRefreshMetadata: false);

                Assert.AreEqual(BridgeState.Ready, res.BridgeStatus.State);
                Assert.AreEqual(5, res.Applications.Count);

                // Reported example 1: iMedia TV
                var imedia = res.Applications.First(a => a.PackageName == "com.kt.apps.media.xemtv.beta");
                Assert.AreEqual("iMedia TV", imedia.ApplicationName);
                Assert.AreEqual(AppLabelSource.AndroidBridge, imedia.LabelSource);
                Assert.AreEqual(AppMetadataAvailability.FullBridge, imedia.MetadataAvailability);
                Assert.IsTrue(imedia.IsSplitApk);
                Assert.AreEqual("iMedia TV Live", imedia.LauncherLabel);
                Assert.IsTrue(imedia.HasDistinctLauncherLabel);
                Assert.IsTrue(imedia.MatchesSearch("imedia"));
                Assert.IsTrue(imedia.MatchesSearch("xemtv"));

                // Reported example 2: Android System WebView (system app, no launcher activity)
                var webview = res.Applications.First(a => a.PackageName == "com.google.android.webview");
                Assert.AreEqual("Android System WebView", webview.ApplicationName);
                Assert.IsTrue(webview.IsSystemApp);
                Assert.AreEqual(AppConstants.Unavailable, webview.LaunchableActivity);
                Assert.IsTrue(webview.MatchesSearch("android system webview"));
                Assert.IsTrue(webview.MatchesSearch("com.google.android.webview"));

                // Missing label MUST fall back to exact package identifier (never fabricated!)
                var noLabel = res.Applications.First(a => a.PackageName == "com.example.nolabel");
                Assert.AreEqual("com.example.nolabel", noLabel.ApplicationName);
                Assert.AreEqual(AppLabelSource.PackageIdentifierFallback, noLabel.LabelSource);

                // Duplicate display names preserved distinctly with exact package identifiers
                var dups = res.Applications.Where(a => a.ApplicationName == "Camera").ToList();
                Assert.AreEqual(2, dups.Count);
                Assert.IsTrue(dups.Any(d => d.PackageName == "com.dup.one"));
                Assert.IsTrue(dups.Any(d => d.PackageName == "com.dup.two"));
            }
            finally
            {
                if (Directory.Exists(tempCacheDir)) Directory.Delete(tempCacheDir, true);
            }
        }

        [TestMethod]
        public async Task BridgeNotInstalled_FallsBackToExactPackageIdentifiers_NeverFabricatesNames()
        {
            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined.Contains("pm path " + AppConstants.BridgePackageName))
                    return new ProcessExecutionResult { ExitCode = 1, StandardOutput = string.Empty };
                if (joined.Contains("pm list packages -f"))
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SamplePmListF };
                if (joined.Contains("pm list packages -s"))
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = SamplePmSystem };
                return new ProcessExecutionResult { ExitCode = 0, StandardOutput = string.Empty };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var bridge = new AndroidBridgeService(adb, _ => true);
            var appSvc = new AppManagementService(adb, bridge, null);

            var res = await appSvc.LoadApplicationsAsync("DEV-NO-BRIDGE");
            Assert.AreEqual(BridgeState.NotInstalled, res.BridgeStatus.State);

            var imedia = res.Applications.First(a => a.PackageName == "com.kt.apps.media.xemtv.beta");
            Assert.AreEqual("com.kt.apps.media.xemtv.beta", imedia.ApplicationName, "Must NEVER fabricate 'Beta' or 'Xemtv'.");
            Assert.AreEqual(AppLabelSource.PackageIdentifierFallback, imedia.LabelSource);
            Assert.AreEqual(AppMetadataAvailability.BasicAdbOnly, imedia.MetadataAvailability);

            var webview = res.Applications.First(a => a.PackageName == "com.google.android.webview");
            Assert.AreEqual("com.google.android.webview", webview.ApplicationName, "Must NEVER fabricate 'Webview'.");
        }

        [TestMethod]
        public async Task BridgeProtocolMismatch_ReportsIncompatibleGracefully()
        {
            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined.Contains("pm path " + AppConstants.BridgePackageName))
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "package:/data/app/bridge/base.apk" };
                if (joined.Contains("/v1/status"))
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "{\"protocolVersion\":99,\"companionVersion\":\"9.0.0\",\"companionVersionCode\":99}" };
                return new ProcessExecutionResult { ExitCode = 0, StandardOutput = string.Empty };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var bridge = new AndroidBridgeService(adb, _ => true);

            var status = await bridge.GetStatusAsync("DEV-MISMATCH");
            Assert.AreEqual(BridgeState.Incompatible, status.State);
            Assert.IsFalse(status.IsReady);
            Assert.IsTrue(status.Message.Contains("Incompatible"));
        }

        [TestMethod]
        public void MetadataCache_IsolatesDevicesUsersAndInvalidatesOnLocaleChangeOrUninstall()
        {
            var tempCacheDir = Path.Combine(Path.GetTempPath(), "AndroidUtility_CacheTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new AppMetadataCacheService(tempCacheDir);

                var devAApps = new[]
                {
                    new InstalledApplication
                    {
                        PackageName = "com.kt.apps.media.xemtv.beta",
                        ApplicationName = "iMedia TV",
                        LabelSource = AppLabelSource.AndroidBridge,
                        MetadataAvailability = AppMetadataAvailability.FullBridge,
                        VersionName = "2.5.1",
                        VersionCode = "251"
                    }
                };

                cache.Save("DEV-A", 0, "en-US", devAApps);

                // Device A user 0 hits cache with matching locale
                var hit = cache.Load("DEV-A", 0, "en-US");
                Assert.IsNotNull(hit);
                Assert.AreEqual("iMedia TV", hit.Entries["com.kt.apps.media.xemtv.beta"].ApplicationName);

                // Device B NEVER sees Device A's cache
                Assert.IsNull(cache.Load("DEV-B", 0, "en-US"));

                // Different Android user profile NEVER sees user 0's cache
                Assert.IsNull(cache.Load("DEV-A", 10, "en-US"));

                // Locale change invalidates localized cache automatically
                Assert.IsNull(cache.Load("DEV-A", 0, "vi-VN"));

                // Save again and test per-package invalidation (e.g. after uninstall)
                cache.Save("DEV-A", 0, "vi-VN", devAApps);
                cache.InvalidatePackage("DEV-A", 0, "com.kt.apps.media.xemtv.beta");
                var afterInvalidation = cache.Load("DEV-A", 0, "vi-VN");
                Assert.IsNotNull(afterInvalidation);
                Assert.AreEqual(0, afterInvalidation.Entries.Count);
            }
            finally
            {
                if (Directory.Exists(tempCacheDir)) Directory.Delete(tempCacheDir, true);
            }
        }
    }
}
