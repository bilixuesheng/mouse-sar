using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>What a process takes at a moment. Memory in MB, processor time in millions of cycles.</summary>
internal readonly record struct Usage(double Private, double InRam, double Cycles, int Threads, int Handles, TimeSpan Cpu)
{
    public static Usage Of(Process process)
    {
        process.Refresh();
        var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        GetProcessMemoryInfo(process.Handle, ref counters, counters.Size);
        QueryProcessCycleTime(process.Handle, out var cycles);
        const double mb = 1024 * 1024;
        return new Usage(counters.PrivateUsage / mb, counters.PrivateWorkingSetSize / mb, cycles / 1e6, process.Threads.Count, process.HandleCount, process.TotalProcessorTime);
    }

    /// <summary>What the committed private memory is made of: the largest allocations, and how much is in small ones.</summary>
    public static string Largest(Process process, int count)
    {
        var (sizes, at) = (new Dictionary<nint, long>(), (nint)0);
        while (VirtualQueryEx(process.Handle, at, out var info, (nuint)Marshal.SizeOf<Region>()) != 0)
        {
            if (info is { State: 0x1000 /* MEM_COMMIT */, Type: 0x20000 /* MEM_PRIVATE */ })
                sizes[info.AllocationBase] = sizes.GetValueOrDefault(info.AllocationBase) + (long)info.RegionSize;
            at = info.BaseAddress + (nint)info.RegionSize;
        }
        var ordered = sizes.Values.OrderDescending().ToList();
        return $"{string.Join(", ", ordered.Take(count).Select(s => $"{s / 1048576.0:0.0}"))}; {ordered.Count - count} more: {ordered.Skip(count).Sum() / 1048576.0:0.0}";
    }

    // PROCESS_MEMORY_COUNTERS_EX2. The private working set is what the Task Manager shows.
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage;
        public nuint PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
    private static extern bool GetProcessMemoryInfo(nint process, ref Counters counters, uint size);

    [DllImport("kernel32.dll")]
    private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQueryEx(nint process, nint address, out Region region, nuint length);
}
