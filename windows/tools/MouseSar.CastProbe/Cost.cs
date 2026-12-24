using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>What this process has used from the start of the measurement on: processor time (and which threads took it), and memory for .NET to clean up.</summary>
internal sealed class Cost
{
    private readonly long _at = Stopwatch.GetTimestamp();
    private readonly long _allocated = GC.GetTotalAllocatedBytes();
    private readonly TimeSpan _paused = GC.GetTotalPauseDuration();
    private readonly Dictionary<int, (string Name, double Cycles)> _threads = Threads();
    private readonly double _cycles = Cycles();

    public string SoFar()
    {
        var seconds = Stopwatch.GetElapsedTime(_at).TotalSeconds;
        var cycles = Cycles() - _cycles;
        var threads = Threads().Select(t => (t.Value.Name, Cycles: (t.Value.Cycles - _threads.GetValueOrDefault(t.Key).Cycles) / seconds))
            .GroupBy(t => t.Name).Select(g => (Name: g.Key, Cycles: g.Sum(t => t.Cycles))).OrderByDescending(t => t.Cycles).Take(6);
        return $"{cycles / seconds:0} Mcycles/s ({string.Join(", ", threads.Select(t => $"{t.Name} {t.Cycles:0}"))}); "
            + $"{(GC.GetTotalAllocatedBytes() - _allocated) / 1048576.0 / seconds:0.0} MB/s to clean up, stopped for that {(GC.GetTotalPauseDuration() - _paused).TotalMilliseconds / seconds:0.0} ms/s";
    }

    private static double Cycles()
    {
        QueryProcessCycleTime(GetCurrentProcess(), out var cycles);
        return cycles / 1e6;
    }

    private static Dictionary<int, (string Name, double Cycles)> Threads()
    {
        var all = new Dictionary<int, (string, double)>();
        using var self = Process.GetCurrentProcess();
        foreach (ProcessThread thread in self.Threads)
        {
            var handle = OpenThread(0x0800 /* THREAD_QUERY_LIMITED_INFORMATION */, false, thread.Id);
            if (handle == 0) continue;
            QueryThreadCycleTime(handle, out var cycles);
            var name = "";
            if (GetThreadDescription(handle, out var text) >= 0)
            {
                name = Marshal.PtrToStringUni(text) ?? "";
                LocalFree(text);
            }
            CloseHandle(handle);
            all[thread.Id] = (name.Length > 0 ? name.Replace("Mouse SAR ", "") : "unnamed", cycles / 1e6);
        }
        return all;
    }

    [DllImport("kernel32.dll")] private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);
    [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern nint OpenThread(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern int GetThreadDescription(nint thread, out nint text);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
