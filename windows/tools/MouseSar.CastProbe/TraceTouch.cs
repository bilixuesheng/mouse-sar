using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Input;

internal static class TraceTouch
{
    public static void Run()
    {
        var arrow = SystemCursor.Standard.First(c => c.Value == CursorStyle.Arrow).Key;
        using var touch = new TouchInjector();
        var clock = Stopwatch.StartNew();
        var lines = new ConcurrentQueue<(double At, string What)>();
        var on = false;
        void Say(string what) { if (Volatile.Read(ref on)) lines.Enqueue((clock.Elapsed.TotalMilliseconds, what)); }
        SystemCursorLook.Trace = Say;
        var look = new SystemCursorLook();
        Thread.Sleep(1500);
        new Thread(() =>
        {
            var last = "";
            while (true)
            {
                var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
                GetCursorInfo(ref info);
                var now = $"flags {info.flags} handle {info.hCursor:X} {Shape(info.hCursor)}; arrow {Shape(arrow)}";
                if (now != last) Say("screen: " + (last = now));
                Thread.Sleep(0);
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
        for (var round = 0; round < 5; round++)
        {
            mouse_event(0x8001, 20000, 20000, 0, 0); Thread.Sleep(1500);
            Volatile.Write(ref on, true);
            Say("finger down"); touch.Inject([new TouchPoint(0, TouchPhase.Down, 600, 400)]); Thread.Sleep(80);
            touch.Inject([new TouchPoint(0, TouchPhase.Up, 600, 400)]); Say("finger up"); Thread.Sleep(round % 2 == 0 ? 1400 : 300);
            Say("NUDGE"); mouse_event(1, -12, 0, 0, 0); Say("nudged"); Thread.Sleep(600);
            Volatile.Write(ref on, false);
            var start = lines.Last(l => l.What == "NUDGE").At;
            Console.WriteLine($"=== round {round}");
            var said = "";
            foreach (var (at, what) in lines.OrderBy(l => l.At))
            {
                if (what == said) continue; // the look's thread says the same again and again
                Console.WriteLine($"TRACE {at - start,8:0.0} {said = what}");
            }
            lines.Clear();
        }
        look.Dispose();
    }

    private static string Shape(nint cursor)
    {
        if (!GetIconInfo(cursor, out var icon)) return "?";
        GetObjectW(icon.hbmColor != 0 ? icon.hbmColor : icon.hbmMask, Marshal.SizeOf<BITMAP>(), out var bitmap);
        if (icon.hbmColor != 0) DeleteObject(icon.hbmColor);
        DeleteObject(icon.hbmMask);
        return $"{bitmap.bmWidth}x{bitmap.bmHeight}";
    }

    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize, flags; public nint hCursor; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public int fIcon, xHotspot, yHotspot; public nint hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint handle, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
}
