using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Roiddex.Models;

namespace Roiddex.Services
{
    public sealed class LaunchOutcome
    {
        public bool Started { get; set; }
        public bool UsedSoftwareFallback { get; set; }
        public string CommandLine { get; set; }
        public string Message { get; set; }
    }

    public sealed class StopOutcome
    {
        public bool CleanExit { get; set; }
        public int KilledProcessCount { get; set; }
        public string Message { get; set; }
    }

    public sealed class EmulatorController
    {
        private readonly object _sync = new object();
        private Process _emulatorProcess;
        private GpuMode _activeGpuMode = GpuMode.HardwareHost;
        private bool _isStopping;

        public event Action<string> LogLine;
        public event Action<bool, GpuMode> StateChanged;

        public bool IsRunning
        {
            get
            {
                lock (_sync)
                {
                    if (_emulatorProcess != null && !_emulatorProcess.HasExited) return true;
                }
                List<Process> procs = SystemMonitor.FindEmulatorProcesses();
                int count = procs.Count;
                for (int i = 0; i < procs.Count; i++) procs[i].Dispose();
                return count > 0;
            }
        }

        public GpuMode ActiveGpuMode
        {
            get { return _activeGpuMode; }
        }

        private void EmitLog(string msg)
        {
            Action<string> handler = LogLine;
            if (handler != null) handler(msg);
        }

        private void EmitState(bool running, GpuMode gpu)
        {
            Action<bool, GpuMode> handler = StateChanged;
            if (handler != null) handler(running, gpu);
        }

        public static string BuildEmulatorArguments(LaunchProfile profile, string avdName, GpuMode gpuMode)
        {
            List<string> args = new List<string>();
            args.Add("-avd \"" + avdName + "\"");
            args.Add("-memory " + profile.RamMb);
            args.Add("-cores " + profile.CpuCores);
            args.Add("-gpu " + (gpuMode == GpuMode.HardwareHost ? "host" : "swiftshader_indirect"));

            if (!profile.EnableBootAnimation)
            {
                args.Add("-no-boot-anim");
            }
            if (!profile.EnableAudio)
            {
                args.Add("-no-audio");
            }
            if (!profile.EnableCamerasAndUnusedHardware)
            {
                args.Add("-camera-back none");
                args.Add("-camera-front none");
            }
            if (!profile.UseQuickBoot)
            {
                args.Add("-no-snapshot-load");
            }
            args.Add("-no-metrics");

            return string.Join(" ", args.ToArray());
        }

        public LaunchOutcome Launch(SdkEnvironment sdk, LaunchProfile profile, string avdName)
        {
            LaunchOutcome outcome = new LaunchOutcome();

            if (sdk == null || !sdk.IsValid)
            {
                outcome.Started = false;
                outcome.Message = "Android emulator.exe not found in SDK.";
                return outcome;
            }

            if (IsRunning)
            {
                outcome.Started = false;
                outcome.Message = "Only one virtual device can run at a time. Stop the active emulator first.";
                return outcome;
            }

            GpuMode firstGpu = profile.PreferredGpu;
            outcome = TryStartOnce(sdk, profile, avdName, firstGpu, true);

            if (!outcome.Started && firstGpu == GpuMode.HardwareHost && ShouldFallbackToSoftware(outcome.Message))
            {
                EmitLog("Hardware GPU failed; falling back to software rendering (-gpu swiftshader_indirect)...");
                AvdManager.EnsureAndConfigureAvd(sdk, CreateSoftwareClone(profile), null, avdName);
                outcome = TryStartOnce(sdk, profile, avdName, GpuMode.SoftwareFallback, false);
                if (outcome.Started)
                {
                    outcome.UsedSoftwareFallback = true;
                    outcome.Message = "Started with software rendering fallback (-gpu swiftshader_indirect) after hardware GPU failed.";
                }
            }

            return outcome;
        }

        private static LaunchProfile CreateSoftwareClone(LaunchProfile src)
        {
            LaunchProfile copy = src.Mode == DeviceMode.Lite
                ? LaunchProfile.CreateLite()
                : LaunchProfile.CreateStandard(src.RamMb);
            copy.PreferredGpu = GpuMode.SoftwareFallback;
            copy.EnableAudio = src.EnableAudio;
            copy.EnableBootAnimation = src.EnableBootAnimation;
            copy.EnableCamerasAndUnusedHardware = src.EnableCamerasAndUnusedHardware;
            copy.UseQuickBoot = src.UseQuickBoot;
            return copy;
        }

        private static bool ShouldFallbackToSoftware(string errorText)
        {
            if (string.IsNullOrEmpty(errorText)) return true;
            string lower = errorText.ToLowerInvariant();
            return lower.Contains("gpu") ||
                   lower.Contains("opengl") ||
                   lower.Contains("vulkan") ||
                   lower.Contains("angle") ||
                   lower.Contains("renderer") ||
                   lower.Contains("exited immediately");
        }

