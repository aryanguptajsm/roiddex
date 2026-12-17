using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Roiddex.Models;

namespace Roiddex.Services
{
    public sealed class AvdApplyResult
    {
        public bool Success { get; set; }
        public string AvdName { get; set; }
        public string ConfigIniPath { get; set; }
        public string Message { get; set; }
    }

    public static class AvdManager
    {
        public static Dictionary<string, string> ReadIni(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return map;

            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                map[key] = val;
            }
            return map;
        }

        public static void WriteIni(string path, Dictionary<string, string> values)
        {
            List<string> keys = new List<string>(values.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder(keys.Count * 32);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                sb.Append(k).Append('=').Append(values[k]).Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static Dictionary<string, string> BuildConfigOverrides(LaunchProfile profile, SystemImageInfo image)
        {
            Dictionary<string, string> cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            cfg["avd.ini.encoding"] = "UTF-8";
            cfg["AvdId"] = profile.AvdName;
            cfg["avd.ini.displayname"] = profile.Mode == DeviceMode.Lite ? "Roiddex Lite (1.5 GB)" : "Roiddex Standard";
            cfg["hw.device.name"] = profile.Mode == DeviceMode.Lite ? "Roiddex Lite" : "Roiddex Phone";
            cfg["hw.device.manufacturer"] = "Roiddex";

            // CPU & RAM
            cfg["hw.ramSize"] = profile.RamMb.ToString();
            cfg["hw.cpu.ncore"] = profile.CpuCores.ToString();
            cfg["vm.heapSize"] = profile.Mode == DeviceMode.Lite ? "192" : "256";

            // Display resolution
            cfg["hw.lcd.width"] = profile.Width.ToString();
            cfg["hw.lcd.height"] = profile.Height.ToString();
            cfg["hw.lcd.density"] = profile.Density.ToString();

            // Graphics: Hardware GPU primary, software only as fallback
            cfg["hw.gpu.enabled"] = "yes";
            cfg["hw.gpu.mode"] = profile.PreferredGpu == GpuMode.HardwareHost ? "host" : "swiftshader_indirect";

            // Quick Boot
            cfg["fastboot.forceFastBoot"] = profile.UseQuickBoot ? "yes" : "no";
            cfg["fastboot.forceColdBoot"] = profile.UseQuickBoot ? "no" : "yes";
            cfg["fastboot.forceChosenSnapshotBoot"] = "no";

            // Cameras & unused virtual hardware
            if (!profile.EnableCamerasAndUnusedHardware)
            {
                cfg["hw.camera.back"] = "none";
                cfg["hw.camera.front"] = "none";
                cfg["hw.gps"] = "no";
                cfg["hw.dPad"] = "no";
                cfg["hw.trackBall"] = "no";
                cfg["hw.arc"] = "no";
                cfg["hw.sensors.orientation"] = "no";
                cfg["hw.sensors.proximity"] = "no";
                cfg["hw.sensors.magnetic_field"] = "no";
                cfg["hw.sensors.temperature"] = "no";
                cfg["hw.sensors.light"] = "no";
                cfg["hw.sensors.pressure"] = "no";
                cfg["hw.sensors.humidity"] = "no";
                cfg["hw.accelerometer"] = "yes";
            }
            else
            {
                cfg["hw.camera.back"] = "emulated";
                cfg["hw.camera.front"] = "emulated";
                cfg["hw.gps"] = "yes";
            }

            // Optional audio
            cfg["hw.audioInput"] = profile.EnableAudio ? "yes" : "no";
            cfg["hw.audioOutput"] = profile.EnableAudio ? "yes" : "no";

            cfg["hw.keyboard"] = "yes";
            cfg["hw.mainKeys"] = "no";
            cfg["hw.battery"] = "yes";
            cfg["hw.sdCard"] = "no";
            cfg["disk.dataPartition.size"] = profile.Mode == DeviceMode.Lite ? "3072M" : "4096M";
            cfg["showDeviceFrame"] = "no";

            if (image != null)
            {
                cfg["abi.type"] = image.Abi;
                cfg["hw.cpu.arch"] = image.Abi;
                cfg["image.sysdir.1"] = image.RelativeSysDir;
                cfg["tag.id"] = image.Tag;
                cfg["tag.display"] = image.HasGooglePlay ? "Google Play" : (image.HasGoogleApis ? "Google APIs" : "Default Android System Image");
                cfg["PlayStore.enabled"] = (profile.Mode == DeviceMode.Standard && image.HasGooglePlay) ? "yes" : "no";
            }
            else if (profile.Mode == DeviceMode.Lite)
            {
                cfg["PlayStore.enabled"] = "no";
            }

            return cfg;
        }

        public static AvdApplyResult EnsureAndConfigureAvd(SdkEnvironment sdk, LaunchProfile profile, SystemImageInfo selectedImage, string targetAvdNameOverride)
        {
            AvdApplyResult result = new AvdApplyResult();
            string avdHome = sdk != null && !string.IsNullOrEmpty(sdk.AvdHome) ? sdk.AvdHome : SdkLocator.FindAvdHome();

            string avdName = string.IsNullOrEmpty(targetAvdNameOverride) ? profile.AvdName : targetAvdNameOverride;
            result.AvdName = avdName;

            string rootIniPath = Path.Combine(avdHome, avdName + ".ini");
            string avdDir = Path.Combine(avdHome, avdName + ".avd");
            string configIniPath = Path.Combine(avdDir, "config.ini");
            result.ConfigIniPath = configIniPath;

            bool avdExists = File.Exists(rootIniPath) && Directory.Exists(avdDir) && File.Exists(configIniPath);

            if (!avdExists && selectedImage == null)
            {
                result.Success = false;
                result.Message = "No Android system image found in SDK (" + (sdk != null ? sdk.SdkRoot : "unknown") + "). Install a system image via Android Studio SDK Manager (x86_64 Google Play for Standard, or x86_64 Default/AOSP for Lite).";
                return result;
            }

            Directory.CreateDirectory(avdHome);
            Directory.CreateDirectory(avdDir);

            // Ensure root <avd>.ini exists
            Dictionary<string, string> rootIni = ReadIni(rootIniPath);
            rootIni["avd.ini.encoding"] = "UTF-8";
            rootIni["path"] = avdDir;
            rootIni["path.rel"] = "avd/" + avdName + ".avd";
            if (selectedImage != null && !string.IsNullOrEmpty(selectedImage.ApiLevel))
            {
                rootIni["target"] = selectedImage.ApiLevel;
            }
            else if (!rootIni.ContainsKey("target"))
            {
                rootIni["target"] = "android-36.1";
            }
            WriteIni(rootIniPath, rootIni);

            // Merge overrides into config.ini
            Dictionary<string, string> existingCfg = ReadIni(configIniPath);
            Dictionary<string, string> overrides = BuildConfigOverrides(profile, selectedImage);
            foreach (KeyValuePair<string, string> kv in overrides)
            {
                existingCfg[kv.Key] = kv.Value;
            }
            WriteIni(configIniPath, existingCfg);

            result.Success = true;
            result.Message = string.Format("Configured AVD '{0}' ({1} MB RAM, {2} cores, {3}x{4}, GPU={5}, QuickBoot={6}).",
                avdName,
                profile.RamMb,
                profile.CpuCores,
                profile.Width,
                profile.Height,
                profile.PreferredGpu == GpuMode.HardwareHost ? "host" : "swiftshader_indirect",
                profile.UseQuickBoot ? "ON" : "OFF");
            return result;
        }
    }
}

