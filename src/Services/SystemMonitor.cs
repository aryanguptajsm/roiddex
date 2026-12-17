using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Roiddex.Services
{
    public enum MemoryCheckLevel
    {
        Ok = 0,
        Warning = 1,
        Critical = 2
    }

    public sealed class MemoryCheckResult
    {
        public MemoryCheckLevel Level { get; set; }
        public long FreeRamMb { get; set; }
        public long TotalRamMb { get; set; }
        public int RequestedAndroidRamMb { get; set; }
        public long RecommendedFreeMb { get; set; }
        public string Summary { get; set; }
    }

    public sealed class SystemSnapshot
    {
        public long TotalRamMb { get; set; }
        public long AvailableRamMb { get; set; }
        public long UsedRamMb { get; set; }
        public int RamLoadPercent { get; set; }
        public double SystemCpuPercent { get; set; }

        public double AppWorkingSetMb { get; set; }
        public double AppPrivateMb { get; set; }
        public double AppManagedHeapMb { get; set; }
        public double AppCpuPercent { get; set; }

        public bool EmulatorRunning { get; set; }
        public int EmulatorProcessCount { get; set; }
        public double EmulatorRamMb { get; set; }
        public double EmulatorCpuPercent { get; set; }
    }

    public sealed class SystemMonitor
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        private readonly object _sync = new object();
        private bool _hasPrevSysTimes;
        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;

        private bool _hasPrevAppCpu;
        private DateTime _prevAppSampleUtc;
        private TimeSpan _prevAppCpuTime;

        private bool _hasPrevEmuCpu;
        private DateTime _prevEmuSampleUtc;
        private TimeSpan _prevEmuCpuTime;

        public SystemMonitor()
        {
            SampleSystemCpuDelta();
            SampleAppCpuDelta();
        }

        private static ulong ToUInt64(FILETIME ft)
        {
            return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
        }

        private double SampleSystemCpuDelta()
        {
            FILETIME idleFt, kernelFt, userFt;
            if (!GetSystemTimes(out idleFt, out kernelFt, out userFt))
            {
                return 0.0;
            }

            ulong idle = ToUInt64(idleFt);
            ulong kernel = ToUInt64(kernelFt);
            ulong user = ToUInt64(userFt);

            if (!_hasPrevSysTimes)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasPrevSysTimes = true;
                return 0.0;
            }

            ulong idleDiff = idle - _prevIdle;
            ulong kernelDiff = kernel - _prevKernel;
            ulong userDiff = user - _prevUser;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            ulong total = kernelDiff + userDiff;
            if (total == 0) return 0.0;
            double busy = (double)(total - idleDiff) * 100.0 / (double)total;
            if (busy < 0.0) busy = 0.0;
            if (busy > 100.0) busy = 100.0;
            return busy;
        }

        private double SampleAppCpuDelta()
        {
            using (Process self = Process.GetCurrentProcess())
            {
                DateTime now = DateTime.UtcNow;
                TimeSpan cpu = self.TotalProcessorTime;
                if (!_hasPrevAppCpu)
                {
                    _prevAppSampleUtc = now;
                    _prevAppCpuTime = cpu;
                    _hasPrevAppCpu = true;
                    return 0.0;
                }

                double elapsedMs = (now - _prevAppSampleUtc).TotalMilliseconds;
                double cpuMs = (cpu - _prevAppCpuTime).TotalMilliseconds;
                _prevAppSampleUtc = now;
                _prevAppCpuTime = cpu;

                if (elapsedMs <= 1.0) return 0.0;
                double pct = (cpuMs / (elapsedMs * Environment.ProcessorCount)) * 100.0;
                if (pct < 0.0) pct = 0.0;
                if (pct > 100.0) pct = 100.0;
                return pct;
            }
        }

        public static List<Process> FindEmulatorProcesses()
        {
            List<Process> list = new List<Process>();
            Process[] all = Process.GetProcesses();
            for (int i = 0; i < all.Length; i++)
            {
                Process p = all[i];
                bool match = false;
                try
                {
                    string name = p.ProcessName;
                    if (string.Equals(name, "emulator", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "emulator-arm", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "emulator-x86", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "emulator64-x86", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("qemu-system-", StringComparison.OrdinalIgnoreCase))
                    {
                        match = true;
                    }
                }
                catch
                {
                    match = false;
                }

                if (match)
                {
                    list.Add(p);
                }
                else
                {
                    p.Dispose();
                }
            }
            return list;
        }

        public SystemSnapshot CaptureSnapshot()
        {
            lock (_sync)
            {
                SystemSnapshot snap = new SystemSnapshot();

                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref mem))
                {
                    const double mb = 1024.0 * 1024.0;
                    snap.TotalRamMb = (long)(mem.ullTotalPhys / mb);
                    snap.AvailableRamMb = (long)(mem.ullAvailPhys / mb);
                    snap.UsedRamMb = snap.TotalRamMb - snap.AvailableRamMb;
                    snap.RamLoadPercent = (int)mem.dwMemoryLoad;
                }

                snap.SystemCpuPercent = SampleSystemCpuDelta();

                using (Process self = Process.GetCurrentProcess())
                {
                    self.Refresh();
                    snap.AppWorkingSetMb = self.WorkingSet64 / (1024.0 * 1024.0);
                    snap.AppPrivateMb = self.PrivateMemorySize64 / (1024.0 * 1024.0);
                    snap.AppManagedHeapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
                }
                snap.AppCpuPercent = SampleAppCpuDelta();

                List<Process> emuProcs = FindEmulatorProcesses();
                try
                {
                    snap.EmulatorProcessCount = emuProcs.Count;
                    snap.EmulatorRunning = emuProcs.Count > 0;

                    if (emuProcs.Count > 0)
                    {
                        long totalWs = 0;
                        TimeSpan totalCpu = TimeSpan.Zero;
                        for (int i = 0; i < emuProcs.Count; i++)
                        {
                            try
                            {
                                emuProcs[i].Refresh();
                                totalWs += emuProcs[i].WorkingSet64;
                                totalCpu += emuProcs[i].TotalProcessorTime;
                            }
                            catch
                            {
                            }
                        }
                        snap.EmulatorRamMb = totalWs / (1024.0 * 1024.0);

                        DateTime now = DateTime.UtcNow;
                        if (_hasPrevEmuCpu)
                        {
                            double elapsedMs = (now - _prevEmuSampleUtc).TotalMilliseconds;
                            double cpuMs = (totalCpu - _prevEmuCpuTime).TotalMilliseconds;
                            if (elapsedMs > 1.0 && cpuMs >= 0.0)
                            {
                                double pct = (cpuMs / (elapsedMs * Environment.ProcessorCount)) * 100.0;
                                if (pct > 100.0) pct = 100.0;
                                snap.EmulatorCpuPercent = pct;
                            }
                        }
                        _prevEmuSampleUtc = now;
                        _prevEmuCpuTime = totalCpu;
                        _hasPrevEmuCpu = true;
                    }
                    else
                    {
                        _hasPrevEmuCpu = false;
                        snap.EmulatorRamMb = 0.0;
                        snap.EmulatorCpuPercent = 0.0;
                    }
                }
                finally
                {
                    for (int i = 0; i < emuProcs.Count; i++)
                    {
                        emuProcs[i].Dispose();
                    }
                }

                return snap;
            }
        }

        public MemoryCheckResult CheckPreLaunchMemory(int requestedAndroidRamMb)
        {
            SystemSnapshot snap = CaptureSnapshot();
            return EvaluatePreLaunchMemory(snap.AvailableRamMb, snap.TotalRamMb, requestedAndroidRamMb);
        }

        public static MemoryCheckResult EvaluatePreLaunchMemory(long freeRamMb, long totalRamMb, int requestedAndroidRamMb)
        {
            const long hostHeadroomMb = 768;
            const long criticalHeadroomMb = 384;

            long recommendedFreeMb = requestedAndroidRamMb + hostHeadroomMb;
            long criticalFreeMb = requestedAndroidRamMb + criticalHeadroomMb;

            MemoryCheckResult res = new MemoryCheckResult();
            res.FreeRamMb = freeRamMb;
            res.TotalRamMb = totalRamMb;
            res.RequestedAndroidRamMb = requestedAndroidRamMb;
            res.RecommendedFreeMb = recommendedFreeMb;

            if (freeRamMb < criticalFreeMb)
            {
                res.Level = MemoryCheckLevel.Critical;
                res.Summary = string.Format(
                    "Critically low free RAM: {0} MB free, but {1} MB Android + host headroom needs ~{2} MB (minimum {3} MB). Windows may freeze or kill the emulator.",
                    freeRamMb, requestedAndroidRamMb, recommendedFreeMb, criticalFreeMb);
            }
            else if (freeRamMb < recommendedFreeMb)
            {
                res.Level = MemoryCheckLevel.Warning;
                res.Summary = string.Format(
                    "Low free RAM: {0} MB free out of {1} MB total. Launching {2} MB Android leaves under {3} MB for Windows and Roiddex. Consider closing background apps or switching to Lite Mode (1536 MB).",
                    freeRamMb, totalRamMb, requestedAndroidRamMb, hostHeadroomMb);
            }
            else
            {
                res.Level = MemoryCheckLevel.Ok;
                res.Summary = string.Format(
                    "RAM check passed: {0} MB free (requested {1} MB for Android + {2} MB host headroom).",
                    freeRamMb, requestedAndroidRamMb, hostHeadroomMb);
            }

            return res;
        }
    }
}