        private LaunchOutcome TryStartOnce(SdkEnvironment sdk, LaunchProfile profile, string avdName, GpuMode gpuMode, bool watchStartupFailure)
        {
            LaunchOutcome outcome = new LaunchOutcome();
            string args = BuildEmulatorArguments(profile, avdName, gpuMode);
            outcome.CommandLine = "\"" + sdk.EmulatorExe + "\" " + args;
            EmitLog("Launching: " + outcome.CommandLine);

            StringBuilder stderrBuffer = new StringBuilder();
            Process proc = new Process();
            proc.StartInfo.FileName = sdk.EmulatorExe;
            proc.StartInfo.Arguments = args;
            proc.StartInfo.WorkingDirectory = Path.GetDirectoryName(sdk.EmulatorExe);
            proc.StartInfo.UseShellExecute = false;
            proc.StartInfo.CreateNoWindow = true;
            proc.StartInfo.RedirectStandardError = true;
            proc.StartInfo.RedirectStandardOutput = true;
            proc.EnableRaisingEvents = true;

            proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.Data)) EmitLog("[emu] " + e.Data);
            };
            proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    lock (stderrBuffer) { stderrBuffer.AppendLine(e.Data); }
                    EmitLog("[emu:err] " + e.Data);
                }
            };
            proc.Exited += delegate(object s, EventArgs e)
            {
                if (!_isStopping)
                {
                    EmitLog("Emulator process exited.");
                    EmitState(false, _activeGpuMode);
                }
            };

            try
            {
                if (!proc.Start())
                {
                    outcome.Started = false;
                    outcome.Message = "Failed to start emulator process.";
                    proc.Dispose();
                    return outcome;
                }

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                if (watchStartupFailure)
                {
                    // Wait briefly on the background launch thread to catch immediate GPU/driver crash
                    if (proc.WaitForExit(7000))
                    {
                        string err;
                        lock (stderrBuffer) { err = stderrBuffer.ToString(); }
                        outcome.Started = false;
                        outcome.Message = "Emulator exited immediately (code " + proc.ExitCode + "). " + err;
                        proc.Dispose();
                        return outcome;
                    }
                }

                lock (_sync)
                {
                    _emulatorProcess = proc;
                    _activeGpuMode = gpuMode;
                }
                EmitState(true, gpuMode);
                outcome.Started = true;
                outcome.Message = "Emulator running (" + (gpuMode == GpuMode.HardwareHost ? "Hardware GPU" : "Software Fallback") + ").";
                return outcome;
            }
            catch (Exception ex)
            {
                outcome.Started = false;
                outcome.Message = "Exception starting emulator: " + ex.Message;
                try { proc.Dispose(); } catch { }
                return outcome;
            }
        }

        public StopOutcome StopFully(SdkEnvironment sdk)
        {
            StopOutcome outcome = new StopOutcome();
            _isStopping = true;
            try
            {
                // 1. Try graceful ADB kill so Quick Boot saves snapshot cleanly
                if (sdk != null && !string.IsNullOrEmpty(sdk.AdbExe) && File.Exists(sdk.AdbExe))
                {
                    try
                    {
                        EmitLog("Requesting graceful emulator shutdown via adb emu kill...");
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = sdk.AdbExe;
                        psi.Arguments = "emu kill";
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        using (Process adb = Process.Start(psi))
                        {
                            if (adb != null) adb.WaitForExit(3000);
                        }
                    }
                    catch
                    {
                    }
                }

                // 2. Wait briefly for graceful exit
                DateTime deadline = DateTime.UtcNow.AddSeconds(6);
                while (DateTime.UtcNow < deadline)
                {
                    List<Process> alive = SystemMonitor.FindEmulatorProcesses();
                    int count = alive.Count;
                    for (int i = 0; i < alive.Count; i++) alive[i].Dispose();
                    if (count == 0) break;
                    Thread.Sleep(250);
                }

                // 3. Force kill any lingering emulator or QEMU processes to guarantee RAM is freed
                int killed = 0;
                List<Process> remaining = SystemMonitor.FindEmulatorProcesses();
                for (int i = 0; i < remaining.Count; i++)
                {
                    Process p = remaining[i];
                    try
                    {
                        if (!p.HasExited)
                        {
                            EmitLog("Terminating process " + p.ProcessName + " (PID " + p.Id + ") to free RAM...");
                            p.Kill();
                            p.WaitForExit(4000);
                            killed++;
                        }
                    }
                    catch (Exception ex)
                    {
                        EmitLog("Kill warning for PID " + p.Id + ": " + ex.Message);
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }

                lock (_sync)
                {
                    if (_emulatorProcess != null)
                    {
                        try { _emulatorProcess.Dispose(); } catch { }
                        _emulatorProcess = null;
                    }
                }

                // Verify zero emulator processes remain
                List<Process> after = SystemMonitor.FindEmulatorProcesses();
                int afterCount = after.Count;
                for (int i = 0; i < after.Count; i++) after[i].Dispose();

                outcome.KilledProcessCount = killed;
                outcome.CleanExit = afterCount == 0;
                outcome.Message = outcome.CleanExit
                    ? (killed > 0 ? "Emulator stopped and " + killed + " lingering process(es) terminated; RAM freed." : "Emulator stopped cleanly; RAM freed.")
                    : "Warning: " + afterCount + " emulator process(es) still alive.";

                EmitLog(outcome.Message);
                EmitState(false, _activeGpuMode);
                return outcome;
            }
            finally
            {
                _isStopping = false;
            }
        }
    }
}
