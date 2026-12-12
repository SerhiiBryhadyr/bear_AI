#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
#define MAC_STATS
#endif
// =====================================================================
// MacStats - what the Mac itself is doing while the game runs (11.12)
// ---------------------------------------------------------------------
// Reads system numbers WITHOUT a terminal and without a password:
//   - every CPU core: % busy (the same numbers as Activity Monitor's
//     "CPU History" window) - Mach API host_processor_info;
//   - memory: free share ("memory pressure"), used / compressed /
//     wired, swap and how much went to / from swap - sysctl + vm_stat;
//   - GPU: % busy and its memory - ioreg (IOAccelerator);
//   - processes: Unity's CPU and memory, the top 10 by CPU - ps;
//   - heat and power: thermal state (Nominal / Fair / Serious /
//     Critical), Low Power Mode - NSProcessInfo; power source - pmset.
// Used only by PerfRecorder and only while it records: nothing here
// runs by itself. On another OS every value is simply "n/a".
// Not read: core frequencies (need powermetrics = sudo, a password).
// The thermal state and the FPS trend show throttling anyway.
// =====================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// One reading of the Mac (MacStats.Sample). -1 / null = could not read.
public class MacSnapshot
{
    public int Sequence;                        // 1, 2, 3... - one number per reading
    public float[] CorePercent;                 // every core, % busy since the previous reading
    public float CpuTotalPercent = -1f;         // the whole CPU, 0-100
    public float UnityCpuPercent = -1f;         // Unity, % of ONE core (as Activity Monitor: 400% = 4 cores)
    public float UnityRssMB = -1f;              // Unity's memory in RAM
    public float GpuPercent = -1f, GpuRendererPercent = -1f, GpuTilerPercent = -1f, GpuMemoryMB = -1f;
    public float FreePercent = -1f;             // memory pressure (kern.memorystatus_level): low = bad
    public float SwapUsedMB = -1f;
    public float UsedMB = -1f, AppMB = -1f, WiredMB = -1f, CompressedMB = -1f, FilesMB = -1f, FreeMB = -1f;
    public float SwapInMB = -1f, SwapOutMB = -1f, PageInMB = -1f, PageOutMB = -1f;   // since the previous reading
    public List<ProcessLoad> TopProcesses = new List<ProcessLoad>();
}

public struct ProcessLoad
{
    public string Name;
    public float Cpu;       // % of one core (ps: the system averages it over ~1 min)
    public float RssMB;
}

public static class MacStats
{
    // What could not be read (shown at the end of the report).
    public static readonly List<string> Problems = new List<string>();

    const float MB = 1024f * 1024f;
    static int sequence;

    // The previous reading - for "since the previous reading".
    static int[] lastTicks;
    static long lastSwapIns = -1, lastSwapOuts = -1, lastPageIns = -1, lastPageOuts = -1;
    static TimeSpan lastCpuTime;
    static DateTime lastCpuWall;
    static bool hasCpuTime;

    public static bool Supported
    {
        get
        {
#if MAC_STATS
            return true;
#else
            return false;
#endif
        }
    }

    // Before a new recording: forget the previous one.
    public static void Reset()
    {
        lastTicks = null;
        lastSwapIns = lastSwapOuts = lastPageIns = lastPageOuts = -1;
        hasCpuTime = false;
        lock (Problems) Problems.Clear();
    }

    // ---------------------------------------------------------------
    // One reading. Called by PerfRecorder on its background thread
    // (every ~4 s) - never on the game's main thread.
    // ---------------------------------------------------------------
    public static MacSnapshot Sample(int ownPid)
    {
        var s = new MacSnapshot { Sequence = ++sequence };
#if MAC_STATS
        Try("cores", () => ReadCores(s));
        Try("unity cpu", () => ReadUnityCpu(s));
        Try("sysctl", () => ReadSysctlMemory(s));
        Try("vm_stat", () => ReadVmStat(s));
        Try("ioreg", () => ReadGpu(s));
        Try("ps", () => ReadProcesses(s, ownPid));
#endif
        return s;
    }

    // ---------------------------------------------------------------
    // Heat, power, Rosetta - cheap, called by PerfRecorder directly.
    // ---------------------------------------------------------------
    public static string ThermalState()
    {
#if MAC_STATS
        try
        {
            IntPtr info = NSProcessInfo();
            if (info != IntPtr.Zero)
            {
                long state = MsgSendLong(info, sel_registerName("thermalState"));
                switch (state)
                {
                    case 0: return "Nominal";
                    case 1: return "Fair";
                    case 2: return "Serious";
                    case 3: return "Critical";
                }
                return "state" + state;
            }
        }
        catch (Exception e) { Problem("thermal: " + e.Message); }
#endif
        return "n/a";
    }

