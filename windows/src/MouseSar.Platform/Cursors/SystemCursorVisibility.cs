using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// Hides and shows the system cursor in every program at once, with the Magnification API (ShowCursor only reaches the
/// calling program's own windows). That API belongs to the thread that initialized it, so one thread does all of it.
/// </summary>
internal sealed class SystemCursorVisibility
{
    private readonly BlockingCollection<Request> _requests = [];

    public SystemCursorVisibility()
    {
        new Thread(Run) { IsBackground = true, Name = "Mouse SAR system cursor", Priority = ThreadPriority.Highest }.Start();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Set(true);
    }

    /// <summary>Takes effect before this returns; false where Windows does not allow it.</summary>
    public bool Set(bool visible)
    {
        var request = new Request(visible);
        _requests.Add(request);
        return request.Done.Wait(50) && request.Worked;
    }

    private void Run()
    {
        var ready = false;
        try { ready = MagInitialize(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        foreach (var request in _requests.GetConsumingEnumerable())
        {
            request.Worked = ready && MagShowSystemCursor(request.Visible);
            request.Done.Set();
        }
    }

    private sealed class Request(bool visible)
    {
        public bool Visible => visible;
        public ManualResetEventSlim Done { get; } = new();
        public bool Worked { get; set; }
    }

    [DllImport("magnification.dll")]
    private static extern bool MagInitialize();

    [DllImport("magnification.dll")]
    private static extern bool MagShowSystemCursor(bool show);
}
