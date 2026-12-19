using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class DeviceConnectionLifecycleTests
    {
        [TestMethod]
        public async Task ConnectAndDisconnectOneWirelessDevice_LeavesOtherDevicesUnaffected()
        {
            var adbTransports = new List<string>
            {
                "USB-PHONE-1            device model:OPPO_Reno2_F device:OP4C4BL1",
                "192.168.1.50:5555      device model:VNPT_SmartBox_2x device:vnptt_smb_v2x"
            };

            var disconnectedArgs = new List<string>();
            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "List of devices attached\n" + string.Join("\n", adbTransports)
                    };
                }

                if (req.Arguments.Count == 2 && req.Arguments[0] == "disconnect")
                {
                    disconnectedArgs.Add(req.Arguments[1]);
                    adbTransports.RemoveAll(t => t.StartsWith(req.Arguments[1], StringComparison.OrdinalIgnoreCase));
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "disconnected " + req.Arguments[1] };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "__MFR__=Test\n__MOD__=Device\n__VER__=11\n__SDK__=30\n__BAT_BEGIN__\n  level: 90\n"
                    };
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var discovery = new DeviceDiscoveryService(adb);
            var connMgr = new DeviceConnectionManager(discovery);

            var stoppingSerials = new List<string>();
            connMgr.DeviceDisconnecting += (s, serial) => stoppingSerials.Add(serial);

            var initial = await connMgr.RefreshAsync(manualRefresh: true);
            Assert.AreEqual(2, initial.Count);
            Assert.IsTrue(initial.All(d => d.State == DeviceConnectionState.Connected));

            // Disconnect ONLY the wireless SmartBox
            var discRes = await connMgr.DisconnectWirelessAsync("192.168.1.50:5555");
            Assert.IsTrue(discRes.Success);
            Assert.AreEqual(DeviceConnectionState.Disconnected, discRes.ResultingState);
            CollectionAssert.AreEqual(new[] { "192.168.1.50:5555" }, disconnectedArgs);
            CollectionAssert.AreEqual(new[] { "192.168.1.50:5555" }, stoppingSerials);

            var after = connMgr.GetCurrentDevices();
            var usb = after.First(d => d.Serial == "USB-PHONE-1");
            var wifi = after.First(d => d.Serial == "192.168.1.50:5555");
            Assert.AreEqual(DeviceConnectionState.Connected, usb.State, "USB device must remain Connected.");
            Assert.AreEqual(DeviceConnectionState.Disconnected, wifi.State, "Wireless device must be Disconnected.");
            Assert.IsTrue(wifi.IsExplicitlyDisconnected);
            Assert.IsTrue(wifi.CanReconnect);
        }

        [TestMethod]
        public async Task OfflineDeviceAndRetryLimit_NeverCausesEndlessPollingLoops()
        {
            var now = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            var enrichmentCalls = 0;

            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput =
                            "List of devices attached\n" +
                            "192.168.1.77:5555      offline transport_id:2\n" +
                            "192.168.1.88:5555      device transport_id:3\n"
                    };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s")
                {
                    if (req.Arguments[1] == "192.168.1.77:5555")
                    {
                        Assert.Fail("Offline device must NEVER be queried by enrichment!");
                    }

                    enrichmentCalls++;
                    // Simulate persistent transient timeout on .88
                    return new ProcessExecutionResult { ExitCode = 1, TimedOut = true };
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var discovery = new DeviceDiscoveryService(adb);
            var connMgr = new DeviceConnectionManager(discovery, () => now) { MaxTransientRetries = 3 };

            // Attempt 1 (fails -> backoff 5s)
            await connMgr.RefreshAsync(manualRefresh: false);
            Assert.AreEqual(1, enrichmentCalls);

            // Immediate poll 2s later -> inside backoff window, must NOT query .88
            now = now.AddSeconds(2);
            await connMgr.RefreshAsync(manualRefresh: false);
            Assert.AreEqual(1, enrichmentCalls);

            // Attempt 2 after 6s -> fails -> backoff 15s
            now = now.AddSeconds(6);
            await connMgr.RefreshAsync(manualRefresh: false);
            Assert.AreEqual(2, enrichmentCalls);

            // Attempt 3 after 20s -> hits MaxTransientRetries (3) -> RetryLimitReached = true, State = Offline
            now = now.AddSeconds(20);
            var listAtLimit = await connMgr.RefreshAsync(manualRefresh: false);
            Assert.AreEqual(3, enrichmentCalls);
            var dev88 = listAtLimit.First(d => d.Serial == "192.168.1.88:5555");
            Assert.IsTrue(dev88.RetryLimitReached);
            Assert.AreEqual(DeviceConnectionState.Offline, dev88.State);
            Assert.IsTrue(dev88.CanReconnect);

            // Further polls even 10 minutes later MUST NOT query .88 again!
            now = now.AddMinutes(10);
            await connMgr.RefreshAsync(manualRefresh: false);
            await connMgr.RefreshAsync(manualRefresh: false);
            Assert.AreEqual(3, enrichmentCalls, "No further automatic queries may occur after retry limit is reached.");
        }

        [TestMethod]
        public async Task ExplicitDisconnect_PreventsAutoReconnectEvenWhenExternalToolReconnectsSharedAdb()
        {
            var adbOutput = "List of devices attached\n192.168.1.60:5555      device model:Box\n";
            var deviceQueriesAfterDisconnect = 0;
            var disconnected = false;

            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = adbOutput };
                }

                if (req.Arguments.Count == 2 && req.Arguments[0] == "disconnect")
                {
                    disconnected = true;
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "disconnected 192.168.1.60:5555" };
                }

                if (req.Arguments.Count == 2 && req.Arguments[0] == "connect")
                {
                    disconnected = false;
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "connected to 192.168.1.60:5555" };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s")
                {
                    if (disconnected) deviceQueriesAfterDisconnect++;
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "__MFR__=SDMC\n__MOD__=SmartBox\n__VER__=9\n__SDK__=28\n__BAT_BEGIN__\n  level: 42\n"
                    };
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var discovery = new DeviceDiscoveryService(adb);
            var connMgr = new DeviceConnectionManager(discovery);

            await connMgr.RefreshAsync(manualRefresh: true);
            await connMgr.DisconnectWirelessAsync("192.168.1.60:5555");

            // External app (e.g. ADB AppControl) still shows 192.168.1.60:5555 in shared ADB!
            var refreshed = await connMgr.RefreshAsync(manualRefresh: true);
            var dev = refreshed.First(d => d.Serial == "192.168.1.60:5555");
            Assert.AreEqual(DeviceConnectionState.Disconnected, dev.State);
            Assert.IsTrue(dev.IsExplicitlyDisconnected);
            Assert.IsTrue(dev.IsConnectedInSharedAdb, "Shared ADB server state must be accurately reported.");
            Assert.IsFalse(dev.CanDisconnect, "Explicitly disconnected device should show Reconnect/Forget rather than Disconnect.");
            Assert.IsTrue(dev.CanReconnect);
            Assert.AreEqual(0, deviceQueriesAfterDisconnect, "Explicitly disconnected device must not be queried automatically.");

            // Manual Reconnect explicitly re-attaches it
            var reconn = await connMgr.ReconnectWirelessAsync("192.168.1.60:5555");
            Assert.IsTrue(reconn.Success);
            Assert.AreEqual(DeviceConnectionState.Connected, reconn.ResultingState);
        }

        [TestMethod]
        public async Task FailedConnectionAttempt_SetsConnectionFailedStateAndCanBeForgotten()
        {
            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "List of devices attached\n" };
                }
                if (req.Arguments.Count == 2 && req.Arguments[0] == "connect")
                {
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "cannot connect to 192.168.1.250:5555: No route to host" };
                }
                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var connMgr = new DeviceConnectionManager(new DeviceDiscoveryService(adb));

            var res = await connMgr.ConnectWirelessAsync("192.168.1.250");
            Assert.IsFalse(res.Success);
            Assert.AreEqual("192.168.1.250:5555", res.Endpoint);
            Assert.AreEqual(DeviceConnectionState.ConnectionFailed, res.ResultingState);

            var current = connMgr.GetCurrentDevices();
            Assert.AreEqual(1, current.Count);
            Assert.AreEqual(DeviceConnectionState.ConnectionFailed, current[0].State);
            Assert.IsTrue(current[0].CanReconnect);

            var forgot = await connMgr.ForgetEndpointAsync("192.168.1.250:5555");
            Assert.IsTrue(forgot.Success);
            Assert.AreEqual(0, connMgr.GetSavedEndpoints().Count);
            Assert.AreEqual(0, connMgr.GetCurrentDevices().Count);
        }

        [TestMethod]
        public void ParseMdnsServicesOutput_ParsesPairingConnectAndLegacyServices()
        {
            var sample =
                "List of discovered mdns services\n" +
                "adb-R9PN103679J-QDoXqx\t_adb-tls-pairing._tcp\t192.168.2.202:39235\n" +
                "adb-R9PN103679J-QDoXqx\t_adb-tls-connect._tcp\t192.168.2.202:40331\n" +
                "adb-150273914633e40\t_adb._tcp\t192.168.2.54:5555\n";

            var services = AndroidUtility.Core.Parsing.AdbDeviceParser.ParseMdnsServicesOutput(sample);
            Assert.AreEqual(3, services.Count);

            Assert.AreEqual(WirelessMdnsServiceType.TlsPairing, services[0].ServiceType);
            Assert.AreEqual("192.168.2.202:39235", services[0].Endpoint);
            Assert.AreEqual("192.168.2.202", services[0].Host);
            Assert.AreEqual(39235, services[0].Port);

            Assert.AreEqual(WirelessMdnsServiceType.TlsConnect, services[1].ServiceType);
            Assert.AreEqual("192.168.2.202:40331", services[1].Endpoint);

            Assert.AreEqual(WirelessMdnsServiceType.LegacyTcp, services[2].ServiceType);
            Assert.AreEqual("192.168.2.54:5555", services[2].Endpoint);

            // NormalizeEndpoint must NOT corrupt mDNS TLS transport names with :5555
            Assert.AreEqual(
                "adb-R9PN103679J-QDoXqx._adb-tls-connect._tcp",
                DeviceConnectionManager.NormalizeEndpoint("adb-R9PN103679J-QDoXqx._adb-tls-connect._tcp"));
            Assert.AreEqual("192.168.2.54:5555", DeviceConnectionManager.NormalizeEndpoint("192.168.2.54"));
        }

        [TestMethod]
        public async Task PairAndConnectWireless_PairsWithCleanedCodeAndAutoConnectsViaMdns()
        {
            var pairArgs = new List<string>();
            var connectArgs = new List<string>();
            var connectedDevices = new List<string>();

            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (req.Arguments.Count == 3 && req.Arguments[0] == "pair")
                {
                    pairArgs.AddRange(req.Arguments);
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "Successfully paired to 192.168.2.202:39235 [guid=adb-R9PN103679J-QDoXqx]"
                    };
                }

                if (joined == "mdns services")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput =
                            "List of discovered mdns services\n" +
                            "adb-R9PN103679J-QDoXqx\t_adb-tls-pairing._tcp\t192.168.2.202:39235\n" +
                            "adb-R9PN103679J-QDoXqx\t_adb-tls-connect._tcp\t192.168.2.202:40331\n"
                    };
                }

                if (req.Arguments.Count == 2 && req.Arguments[0] == "connect")
                {
                    connectArgs.Add(req.Arguments[1]);
                    connectedDevices.Add(req.Arguments[1] + "      device model:Galaxy_S24");
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "connected to " + req.Arguments[1]
                    };
                }

                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "List of devices attached\n" + string.Join("\n", connectedDevices)
                    };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "__MFR__=Samsung\n__MOD__=Galaxy S24\n__VER__=14\n__SDK__=34\n__BAT_BEGIN__\n  level: 85\n"
                    };
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var connMgr = new DeviceConnectionManager(new DeviceDiscoveryService(adb));

            // User types code with space/dash formatting ("482-910") and leaves connect endpoint blank (auto mDNS)
            var result = await connMgr.PairAndConnectWirelessAsync("192.168.2.202:39235", "482-910");

            Assert.IsTrue(result.PairSucceeded);
            Assert.IsTrue(result.ConnectedAfterPairing);
            Assert.AreEqual("adb-R9PN103679J-QDoXqx", result.DeviceGuid);
            Assert.AreEqual("192.168.2.202:40331", result.ConnectedEndpoint);
            Assert.AreEqual(DeviceConnectionState.Connected, result.ResultingState);
            CollectionAssert.AreEqual(new[] { "pair", "192.168.2.202:39235", "482910" }, pairArgs);
            CollectionAssert.AreEqual(new[] { "192.168.2.202:40331" }, connectArgs);
        }

        [TestMethod]
        public async Task PairWireless_WrongCodeOrMissingPort_ReportsReadableErrorWithoutConnecting()
        {
            var connectCalled = false;
            var runner = new FakeProcessRunner(req =>
            {
                if (req.Arguments.Count >= 1 && req.Arguments[0] == "pair")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 1,
                        StandardOutput = "Failed: Wrong password or connection was dropped."
                    };
                }

                if (req.Arguments.Count >= 1 && req.Arguments[0] == "connect")
                {
                    connectCalled = true;
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var connMgr = new DeviceConnectionManager(new DeviceDiscoveryService(adb));

            // Missing port on pairing endpoint rejected immediately
            var missingPort = await connMgr.PairAndConnectWirelessAsync("192.168.2.202", "123456");
            Assert.IsFalse(missingPort.PairSucceeded);
            Assert.IsFalse(connectCalled);

            // Wrong pairing code reports clear error and never calls connect
            var wrongCode = await connMgr.PairAndConnectWirelessAsync("192.168.2.202:39235", "000000");
            Assert.IsFalse(wrongCode.PairSucceeded);
            Assert.IsFalse(wrongCode.ConnectedAfterPairing);
            Assert.IsTrue(wrongCode.Message.IndexOf("Wrong password", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.IsFalse(connectCalled);
        }

        [TestMethod]
        public async Task ReconnectWireless_MdnsTlsTransport_ResolvesDynamicPortViaMdns()
        {
            var connectedEndpoints = new List<string>();
            var activeTransports = new List<string>();

            var runner = new FakeProcessRunner(req =>
            {
                var joined = string.Join(" ", req.Arguments);
                if (joined == "devices -l")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "List of devices attached\n" + string.Join("\n", activeTransports)
                    };
                }

                if (joined == "mdns services")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput =
                            "List of discovered mdns services\n" +
                            "adb-R9PN103679J-QDoXqx\t_adb-tls-connect._tcp\t192.168.2.202:41999\n"
                    };
                }

                if (req.Arguments.Count == 2 && req.Arguments[0] == "connect")
                {
                    connectedEndpoints.Add(req.Arguments[1]);
                    activeTransports.Add(req.Arguments[1] + "      device model:Pixel_8");
                    return new ProcessExecutionResult { ExitCode = 0, StandardOutput = "connected to " + req.Arguments[1] };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput = "__MFR__=Google\n__MOD__=Pixel 8\n__VER__=15\n__SDK__=35\n__BAT_BEGIN__\n  level: 77\n"
                    };
                }

                return new ProcessExecutionResult { ExitCode = 0 };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\platform-tools\adb.exe");
            var connMgr = new DeviceConnectionManager(new DeviceDiscoveryService(adb));

            var res = await connMgr.ReconnectWirelessAsync("adb-R9PN103679J-QDoXqx._adb-tls-connect._tcp");
            Assert.IsTrue(res.Success);
            Assert.AreEqual("192.168.2.202:41999", res.Endpoint);
            CollectionAssert.AreEqual(new[] { "192.168.2.202:41999" }, connectedEndpoints);
        }
    }
}
