using System.Runtime.InteropServices;

namespace MouseSar.Platform.Cast;

/// <summary>
/// Waits of a few milliseconds that last a few milliseconds. By default Windows rounds them up to its clock tick of
/// 15.6 ms, about a whole picture at 60 fps, and that shows as jerks.
/// </summary>
internal static class PreciseTiming
{
    private static bool _askedForPriority;

    /// <summary>Until disposed.</summary>
    public static IDisposable Hold()
    {
        if (!_askedForPriority)
        {
            _askedForPriority = true;
            // Windows 11 takes the finer clock (and processor speed) away from apps nobody sees, and this one is usually
            // in the tray. Older versions do not know the setting, nor do they do that.
            var state = new PowerThrottling { Version = 1, ControlMask = ExecutionSpeed | IgnoreTimerResolution, StateMask = 0 };
            if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottling>()))
            {
                state.ControlMask = ExecutionSpeed; // Windows 10
                SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottling>());
            }
        }
        timeBeginPeriod(1);
        return new Held();
    }

    private sealed class Held : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) timeEndPeriod(1);
        }
    }

    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 1, IgnoreTimerResolution = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(nint process, int kind, ref PowerThrottling information, int size);
}