    public static string LowPowerMode()
    {
#if MAC_STATS
        try
        {
            IntPtr info = NSProcessInfo();
            if (info != IntPtr.Zero)
            {
                IntPtr selector = sel_registerName("isLowPowerModeEnabled");
                bool responds = (MsgSendLongPtr(info, sel_registerName("respondsToSelector:"), selector) & 0xFF) != 0;
                if (responds)
                    return (MsgSendLong(info, selector) & 0xFF) != 0 ? "ON (slower!)" : "off";
            }
        }
        catch (Exception e) { Problem("low power: " + e.Message); }
#endif
        return "n/a";
    }

    public static string PowerSource()
    {
#if MAC_STATS
        try
        {
            string text = Run("/usr/bin/pmset", "-g batt");
            if (!string.IsNullOrEmpty(text))
            {
                Match source = Regex.Match(text, "'(.+?)'");
                Match percent = Regex.Match(text, @"(\d+)%");
                return (source.Success ? source.Groups[1].Value : "?") +
                       (percent.Success ? ", battery " + percent.Groups[1].Value + "%" : "");
            }
        }
        catch (Exception e) { Problem("pmset: " + e.Message); }
#endif
        return "n/a";
    }

    public static string Architecture()
    {
#if MAC_STATS
        try
        {
            return SysctlInt("sysctl.proc_translated") == 1
                ? "UNDER ROSETTA (Intel code on Apple silicon - slow!)"
                : "native (Apple silicon)";
        }
        catch (Exception e) { Problem("rosetta: " + e.Message); }
#endif
        return "n/a";
    }

    public static float TotalRamGB()
    {
#if MAC_STATS
        try
        {
            long bytes = SysctlLong("hw.memsize");
            if (bytes > 0)
                return bytes / (1024f * 1024f * 1024f);
        }
        catch (Exception e) { Problem("memsize: " + e.Message); }
#endif
        return -1f;
    }

    static void Try(string what, Action action)
    {
        try { action(); }
        catch (Exception e) { Problem(what + ": " + e.GetType().Name + " - " + e.Message); }
    }

    static void Problem(string text)
    {
        lock (Problems)
        {
            if (Problems.Count < 30 && !Problems.Contains(text))
                Problems.Add(text);
        }
    }

#if MAC_STATS
    // ---------------------------------------------------------------
    // macOS system calls (read-only).
    // ---------------------------------------------------------------
    const string LibSystem = "/usr/lib/libSystem.dylib";
    const string LibObjC = "/usr/lib/libobjc.dylib";
    const int ProcessorCpuLoadInfo = 2;     // PROCESSOR_CPU_LOAD_INFO
    const int CpuStates = 4;                // user, system, idle, nice

    [DllImport(LibSystem)] static extern uint mach_host_self();
    [DllImport(LibSystem)] static extern int host_processor_info(uint host, int flavor, out uint processorCount, out IntPtr processorInfo, out uint processorInfoCount);
    [DllImport(LibSystem)] static extern int vm_deallocate(uint targetTask, UIntPtr address, UIntPtr size);
    [DllImport(LibSystem)] static extern IntPtr dlopen(string path, int mode);
    [DllImport(LibSystem)] static extern IntPtr dlsym(IntPtr handle, string symbol);
    [DllImport(LibSystem)] static extern int sysctlbyname(string name, IntPtr oldp, ref UIntPtr oldlenp, IntPtr newp, UIntPtr newlen);

