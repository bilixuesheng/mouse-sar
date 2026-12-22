using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>Gives memory back that was only needed for a while: a program that rests in the tray would keep it for good.</summary>
internal static class Memory
{
    private static int _soon;

    /// <summary>Call when something large has ended. Takes a moment, on a thread of its own.</summary>
    public static async void GiveBack()
    {
        if (Interlocked.Exchange(ref _soon, 1) == 1) return;
        await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false); // what has ended is still being taken apart
        Volatile.Write(ref _soon, 0);
        // What Windows holds for a .NET object goes only once that has been finalized, and may hold others: so twice.
        for (var i = 0; i < 2; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        // The native heaps keep freed memory ready too.
        var all = new HeapOptimize { Version = 1 };
        HeapSetInformation(0, 3 /* HeapOptimizeResources */, ref all, (nuint)Marshal.SizeOf<HeapOptimize>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HeapOptimize { public uint Version, Flags; }

    [DllImport("kernel32.dll")]
    private static extern bool HeapSetInformation(nint heap, int what, ref HeapOptimize information, nuint length);
}
