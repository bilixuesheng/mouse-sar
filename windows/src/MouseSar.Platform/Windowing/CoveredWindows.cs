using System.Runtime.InteropServices;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// What browsers and other programs built on Chromium (Electron, WebView2), and Firefox, need to be of use while another
/// window covers them (ADR 0003). Two exceptions of their own are used for it:
/// <list type="bullet">
/// <item>They stop drawing once they are completely covered, but not while the taskbar shows its live thumbnails. A cast
/// or previewed window is one: this says so, with a window of the class that they look out for.</item>
/// <item>They throw a turn of the wheel away when another program's window is on top at that point, unless it is the
/// window that touchpad drivers put under the pointer. One of that class, a single invisible pixel, is put there.</item>
/// </list>
/// </summary>
internal static class CoveredWindows
{
    private const string ThumbnailClass = "TaskListThumbnailWnd", TouchpadClass = "SynTrackCursorWindowClass";
    private const uint EventObjectShow = 0x8002, EventObjectHide = 0x8003;
    private const uint WsExLayered = 0x80000;
    private const uint WmTimer = 0x113;
    private const int SwHide = 0;

    /// <summary>How long after the wheel the pixel stays: the program may be slow to get to the message.</summary>
    private const int MarkerTime = 1000;

    private static readonly Lazy<(nint Thumbnail, nint Marker)> Windows = new(Open);
    private static int _drawing;
    private static long _markedAt;

    /// <summary>Covered windows go on drawing until this is disposed.</summary>
    public static IDisposable KeepDrawing()
    {
        Interlocked.Increment(ref _drawing);
        NotifyWinEvent(EventObjectShow, Windows.Value.Thumbnail, 0, 0);
        return new Drawing();
    }

    private sealed class Drawing : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0 && Interlocked.Decrement(ref _drawing) == 0)
                NotifyWinEvent(EventObjectHide, Windows.Value.Thumbnail, 0, 0);
        }
    }

    /// <summary>Call before the wheel is turned over this point of a window.</summary>
    public static void LetWheelThrough(nint top, int x, int y)
    {
        if (GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GaRoot) == top) return;
        Volatile.Write(ref _markedAt, Environment.TickCount64);
        SetWindowPos(Windows.Value.Marker, HwndTopmost, x, y, 1, 1, SwpNoActivate | SwpShowWindow);
    }

    private static (nint, nint) Open()
    {
        var opened = new TaskCompletionSource<(nint, nint)>();
        new Thread(() =>
        {
            var instance = GetModuleHandleW(null);
            foreach (var name in new[] { ThumbnailClass, TouchpadClass })
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                    hInstance = instance, lpszClassName = name,
                };
                RegisterClassExW(ref wc);
            }
            const uint quiet = (uint)(WsExToolWindow | WsExNoActivate);
            var thumbnail = CreateWindowExW(quiet, ThumbnailClass, "", unchecked((uint)WsPopup), 0, 0, 0, 0, 0, 0, instance, 0); // never shown
            var marker = CreateWindowExW(quiet | WsExLayered | (uint)WsExTopmost, TouchpadClass, "", unchecked((uint)WsPopup), 0, 0, 1, 1, 0, 0, instance, 0);
            SetLayeredWindowAttributes(marker, 0, 1 /* of 255; with 0 it would not count as being there */, 2 /* LWA_ALPHA */);
            SetTimer(thumbnail, 1, 500, 0);
            opened.SetResult((thumbnail, marker));
            while (GetMessageW(out var message, 0, 0, 0) > 0)
            {
                if (message.message != WmTimer)
                {
                    DispatchMessageW(ref message);
                    continue;
                }
                // Browsers that started since then have not heard, and to the others a real thumbnail's end was the end of this too.
                if (Volatile.Read(ref _drawing) > 0) NotifyWinEvent(EventObjectShow, thumbnail, 0, 0);
                if (IsWindowVisible(marker) && Environment.TickCount64 - Volatile.Read(ref _markedAt) > MarkerTime) ShowWindow(marker, SwHide);
            }
        }) { IsBackground = true, Name = "Mouse SAR covered windows" }.Start();
        return opened.Task.Result;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam, lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern nint SetTimer(nint hwnd, nint id, uint ms, nint callback);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern void NotifyWinEvent(uint id, nint hwnd, int objectId, int childId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false)] private static extern nint GetProcAddress(nint module, string name);
}
