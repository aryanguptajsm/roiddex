using System;

namespace Roiddex.Models
{
    public enum DeviceMode
    {
        Standard = 0,
        Lite = 1
    }

    public enum GpuMode
    {
        HardwareHost = 0,
        SoftwareFallback = 1
    }

    public sealed class LaunchProfile
    {
        public const int DefaultStandardRamMb = 2048;
        public const int MaxStandardRamMb = 3072;
        public const int MinStandardRamMb = 1536;
        public const int LiteRamMb = 1536;
        public const int DefaultCores = 2;

        public const int StandardWidth = 720;
        public const int StandardHeight = 1280;
        public const int StandardDensity = 320;

        public const int LiteWidth = 540;
        public const int LiteHeight = 960;
        public const int LiteDensity = 240;

        public const string StandardAvdName = "Roiddex_Standard";
        public const string LiteAvdName = "Roiddex_Lite";

        public DeviceMode Mode { get; set; }
        public int RamMb { get; set; }
        public int CpuCores { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Density { get; set; }
        public GpuMode PreferredGpu { get; set; }
        public bool EnableBootAnimation { get; set; }
        public bool EnableCamerasAndUnusedHardware { get; set; }
        public bool EnableAudio { get; set; }
        public bool UseQuickBoot { get; set; }
        public string AvdName { get; set; }
        public string SystemImageSubdir { get; set; }

        public static LaunchProfile CreateStandard(int ramMb)
        {
            int clampedRam = ramMb;
            if (clampedRam < MinStandardRamMb) clampedRam = MinStandardRamMb;
            if (clampedRam > MaxStandardRamMb) clampedRam = MaxStandardRamMb;

            LaunchProfile p = new LaunchProfile();
            p.Mode = DeviceMode.Standard;
            p.RamMb = clampedRam;
            p.CpuCores = DefaultCores;
            p.Width = StandardWidth;
            p.Height = StandardHeight;
            p.Density = StandardDensity;
            p.PreferredGpu = GpuMode.HardwareHost;
            p.EnableBootAnimation = false;
            p.EnableCamerasAndUnusedHardware = false;
            p.EnableAudio = false;
            p.UseQuickBoot = true;
            p.AvdName = StandardAvdName;
            p.SystemImageSubdir = null;
            return p;
        }

        public static LaunchProfile CreateLite()
        {
            LaunchProfile p = new LaunchProfile();
            p.Mode = DeviceMode.Lite;
            p.RamMb = LiteRamMb;
            p.CpuCores = DefaultCores;
            p.Width = LiteWidth;
            p.Height = LiteHeight;
            p.Density = LiteDensity;
            p.PreferredGpu = GpuMode.HardwareHost;
            p.EnableBootAnimation = false;
            p.EnableCamerasAndUnusedHardware = false;
            p.EnableAudio = false;
            p.UseQuickBoot = true;
            p.AvdName = LiteAvdName;
            p.SystemImageSubdir = null;
            return p;
        }

        public static string GetLiteTradeoffsExplanation()
        {
            return
                "Lite Mode uses 1.5 GB RAM, 540x960 resolution, and an AOSP image without Google Play.\r\n" +
                "What you lose without Google Play:\r\n" +
                "- No Google Play Store app (install apps via APK sideloading / ADB).\r\n" +
                "- No Google Play Services (apps needing Google Sign-In, Play Integrity, Google Maps SDK, or Firebase push notifications may fail or show errors).\r\n" +
                "- No pre-installed Google apps (Chrome, Gmail, YouTube, Maps).\r\n" +
                "- No Play auto-updates or Play Protect.";
        }
    }
}

