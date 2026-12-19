using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Services;
using AndroidUtility.Core.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class ProcessAndEdgeCaseTests
    {
        [TestMethod]
        public async Task ProcessRunner_HandlesTimeoutCancellationAndNonZeroExitCode()
        {
            using (var runner = new ProcessRunner())
            {
                var pingExe = Path.Combine(Environment.SystemDirectory, "ping.exe");
                var cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");

                // Non-zero exit code captured cleanly with stderr/stdout
                var failRes = await runner.ExecuteAsync(new ProcessExecutionRequest(cmdExe, new[] { "/c", "echo err_text 1>&2 & exit /b 7" }));
                Assert.IsFalse(failRes.IsSuccess);
                Assert.AreEqual(7, failRes.ExitCode);
                Assert.IsTrue(failRes.StandardError.Contains("err_text"));

                // Timeout kills process cleanly and sets TimedOut = true
                var timeoutRes = await runner.ExecuteAsync(new ProcessExecutionRequest(pingExe, new[] { "127.0.0.1", "-n", "10" })
                {
                    Timeout = TimeSpan.FromMilliseconds(300)
                });
                Assert.IsFalse(timeoutRes.IsSuccess);
                Assert.IsTrue(timeoutRes.TimedOut);

                // Cancellation kills process cleanly and sets Cancelled = true
                using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250)))
                {
                    var cancelRes = await runner.ExecuteAsync(
                        new ProcessExecutionRequest(pingExe, new[] { "127.0.0.1", "-n", "10" }),
                        cts.Token);
                    Assert.IsFalse(cancelRes.IsSuccess);
                    Assert.IsTrue(cancelRes.Cancelled);
                }
            }
        }

        [TestMethod]
        public async Task DeviceInfoService_ThrowsReadableErrorWhenDeviceDisconnectsMidOperation()
        {
            var runner = new FakeProcessRunner(req => new ProcessExecutionResult
            {
                ExitCode = 1,
                StandardError = "adb.exe: device 'SER-GONE' not found"
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var infoService = new DeviceInfoService(adb);

            try
            {
                await infoService.GetDeviceInfoAsync("SER-GONE");
                Assert.Fail("Expected InvalidOperationException when device disconnects.");
            }
            catch (InvalidOperationException ex)
            {
                Assert.IsTrue(ex.Message.Contains("not found"));
            }
        }

        [TestMethod]
        public void SwitchingDevicesWhileLogcatIsActive_StopsPreviousStreamCleanly()
        {
            var runner = new FakeProcessRunner(_ => new ProcessExecutionResult { ExitCode = 0 });
            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");

            using (var sessionManager = new DeviceSessionManager())
            using (var logcat = new LogcatService(adb))
            {
                sessionManager.SessionChanged += (s, e) => logcat.Stop();

                sessionManager.SelectDevice(new AndroidDevice { Serial = "DEV-A", State = DeviceConnectionState.Connected });
                logcat.Start("DEV-A");
                Assert.IsTrue(logcat.IsStreaming);
                Assert.AreEqual("DEV-A", logcat.ActiveSerial);

                // Switch to DEV-B -> must stop DEV-A's logcat stream automatically
                sessionManager.SelectDevice(new AndroidDevice { Serial = "DEV-B", State = DeviceConnectionState.Connected });
                Assert.IsFalse(logcat.IsStreaming);
                Assert.AreEqual(string.Empty, logcat.ActiveSerial);
                Assert.IsTrue(runner.CreatedLongRunning[0].WasStopped);
            }
        }

        [TestMethod]
        public void AdbService_HandlesPathsContainingSpaces()
        {
            var runner = new FakeProcessRunner(req => new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = "Android Debug Bridge version 1.0.41\nVersion 35.0.2"
            });

            var pathWithSpaces = @"C:\Users\Test User\Android Platform Tools (v35)\adb.exe";
            var adb = new AdbService(runner, p => string.Equals(p, pathWithSpaces, StringComparison.OrdinalIgnoreCase), _ => false);
            adb.SetConfiguredAdbPath(pathWithSpaces);

            var env = adb.ValidateAdbAsync().GetAwaiter().GetResult();
            Assert.IsTrue(env.IsAvailable);
            Assert.AreEqual(pathWithSpaces, env.ExecutablePath);
            Assert.IsTrue(env.VersionText.Contains("1.0.41"));
        }

        [TestMethod]
        public void ProcessArgumentBuilder_RoundTripsComplexQuotedArguments()
        {
            var raw = "adb install -r \"C:\\My Projects\\Android App\\app-debug.apk\"";
            var ok = ProcessArgumentBuilder.TryTokenize(raw, out var tokens, out var err);
            Assert.IsTrue(ok, err);
            Assert.AreEqual(4, tokens.Count);
            Assert.AreEqual(@"C:\My Projects\Android App\app-debug.apk", tokens[3]);

            var built = ProcessArgumentBuilder.Build(tokens);
            Assert.IsTrue(built.Contains("\"C:\\My Projects\\Android App\\app-debug.apk\""));

            // Unterminated quote rejected cleanly
            var badOk = ProcessArgumentBuilder.TryTokenize("shell \"unclosed string", out _, out var badErr);
            Assert.IsFalse(badOk);
            Assert.IsFalse(string.IsNullOrWhiteSpace(badErr));
        }
    }
}
