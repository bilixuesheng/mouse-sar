using System.Runtime.InteropServices;
using System.Text;

namespace MouseSar.Platform.Windowing;

/// <summary>The Win32 window calls that 单独控制窗口 needs.</summary>
internal static class WindowNative
{
    public const uint GwHwndNext = 2, GwHwndPrev = 3, GwOwner = 4, GwChild = 5;
    public const int GwlStyle = -16, GwlExStyle = -20;
    public const uint GaRoot = 2, GaRootOwner = 3;
    public const long WsCaption = 0x00C00000, WsPopup = 0x80000000, WsDisabled = 0x08000000;
    public const long WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExAppWindow = 0x40000, WsExTopmost = 0x8, WsExNoActivate = 0x08000000;
    public const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpAsyncWindowPos = 0x4000;
    public static readonly nint HwndTopmost = -1;
    private const int DwmwaExtendedFrameBounds = 9, DwmwaCloaked = 14;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
        public readonly bool Overlaps(RECT other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public uint length, flags, showCmd;
        public POINT ptMinPosition, ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public uint cbSize, flags;
        public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    /// <summary>The visible frame, without the invisible borders Windows keeps around it for resizing.</summary>
    public static RECT Frame(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out RECT frame, Marshal.SizeOf<RECT>()) == 0 && frame.Width > 0) return frame;
        GetWindowRect(hwnd, out frame);
        return frame;
    }

    /// <summary>Whether it is "visible" but shown nowhere: on another virtual desktop, or a suspended store app.</summary>
    public static bool Cloaked(nint hwnd) => Cloak(hwnd) != 0;

    /// <summary>Who keeps it from being shown (DWM_CLOAKED_…): 2 is Windows' own shell, which does it for both of those.</summary>
    public static int Cloak(nint hwnd) => DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 ? cloaked : 0;

    public static string Title(nint hwnd)
    {
        var text = new char[512];
        return new string(text, 0, GetWindowTextW(hwnd, text, text.Length));
    }

    public static string ClassName(nint hwnd)
    {
        var text = new char[256];
        return new string(text, 0, GetClassNameW(hwnd, text, text.Length));
    }

    public static uint ProcessId(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var id);
        return id;
    }

    public static uint ThreadId(nint hwnd) => GetWindowThreadProcessId(hwnd, out _);

    /// <summary>All top-level windows, front to back.</summary>
    public static List<nint> TopLevel()
    {
        var windows = new List<nint>();
        EnumWindows((hwnd, _) =>
        {
            windows.Add(hwnd);
            return true;
        }, 0);
        return windows;
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint data);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, [Out] char[] text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, [Out] char[] text, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(POINT point);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(nint hwnd, ref POINT point);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] public static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT at);
    [DllImport("user32.dll")] public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll")] public static extern nint GetClassLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] public static extern bool GetKeyboardState([Out] byte[] state);
    [DllImport("user32.dll")] public static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(nint hwnd);
}
