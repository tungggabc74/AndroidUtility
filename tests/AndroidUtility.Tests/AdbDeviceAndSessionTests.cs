using System;
using System.Collections.Generic;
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
    public sealed class AdbDeviceAndSessionTests
    {
        [TestMethod]
        public void ParseDevicesOutput_ParsesMultipleDevicesStatesAndConnectionTypes()
        {
            const string output =
                "* daemon not running; starting now at tcp:5037\n" +
                "* daemon started successfully\n" +
                "List of devices attached\n" +
                "R5CT123456A            device usb:1-2 product:dm1qxxx model:SM_S911B device:dm1q transport_id:4\n" +
                "192.168.1.42:5555      device product:husky model:Pixel_8_Pro device:husky transport_id:5\n" +
                "emulator-5554          device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:6\n" +
                "ZY2244UNAUTH           unauthorized usb:1-4 transport_id:7\n" +
                "AB1122OFFLINE          offline transport_id:8\n" +
                "REC999                 recovery transport_id:9\n" +
                "NOPERM1                no permissions (missing udev rules)\n";

            var devices = AdbDeviceParser.ParseDevicesOutput(output);

            Assert.AreEqual(7, devices.Count);

            Assert.AreEqual("R5CT123456A", devices[0].Serial);
            Assert.AreEqual(DeviceConnectionState.Connected, devices[0].State);
            Assert.AreEqual(DeviceConnectionType.Usb, devices[0].ConnectionType);
            Assert.AreEqual("SM S911B", devices[0].Model);
            Assert.AreEqual("dm1q", devices[0].DeviceCodename);

            Assert.AreEqual("192.168.1.42:5555", devices[1].Serial);
            Assert.AreEqual(DeviceConnectionState.Connected, devices[1].State);
            Assert.AreEqual(DeviceConnectionType.Wireless, devices[1].ConnectionType);
            Assert.AreEqual("Pixel 8 Pro", devices[1].Model);

            Assert.AreEqual("emulator-5554", devices[2].Serial);
            Assert.AreEqual(DeviceConnectionType.Emulator, devices[2].ConnectionType);

            Assert.AreEqual(DeviceConnectionState.Unauthorized, devices[3].State);
            Assert.IsFalse(devices[3].IsOnline);

            Assert.AreEqual(DeviceConnectionState.Offline, devices[4].State);
            Assert.AreEqual(DeviceConnectionState.Recovery, devices[5].State);
            Assert.AreEqual(DeviceConnectionState.NoPermissions, devices[6].State);
        }

        [TestMethod]
        public void DeviceSessionManager_SwitchingDevicesCancelsPreviousSessionAndRejectsStaleResults()
        {
            using (var manager = new DeviceSessionManager())
            {
                var deviceA = new AndroidDevice { Serial = "SER-A", State = DeviceConnectionState.Connected };
                var deviceB = new AndroidDevice { Serial = "SER-B", State = DeviceConnectionState.Connected };

                var changedCount = 0;
                manager.SessionChanged += (s, e) => changedCount++;

                var sessionA = manager.SelectDevice(deviceA);
                Assert.AreEqual("SER-A", manager.ActiveSerial);
                Assert.IsFalse(sessionA.CancellationToken.IsCancellationRequested);
                Assert.IsTrue(manager.IsCurrentSession(sessionA.Generation, "SER-A"));

                var sessionB = manager.SelectDevice(deviceB);
                Assert.AreEqual("SER-B", manager.ActiveSerial);
                Assert.IsTrue(sessionA.CancellationToken.IsCancellationRequested);
                Assert.IsFalse(sessionB.CancellationToken.IsCancellationRequested);
                Assert.IsFalse(manager.IsCurrentSession(sessionA.Generation, "SER-A"));
                Assert.IsTrue(manager.IsCurrentSession(sessionB.Generation, "SER-B"));
                Assert.AreEqual(2, changedCount);
            }
        }

        [TestMethod]
        public void DeviceSessionManager_ReconcileHandlesDisconnectAndOnlineToOfflineTransition()
        {
            using (var manager = new DeviceSessionManager())
            {
                var devOnline = new AndroidDevice { Serial = "SER-1", State = DeviceConnectionState.Connected };
                var snap1 = manager.SelectDevice(devOnline);

                var devOffline = new AndroidDevice { Serial = "SER-1", State = DeviceConnectionState.Offline };
                var snap2 = manager.ReconcileDevices(new[] { devOffline });
                Assert.IsTrue(snap1.CancellationToken.IsCancellationRequested);
                Assert.AreEqual(DeviceConnectionState.Offline, snap2.Device.State);

                var snap3 = manager.ReconcileDevices(Array.Empty<AndroidDevice>());
                Assert.IsNull(snap3.Device);
                Assert.AreEqual(string.Empty, manager.ActiveSerial);
            }
        }

        [TestMethod]
        public async Task DeviceDiscoveryService_EnrichesOnlyConnectedDevicesAndTargetsExactSerial()
        {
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
                            "SER-ONLINE device model:Pixel_8 device:shiba\n" +
                            "SER-UNAUTH unauthorized\n"
                    };
                }

                if (req.Arguments.Count >= 3 && req.Arguments[0] == "-s" && req.Arguments[1] == "SER-ONLINE")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = 0,
                        StandardOutput =
                            "__MFR__=Google\n" +
                            "__MOD__=Pixel 8\n" +
                            "__VER__=15\n" +
                            "__SDK__=35\n" +
                            "__LOC__=en-US\n" +
                            "__BAT_BEGIN__\n" +
                            "  level: 84\n"
                    };
                }

                return new ProcessExecutionResult { ExitCode = 1, StandardError = "Unexpected call" };
            });

            var adb = new AdbService(runner, _ => true, _ => false);
            adb.SetConfiguredAdbPath(@"C:\Program Files\Platform Tools\adb.exe");
            var discovery = new DeviceDiscoveryService(adb);

            var devices = await discovery.GetDevicesAsync(enrichOnlineDevices: true);

            Assert.AreEqual(2, devices.Count);
            var online = devices.First(d => d.Serial == "SER-ONLINE");
            Assert.AreEqual("Google", online.Manufacturer);
            Assert.AreEqual("Pixel 8", online.Model);
            Assert.AreEqual("15", online.AndroidVersion);
            Assert.AreEqual(35, online.ApiLevel);
            Assert.AreEqual(84, online.BatteryPercentage);
            Assert.AreEqual("en-US", online.Locale);

            Assert.IsFalse(runner.RecordedRequests.Any(r => r.Arguments.Contains("SER-UNAUTH")));
            Assert.IsTrue(runner.RecordedRequests.Any(r => r.Arguments.Count >= 2 && r.Arguments[0] == "-s" && r.Arguments[1] == "SER-ONLINE"));
        }
    }
}
