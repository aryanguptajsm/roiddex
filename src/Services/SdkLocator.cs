using System;
using System.Collections.Generic;
using System.IO;

namespace Roiddex.Services
{
    public sealed class SystemImageInfo
    {
        public string RelativeSysDir { get; set; }
        public string ApiLevel { get; set; }
        public string Tag { get; set; }
        public string Abi { get; set; }
        public bool HasGooglePlay { get; set; }
        public bool HasGoogleApis { get; set; }

        public string DisplayName
        {
            get
            {
                return string.Format("{0} | {1} | {2}", ApiLevel, Tag, Abi);
            }
        }
    }

    public sealed class SdkEnvironment
    {
        public string SdkRoot { get; set; }
        public string EmulatorExe { get; set; }
        public string AdbExe { get; set; }
        public string AvdHome { get; set; }
        public List<SystemImageInfo> SystemImages { get; set; }
        public List<string> ExistingAvds { get; set; }

        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(EmulatorExe) && File.Exists(EmulatorExe); }
        }
    }

    public static class SdkLocator
    {
        public static SdkEnvironment Discover()
        {
            SdkEnvironment env = new SdkEnvironment();
            env.SystemImages = new List<SystemImageInfo>();
            env.ExistingAvds = new List<string>();

            string sdkRoot = FindSdkRoot();
            env.SdkRoot = sdkRoot;
            if (!string.IsNullOrEmpty(sdkRoot))
            {
                string emu = Path.Combine(sdkRoot, "emulator", "emulator.exe");
                if (File.Exists(emu)) env.EmulatorExe = emu;

                string adb = Path.Combine(sdkRoot, "platform-tools", "adb.exe");
                if (File.Exists(adb)) env.AdbExe = adb;

                ScanSystemImages(sdkRoot, env.SystemImages);
            }

            env.AvdHome = FindAvdHome();
            ScanAvds(env.AvdHome, env.ExistingAvds);
            return env;
        }

        private static string FindSdkRoot()
        {
            string[] candidates = new string[]
            {
                Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
                Environment.GetEnvironmentVariable("ANDROID_HOME"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"),
                @"C:\Android\Sdk",
                @"D:\Android\Sdk",
                @"E:\Android\Sdk"
            };

            string firstValid = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                string dir = candidates[i];
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    if (firstValid == null) firstValid = dir;
                    if (Directory.Exists(Path.Combine(dir, "system-images")))
                    {
                        return dir;
                    }
                }
            }
            return firstValid;
        }

        public static string FindAvdHome()
        {
            string avdEnv = Environment.GetEnvironmentVariable("ANDROID_AVD_HOME");
            if (!string.IsNullOrEmpty(avdEnv)) return avdEnv;

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, ".android", "avd");
        }

        private static void ScanSystemImages(string sdkRoot, List<SystemImageInfo> results)
        {
            string sysImgRoot = Path.Combine(sdkRoot, "system-images");
            if (!Directory.Exists(sysImgRoot)) return;

            string[] apiDirs = Directory.GetDirectories(sysImgRoot);
            for (int i = 0; i < apiDirs.Length; i++)
            {
                string apiName = Path.GetFileName(apiDirs[i]);
                string[] tagDirs = Directory.GetDirectories(apiDirs[i]);
                for (int j = 0; j < tagDirs.Length; j++)
                {
                    string tagName = Path.GetFileName(tagDirs[j]);
                    string[] abiDirs = Directory.GetDirectories(tagDirs[j]);
                    for (int k = 0; k < abiDirs.Length; k++)
                    {
                        string abiName = Path.GetFileName(abiDirs[k]);
                        string systemImgFile = Path.Combine(abiDirs[k], "system.img");
                        string userdataImgFile = Path.Combine(abiDirs[k], "userdata.img");
                        if (!File.Exists(systemImgFile) && !File.Exists(userdataImgFile)) continue;

                        SystemImageInfo info = new SystemImageInfo();
                        info.ApiLevel = apiName;
                        info.Tag = tagName;
                        info.Abi = abiName;
                        info.RelativeSysDir = Path.Combine("system-images", apiName, tagName, abiName) + Path.DirectorySeparatorChar;
                        info.HasGooglePlay = tagName.IndexOf("playstore", StringComparison.OrdinalIgnoreCase) >= 0;
                        info.HasGoogleApis = info.HasGooglePlay || tagName.IndexOf("google_apis", StringComparison.OrdinalIgnoreCase) >= 0;
                        results.Add(info);
                    }
                }
            }
        }

        private static void ScanAvds(string avdHome, List<string> avds)
        {
            if (string.IsNullOrEmpty(avdHome) || !Directory.Exists(avdHome)) return;
            string[] iniFiles = Directory.GetFiles(avdHome, "*.ini");
            for (int i = 0; i < iniFiles.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(iniFiles[i]);
                string avdDir = Path.Combine(avdHome, name + ".avd");
                if (Directory.Exists(avdDir))
                {
                    avds.Add(name);
                }
            }
        }

        public static SystemImageInfo SelectBestImageForMode(List<SystemImageInfo> images, bool liteMode)
        {
            if (images == null || images.Count == 0) return null;

            // Prefer x86_64 on Windows hosts
            SystemImageInfo fallback = null;
            for (int i = 0; i < images.Count; i++)
            {
                SystemImageInfo img = images[i];
                bool isX64 = string.Equals(img.Abi, "x86_64", StringComparison.OrdinalIgnoreCase);
                if (liteMode)
                {
                    // Lite mode prefers non-Google-Play AOSP image ("default" or "aosp_atd")
                    if (!img.HasGooglePlay && !img.HasGoogleApis && isX64) return img;
                    if (!img.HasGooglePlay && fallback == null) fallback = img;
                }
                else
                {
                    // Standard mode prefers Google Play / Google APIs x86_64
                    if (img.HasGooglePlay && isX64) return img;
                    if (img.HasGoogleApis && isX64 && fallback == null) fallback = img;
                }
            }

            if (fallback != null) return fallback;

            for (int i = 0; i < images.Count; i++)
            {
                if (string.Equals(images[i].Abi, "x86_64", StringComparison.OrdinalIgnoreCase))
                    return images[i];
            }

            return images[0];
        }
    }
}