    [DllImport(LibObjC)] static extern IntPtr objc_getClass(string name);
    [DllImport(LibObjC)] static extern IntPtr sel_registerName(string name);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] static extern IntPtr MsgSendPtr(IntPtr receiver, IntPtr selector);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] static extern long MsgSendLong(IntPtr receiver, IntPtr selector);
    [DllImport(LibObjC, EntryPoint = "objc_msgSend")] static extern long MsgSendLongPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

    static uint host;
    static uint taskSelf;
    static bool machReady;
    static IntPtr processInfo;
    static bool processInfoTried;

    // Every core: ticks busy / idle since boot; the difference between two
    // readings = how busy the core was in between.
    static void ReadCores(MacSnapshot s)
    {
        if (!machReady)
        {
            machReady = true;
            host = mach_host_self();
            IntPtr lib = dlopen(LibSystem, 2);                                  // RTLD_NOW
            IntPtr symbol = lib != IntPtr.Zero ? dlsym(lib, "mach_task_self_") : IntPtr.Zero;
            if (symbol != IntPtr.Zero)
                taskSelf = (uint)Marshal.ReadInt32(symbol);
            else
                Problem("cores: mach_task_self_ not found - ~128 bytes per reading are not freed");
        }

        int result = host_processor_info(host, ProcessorCpuLoadInfo, out uint count, out IntPtr info, out uint infoCount);
        if (result != 0 || info == IntPtr.Zero || count == 0)
        {
            Problem("cores: host_processor_info returned " + result);
            return;
        }

        int n = (int)count * CpuStates;
        var ticks = new int[n];
        Marshal.Copy(info, ticks, 0, n);
        if (taskSelf != 0)
            vm_deallocate(taskSelf, new UIntPtr((ulong)info.ToInt64()), new UIntPtr((ulong)infoCount * sizeof(int)));

        if (lastTicks != null && lastTicks.Length == n)
        {
            s.CorePercent = new float[count];
            double busyAll = 0, totalAll = 0;
            for (int c = 0; c < count; c++)
            {
                double user = TickDelta(ticks, c * CpuStates + 0);
                double system = TickDelta(ticks, c * CpuStates + 1);
                double idle = TickDelta(ticks, c * CpuStates + 2);
                double nice = TickDelta(ticks, c * CpuStates + 3);
                double busy = user + system + nice;
                double total = busy + idle;
                s.CorePercent[c] = total > 0 ? (float)(100.0 * busy / total) : 0f;
                busyAll += busy;
                totalAll += total;
            }
            s.CpuTotalPercent = totalAll > 0 ? (float)(100.0 * busyAll / totalAll) : 0f;
        }
        lastTicks = ticks;
    }

    static double TickDelta(int[] ticks, int i)
    {
        return unchecked((uint)(ticks[i] - lastTicks[i]));     // the counters are 32-bit and may wrap
    }

    // Unity's CPU: its processor time between two readings (% of one core).
    static void ReadUnityCpu(MacSnapshot s)
    {
        using (Process me = Process.GetCurrentProcess())
        {
            TimeSpan cpu = me.TotalProcessorTime;
            DateTime now = DateTime.UtcNow;
            if (hasCpuTime)
            {
                double wall = (now - lastCpuWall).TotalSeconds;
                if (wall > 0.1)
                    s.UnityCpuPercent = (float)(100.0 * (cpu - lastCpuTime).TotalSeconds / wall);
            }
            lastCpuTime = cpu;
            lastCpuWall = now;
            hasCpuTime = true;
        }
    }

    // Memory pressure (what Activity Monitor draws green / yellow / red) and swap.
    static void ReadSysctlMemory(MacSnapshot s)
    {
        int level = SysctlInt("kern.memorystatus_level");
        if (level >= 0)
            s.FreePercent = level;

        byte[] swap = SysctlBytes("vm.swapusage", 32);         // xsw_usage: total, avail, used (uint64), ...
        if (swap != null)
            s.SwapUsedMB = BitConverter.ToUInt64(swap, 16) / MB;
    }

    static readonly Regex VmLine = new Regex(@"^(.+?):\s+(\d+)\.?\s*$", RegexOptions.Multiline);
    static readonly Regex VmPage = new Regex(@"page size of (\d+) bytes");

    // vm_stat: where the RAM went, and how much moved to / from swap.
    static void ReadVmStat(MacSnapshot s)
    {
        string text = Run("/usr/bin/vm_stat", "");
        if (string.IsNullOrEmpty(text))
        {
            Problem("vm_stat: no output");
            return;
        }

        double page = 16384;
        Match pageMatch = VmPage.Match(text);
        if (pageMatch.Success)
            page = double.Parse(pageMatch.Groups[1].Value, CultureInfo.InvariantCulture);

        var v = new Dictionary<string, long>();
        foreach (Match m in VmLine.Matches(text))
            v[m.Groups[1].Value.Trim().Trim('"')] = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);

        s.WiredMB = PagesMB(v, "Pages wired down", page);
        s.CompressedMB = PagesMB(v, "Pages occupied by compressor", page);
        s.FilesMB = PagesMB(v, "File-backed pages", page);
        s.FreeMB = PagesMB(v, "Pages free", page);
        float anonymous = PagesMB(v, "Anonymous pages", page);
        float purgeable = PagesMB(v, "Pages purgeable", page);
        if (anonymous >= 0)
            s.AppMB = anonymous - Math.Max(0f, purgeable);
        if (s.AppMB >= 0 && s.WiredMB >= 0 && s.CompressedMB >= 0)
            s.UsedMB = s.AppMB + s.WiredMB + s.CompressedMB;    // ~ "Memory Used" in Activity Monitor

        s.SwapInMB = Change(v, "Swapins", ref lastSwapIns, page);
        s.SwapOutMB = Change(v, "Swapouts", ref lastSwapOuts, page);
        s.PageInMB = Change(v, "Pageins", ref lastPageIns, page);
        s.PageOutMB = Change(v, "Pageouts", ref lastPageOuts, page);
    }

    static float PagesMB(Dictionary<string, long> v, string key, double page)
    {
        return v.TryGetValue(key, out long pages) ? (float)(pages * page / MB) : -1f;
    }

    static float Change(Dictionary<string, long> v, string key, ref long last, double page)
    {
        if (!v.TryGetValue(key, out long now))
            return -1f;
        float result = last >= 0 ? (float)(Math.Max(0, now - last) * page / MB) : -1f;
        last = now;
        return result;
    }

    // GPU: the driver's own statistics (no password needed).
    static void ReadGpu(MacSnapshot s)
    {
        string text = Run("/usr/sbin/ioreg", "-r -d 1 -w 0 -c IOAccelerator");
        if (string.IsNullOrEmpty(text))
        {
            Problem("ioreg: no output");
            return;
        }
        s.GpuPercent = Number(text, "Device Utilization %");
        s.GpuRendererPercent = Number(text, "Renderer Utilization %");
        s.GpuTilerPercent = Number(text, "Tiler Utilization %");
        float memory = Number(text, "In use system memory");
        if (memory >= 0)
            s.GpuMemoryMB = memory / MB;
        if (s.GpuPercent < 0)
            Problem("ioreg: no 'Device Utilization %' in the output");
    }

    static float Number(string text, string key)
    {
        Match m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"=(\\d+)");
        return m.Success ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1f;
    }

    static readonly Regex PsLine = new Regex(@"^\s*(\d+)\s+([\d.]+)\s+(\d+)\s+(.+?)\s*$");

    // Processes sorted by CPU: the top 10 and Unity itself.
    static void ReadProcesses(MacSnapshot s, int ownPid)
    {
        string text = Run("/bin/ps", "-Ao pid=,pcpu=,rss=,comm= -r");
        if (string.IsNullOrEmpty(text))
        {
            Problem("ps: no output");
            return;
        }

        foreach (string line in text.Split('\n'))
        {
            Match m = PsLine.Match(line);
            if (!m.Success)
                continue;

            int pid = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            float cpu = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            float rss = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) / 1024f;
            string name = m.Groups[4].Value;
            int slash = name.LastIndexOf('/');
            if (slash >= 0)
                name = name.Substring(slash + 1);

            if (pid == ownPid)
            {
                s.UnityRssMB = rss;
                if (s.UnityCpuPercent < 0)
                    s.UnityCpuPercent = cpu;
            }
            if (s.TopProcesses.Count < 10)
                s.TopProcesses.Add(new ProcessLoad { Name = name, Cpu = cpu, RssMB = rss });
        }
    }

    // Runs a system tool and returns what it printed (dot as the decimal point).
    static string Run(string file, string arguments)
    {
        var info = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        info.EnvironmentVariables["LC_ALL"] = "C";

        using (Process process = Process.Start(info))
        {
            if (process == null)
                return null;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(3000);
            return output;
        }
    }

    static byte[] SysctlBytes(string name, int size)
    {
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            var length = new UIntPtr((uint)size);
            if (sysctlbyname(name, buffer, ref length, IntPtr.Zero, UIntPtr.Zero) != 0)
                return null;
            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, Math.Min((int)length.ToUInt32(), size));
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    static int SysctlInt(string name)
    {
        byte[] bytes = SysctlBytes(name, 4);
        return bytes != null ? BitConverter.ToInt32(bytes, 0) : -1;
    }

    static long SysctlLong(string name)
    {
        byte[] bytes = SysctlBytes(name, 8);
        return bytes != null ? BitConverter.ToInt64(bytes, 0) : -1;
    }

    static IntPtr NSProcessInfo()
    {
        if (!processInfoTried)
        {
            processInfoTried = true;
            IntPtr type = objc_getClass("NSProcessInfo");
            if (type != IntPtr.Zero)
                processInfo = MsgSendPtr(type, sel_registerName("processInfo"));
        }
        return processInfo;
    }
#endif
}
