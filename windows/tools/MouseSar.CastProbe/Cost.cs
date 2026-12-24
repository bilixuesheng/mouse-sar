using System.Runtime.InteropServices;

/// <summary>What this process has used from the start of the measurement on: processor time, and memory for .NET to clean up.</summary>
internal readonly struct Cost
{
    private readonly ulong _cycles;
    private readonly long _allocated;
    private readonly TimeSpan _paused;
    private readonly long _at;

    private Cost(ulong cycles, long allocated, TimeSpan paused, long at) => (_cycles, _allocated, _paused, _at) = (cycles, allocated, paused, at);

    public static Cost Start()
    {
        QueryProcessCycleTime(GetCurrentProcess(), out var cycles);
        return new Cost(cycles, GC.GetTotalAllocatedBytes(), GC.GetTotalPauseDuration(), System.Diagnostics.Stopwatch.GetTimestamp());
    }

    public string SoFar()
    {
        var now = Start();
        var seconds = System.Diagnostics.Stopwatch.GetElapsedTime(_at, now._at).TotalSeconds;
        return $"{(now._cycles - _cycles) / 1e6 / seconds:0} Mcycles/s, {(now._allocated - _allocated) / 1048576.0 / seconds:0.0} MB/s to clean up"
            + $" (stopped for that {(now._paused - _paused).TotalMilliseconds / seconds:0.0} ms/s)";
    }

    [DllImport("kernel32.dll")] private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
}
