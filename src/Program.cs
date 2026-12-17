using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Roiddex.Models;
using Roiddex.Services;
using Roiddex.UI;

namespace Roiddex
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                if (string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
                {
                    string reportPath = args.Length > 1 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-report.txt");
                    return RunSelfTest(reportPath);
                }
                if (string.Equals(args[0], "--stop", StringComparison.OrdinalIgnoreCase))
                {
                    SdkEnvironment sdk = SdkLocator.Discover();
                    EmulatorController ctrl = new EmulatorController();
                    StopOutcome stop = ctrl.StopFully(sdk);
                    Console.WriteLine(stop.Message);
                    return stop.CleanExit ? 0 : 1;
                }
                if (string.Equals(args[0], "--install-image", StringComparison.OrdinalIgnoreCase))
                {
                    bool lite = HasArg(args, "--lite");
                    SdkEnvironment sdk = SdkLocator.Discover();
                    SetupOutcome res = SdkSetupService.InstallSystemImage(sdk, lite, delegate(string l) { Console.WriteLine(l); });
                    Console.WriteLine(res.Message);
                    return res.Success ? 0 : 1;
                }
                if (string.Equals(args[0], "--start", StringComparison.OrdinalIgnoreCase))
                {
                    bool lite = HasArg(args, "--lite");
                    return RunCliStart(lite);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static bool HasArg(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static int RunCliStart(bool lite)
        {
            SdkEnvironment sdk = SdkLocator.Discover();
            LaunchProfile profile = lite ? LaunchProfile.CreateLite() : LaunchProfile.CreateStandard(LaunchProfile.DefaultStandardRamMb);
            SystemMonitor mon = new SystemMonitor();
            MemoryCheckResult mem = mon.CheckPreLaunchMemory(profile.RamMb);
            Console.WriteLine(mem.Summary);

            SystemImageInfo img = SdkLocator.SelectBestImageForMode(sdk.SystemImages, lite);
            AvdApplyResult cfg = AvdManager.EnsureAndConfigureAvd(sdk, profile, img, null);
            Console.WriteLine(cfg.Message);
            if (!cfg.Success) return 2;

            EmulatorController ctrl = new EmulatorController();
            LaunchOutcome outcome = ctrl.Launch(sdk, profile, cfg.AvdName);
            Console.WriteLine(outcome.Message);
            return outcome.Started ? 0 : 1;
        }

        private static int RunSelfTest(string reportPath)
        {
            StringBuilder report = new StringBuilder();
            int failures = 0;

            Action<string, bool, string> assertCheck = delegate(string name, bool ok, string detail)
            {
                if (!ok) failures++;
                report.AppendLine(string.Format("[{0}] {1}: {2}", ok ? "PASS" : "FAIL", name, detail));
            };

            Action<string> measureApp = delegate(string stage)
            {
                using (Process self = Process.GetCurrentProcess())
                {
                    self.Refresh();
                    double wsMb = self.WorkingSet64 / (1024.0 * 1024.0);
                    double privMb = self.PrivateMemorySize64 / (1024.0 * 1024.0);
                    double heapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
                    report.AppendLine(string.Format("[MEASURE] {0} -> WorkingSet={1:F2} MB, Private={2:F2} MB, ManagedHeap={3:F2} MB, TotalCpuMs={4:F1} ms",
                        stage, wsMb, privMb, heapMb, self.TotalProcessorTime.TotalMilliseconds));
                }
            };

            measureApp("Baseline Startup");

            // Feature 1: System Monitor & Pre-launch RAM Check
            SystemMonitor monitor = new SystemMonitor();
            Thread.Sleep(150);
            SystemSnapshot snap = monitor.CaptureSnapshot();
            assertCheck("Live RAM & CPU Monitor", snap.TotalRamMb > 0 && snap.AvailableRamMb > 0,
                string.Format("Total={0} MB, Free={1} MB, Load={2}%, SysCPU={3:F1}%", snap.TotalRamMb, snap.AvailableRamMb, snap.RamLoadPercent, snap.SystemCpuPercent));

            MemoryCheckResult okCheck = SystemMonitor.EvaluatePreLaunchMemory(4200, 8192, 2048);
            MemoryCheckResult warnCheck = SystemMonitor.EvaluatePreLaunchMemory(2600, 8192, 2048);
            MemoryCheckResult critCheck = SystemMonitor.EvaluatePreLaunchMemory(2100, 8192, 2048);
            assertCheck("Pre-launch RAM Check Levels",
                okCheck.Level == MemoryCheckLevel.Ok && warnCheck.Level == MemoryCheckLevel.Warning && critCheck.Level == MemoryCheckLevel.Critical,
                string.Format("4200->{0}, 2600->{1}, 2100->{2}", okCheck.Level, warnCheck.Level, critCheck.Level));
            measureApp("After Feature: SystemMonitor + Pre-Launch RAM Check");

            // Feature 2: Standard & Lite Profiles + AVD Config Generation
            LaunchProfile std = LaunchProfile.CreateStandard(LaunchProfile.DefaultStandardRamMb);
            LaunchProfile stdMax = LaunchProfile.CreateStandard(4096); // must clamp to 3072
            LaunchProfile lite = LaunchProfile.CreateLite();
            assertCheck("Profile RAM & Resolution Rules",
                std.RamMb == 2048 && std.CpuCores == 2 && std.Width == 720 && std.Height == 1280 &&
                stdMax.RamMb == 3072 &&
                lite.RamMb == 1536 && lite.Width == 540 && lite.Height == 960,
                string.Format("Std={0}MB {1}x{2}, ClampedMax={3}MB, Lite={4}MB {5}x{6}",
                    std.RamMb, std.Width, std.Height, stdMax.RamMb, lite.RamMb, lite.Width, lite.Height));

            SystemImageInfo fakePlayImg = new SystemImageInfo
            {
                ApiLevel = "android-35",
                Tag = "google_apis_playstore",
                Abi = "x86_64",
                RelativeSysDir = "system-images\\android-35\\google_apis_playstore\\x86_64\\",
                HasGooglePlay = true,
                HasGoogleApis = true
            };
            SystemImageInfo fakeAospImg = new SystemImageInfo
            {
                ApiLevel = "android-35",
                Tag = "default",
                Abi = "x86_64",
                RelativeSysDir = "system-images\\android-35\\default\\x86_64\\",
                HasGooglePlay = false,
                HasGoogleApis = false
            };

            Dictionary<string, string> stdCfg = AvdManager.BuildConfigOverrides(std, fakePlayImg);
            Dictionary<string, string> liteCfg = AvdManager.BuildConfigOverrides(lite, fakeAospImg);
            assertCheck("AVD Config Overrides (Hardware/QuickBoot/Play)",
                stdCfg["hw.ramSize"] == "2048" &&
                stdCfg["hw.cpu.ncore"] == "2" &&
                stdCfg["hw.gpu.mode"] == "host" &&
                stdCfg["hw.camera.back"] == "none" &&
                stdCfg["hw.audioOutput"] == "no" &&
                stdCfg["fastboot.forceFastBoot"] == "yes" &&
                stdCfg["PlayStore.enabled"] == "yes" &&
                liteCfg["hw.ramSize"] == "1536" &&
                liteCfg["PlayStore.enabled"] == "no",
                "Verified hardware stripping, GPU host, Quick Boot, optional audio, and Lite PlayStore=no");

            // Verify real disk AVD ini writing in an isolated temp AVD_HOME
            string tempAvdHome = Path.Combine(Path.GetTempPath(), "roiddex_test_avd_" + Guid.NewGuid().ToString("N"));
            try
            {
                SdkEnvironment fakeSdk = new SdkEnvironment();
                fakeSdk.SdkRoot = Path.GetTempPath();
                fakeSdk.AvdHome = tempAvdHome;
                AvdApplyResult diskRes = AvdManager.EnsureAndConfigureAvd(fakeSdk, lite, fakeAospImg, null);
                Dictionary<string, string> written = AvdManager.ReadIni(diskRes.ConfigIniPath);
                assertCheck("AVD Disk Write & INI Roundtrip",
                    diskRes.Success && File.Exists(diskRes.ConfigIniPath) &&
                    written["hw.ramSize"] == "1536" && written["hw.lcd.width"] == "540" && written["PlayStore.enabled"] == "no",
                    diskRes.Message);
            }
            finally
            {
                if (Directory.Exists(tempAvdHome)) Directory.Delete(tempAvdHome, true);
            }
            measureApp("After Feature: AVD Config & Standard/Lite Profiles");

            // Feature 3: Emulator Command Builder & GPU Fallback Args + Setup Package Selection
            string hostArgs = EmulatorController.BuildEmulatorArguments(std, "Roiddex_Standard", GpuMode.HardwareHost);
            string swArgs = EmulatorController.BuildEmulatorArguments(lite, "Roiddex_Lite", GpuMode.SoftwareFallback);
            string stdPkg = SdkSetupService.GetRecommendedImagePackage(SdkLocator.Discover(), false);
            string litePkg = SdkSetupService.GetRecommendedImagePackage(SdkLocator.Discover(), true);
            assertCheck("Emulator CLI Flags, GPU Fallback & Image Setup Package",
                hostArgs.Contains("-gpu host") && hostArgs.Contains("-no-boot-anim") && hostArgs.Contains("-no-audio") &&
                hostArgs.Contains("-camera-back none") && !hostArgs.Contains("-no-snapshot-load") &&
                swArgs.Contains("-gpu swiftshader_indirect") && swArgs.Contains("-memory 1536") &&
                stdPkg.Contains("google_apis_playstore") && litePkg.Contains(";default;x86_64"),
                "HostArgs=[" + hostArgs + "] | StdPkg=" + stdPkg + " | LitePkg=" + litePkg);
            measureApp("After Feature: EmulatorController");

            // Feature 4: Live WinForms UI Instantiation & Reduced Effects Mode (< 200 MB budget)
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (MainForm form = new MainForm())
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                Thread.Sleep(250);
                Application.DoEvents();
                measureApp("After Feature: Full WinForms UI Active (Normal Effects)");

                form.SetReducedEffectsForTest(true);
                Application.DoEvents();
                Thread.Sleep(150);
                Application.DoEvents();
                measureApp("After Feature: Full WinForms UI (Reduced Effects + WorkingSet Trim)");

                using (Process self = Process.GetCurrentProcess())
                {
                    self.Refresh();
                    double uiWsMb = self.WorkingSet64 / (1024.0 * 1024.0);
                    assertCheck("App Memory Budget (< 200 MB)", uiWsMb < 200.0,
                        string.Format("Measured UI WorkingSet={0:F2} MB (limit 200.00 MB)", uiWsMb));
                }
                form.Close();
            }

            report.AppendLine("Total Failures: " + failures);
            File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            return failures == 0 ? 0 : 1;
        }
    }
}
