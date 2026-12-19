using System.Collections.Generic;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AndroidUtility.Tests
{
    [TestClass]
    public sealed class DeviceInfoParserTests
    {
        [TestMethod]
        public void ParseGetProp_AndIdentityAndAndroidOs_ParsesAccurately()
        {
            const string getprop =
                "[ro.product.manufacturer]: [Google]\n" +
                "[ro.product.brand]: [google]\n" +
                "[ro.product.model]: [Pixel 8]\n" +
                "[ro.product.name]: [shiba]\n" +
                "[ro.product.device]: [shiba]\n" +
                "[ro.hardware]: [shiba]\n" +
                "[ro.board.platform]: [zuma]\n" +
                "[ro.soc.model]: [Tensor G3]\n" +
                "[ro.serialno]: [3A151FDH200012]\n" +
                "[ro.build.display.id]: [AP3A.241005.015]\n" +
                "[ro.build.type]: [user]\n" +
                "[ro.build.tags]: [release-keys]\n" +
                "[ro.build.version.release]: [15]\n" +
                "[ro.build.version.sdk]: [35]\n" +
                "[ro.build.id]: [AP3A.241005.015]\n" +
                "[ro.build.fingerprint]: [google/shiba/shiba:15/AP3A.241005.015/12345:user/release-keys]\n" +
                "[ro.build.date]: [Tue Sep 10 12:00:00 UTC 2024]\n" +
                "[ro.build.version.security_patch]: [2024-10-05]\n" +
                "[ro.product.cpu.abilist]: [arm64-v8a,armeabi-v7a,armeabi]\n";

            var props = DeviceInfoParser.ParseGetProp(getprop);
            var id = DeviceInfoParser.ParseIdentity(props, "FALLBACK");
            var os = DeviceInfoParser.ParseAndroidOs(props);

            Assert.AreEqual("Google", id.Manufacturer);
            Assert.AreEqual("Pixel 8", id.Model);
            Assert.AreEqual("shiba", id.DeviceCodename);
            Assert.AreEqual("3A151FDH200012", id.SerialNumber);
            Assert.IsTrue(id.HardwarePlatform.Contains("Tensor G3"));

            Assert.AreEqual("15", os.AndroidVersion);
            Assert.AreEqual(35, os.ApiLevel);
            Assert.AreEqual("35", os.ApiLevelText);
            Assert.AreEqual("2024-10-05", os.SecurityPatchDate);
            Assert.AreEqual("arm64-v8a, armeabi-v7a, armeabi", os.SupportedAbis);
        }

        [TestMethod]
        public void ParseHardwareSections_ReturnsUnavailableWhenEmptyWithoutFabricating()
        {
            var emptyProps = new Dictionary<string, string>();
            var id = DeviceInfoParser.ParseIdentity(emptyProps, string.Empty);
            var os = DeviceInfoParser.ParseAndroidOs(emptyProps);
            var cpu = DeviceInfoParser.ParseCpuInfo(string.Empty, string.Empty, string.Empty, string.Empty, emptyProps);
            var gpu = DeviceInfoParser.ParseGpuInfo(string.Empty, emptyProps);
            var mem = DeviceInfoParser.ParseMemoryInfo(string.Empty);
            var disp = DeviceInfoParser.ParseDisplayInfo(string.Empty, string.Empty, string.Empty, emptyProps);
            var bat = DeviceInfoParser.ParseBatteryInfo(string.Empty);

            Assert.AreEqual(AppConstants.Unavailable, id.Manufacturer);
            Assert.AreEqual(AppConstants.Unavailable, os.AndroidVersion);
            Assert.IsNull(os.ApiLevel);
            Assert.AreEqual(AppConstants.Unavailable, cpu.CoreCount);
            Assert.AreEqual(AppConstants.Unavailable, cpu.FrequencyInfo);
            Assert.AreEqual(AppConstants.Unavailable, gpu.Renderer);
            Assert.AreEqual(AppConstants.Unavailable, mem.TotalRamDisplay);
            Assert.AreEqual(AppConstants.Unavailable, disp.RefreshRate);
            Assert.AreEqual(AppConstants.Unavailable, bat.LevelDisplay);
            Assert.AreEqual(AppConstants.Unavailable, bat.Health);
        }

        [TestMethod]
        public void ParseCpuGpuMemoryStorageDisplayBattery_ParsesRealisticAndroidOutputs()
        {
            var props = new Dictionary<string, string>
            {
                { "ro.product.cpu.abilist", "arm64-v8a,armeabi-v7a" },
                { "ro.soc.manufacturer", "Qualcomm" },
                { "ro.soc.model", "SM8550" },
                { "ro.hardware.egl", "adreno" }
            };

            const string cpuInfo = "processor : 0\nprocessor : 1\nprocessor : 2\nprocessor : 3\nHardware : Qualcomm Technologies, Inc SM8550\n";
            var cpu = DeviceInfoParser.ParseCpuInfo(cpuInfo, "aarch64", "8", "1804800\n2803200\n3187200\n", props);
            Assert.AreEqual("aarch64", cpu.Architecture);
            Assert.AreEqual("8", cpu.CoreCount);
            Assert.AreEqual("Qualcomm SM8550", cpu.ProcessorInfo);
            Assert.IsTrue(cpu.FrequencyInfo.Contains("1.80 GHz") && cpu.FrequencyInfo.Contains("3.19 GHz"));

            const string sf = "GLES: Qualcomm, Adreno (TM) 740, OpenGL ES 3.2 V@0676.0\n";
            var gpu = DeviceInfoParser.ParseGpuInfo(sf, props);
            Assert.AreEqual("Qualcomm", gpu.Vendor);
            Assert.AreEqual("Adreno (TM) 740", gpu.Renderer);
            Assert.IsTrue(gpu.OpenGlEsVersion.StartsWith("OpenGL ES 3.2"));

            const string memInfo = "MemTotal:       8192000 kB\nMemFree:        1000000 kB\nMemAvailable:   3072000 kB\nSwapTotal:      2097152 kB\nSwapFree:       1048576 kB\n";
            var mem = DeviceInfoParser.ParseMemoryInfo(memInfo);
            Assert.IsTrue(mem.TotalRamBytes > 0);
            Assert.IsTrue(mem.UsagePercent > 60 && mem.UsagePercent < 65);
            Assert.IsTrue(mem.SwapDisplay.Contains("50.0%"));

            const string dfOutput =
                "Filesystem            1K-blocks     Used Available Use% Mounted on\n" +
                "tmpfs                   3900000      120   3899880   1% /dev\n" +
                "/dev/block/dm-50      115000000 45000000  70000000  40% /data\n" +
                "/dev/fuse             115000000 45000000  70000000  40% /storage/emulated\n";
            var storage = DeviceInfoParser.ParseStorageInfo(dfOutput);
            Assert.AreEqual(2, storage.Count);
            Assert.AreEqual("/storage/emulated", storage[0].MountPoint);
            Assert.AreEqual("/data", storage[1].MountPoint);

            var disp = DeviceInfoParser.ParseDisplayInfo(
                "Physical size: 1080x2400\n",
                "Physical density: 420\n",
                "mActiveMode={id=1, width=1080, height=2400, fps=120.0}\n",
                props);
            Assert.AreEqual("1080 x 2400 px", disp.ScreenResolution);
            Assert.AreEqual("420 dpi", disp.DisplayDensity);
            Assert.AreEqual("120 Hz", disp.RefreshRate);

            const string batOut =
                "Current Battery Service state:\n" +
                "  AC powered: false\n" +
                "  USB powered: true\n" +
                "  status: 2\n" +
                "  health: 2\n" +
                "  level: 76\n" +
                "  voltage: 4185\n" +
                "  temperature: 315\n" +
                "  technology: Li-ion\n";
            var bat = DeviceInfoParser.ParseBatteryInfo(batOut);
            Assert.AreEqual(76, bat.LevelPercent);
            Assert.AreEqual("76%", bat.LevelDisplay);
            Assert.AreEqual("Charging", bat.ChargingState);
            Assert.AreEqual("USB", bat.PowerSource);
            Assert.AreEqual("31.5 °C", bat.Temperature);
            Assert.AreEqual("4.19 V (4185 mV)", bat.Voltage);
            Assert.AreEqual("Good", bat.Health);
        }

        [TestMethod]
        public void ParseIdentityAndBattery_HandlesOemMarketingNameAndRawVoltSetTopBox()
        {
            var oppoProps = new Dictionary<string, string>
            {
                { "ro.product.manufacturer", "OPPO" },
                { "ro.product.model", "CPH1989" },
                { "ro.oppo.market.name", "OPPO Reno2 F" }
            };
            var identity = DeviceInfoParser.ParseIdentity(oppoProps, "MZ4PPZVOWW85HUE6");
            Assert.AreEqual("OPPO Reno2 F (CPH1989)", identity.Model);

            var smartboxBattery = DeviceInfoParser.ParseBatteryInfo("  level: 42\n  voltage: 4\n  status: 2\n");
            Assert.AreEqual("4.00 V", smartboxBattery.Voltage);
            Assert.AreEqual("42%", smartboxBattery.LevelDisplay);
        }
    }
}
