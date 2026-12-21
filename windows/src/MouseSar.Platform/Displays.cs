using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;

namespace MouseSar.Platform;

/// <summary>A display as Windows sees it: its 投屏 description plus its handle and place on the virtual desktop (pixels).</summary>
public sealed record Monitor(DisplayInfo Info, nint Handle, int Left, int Top, int Width, int Height);

/// <summary>The 电脑端's displays, numbered from the primary one, then left to right, top to bottom.</summary>
public static class Displays
{
    private const uint MonitorInfoPrimary = 1;

    public static IReadOnlyList<Monitor> Enumerate()
    {
        var found = new List<(nint Handle, RECT Rect, bool Primary)>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(monitor, ref info)) found.Add((monitor, info.rcMonitor, (info.dwFlags & MonitorInfoPrimary) != 0));
            return true;
        }, 0);
        return found
            .OrderByDescending(m => m.Primary).ThenBy(m => m.Rect.Left).ThenBy(m => m.Rect.Top)
            .Select((m, i) =>
            {
                var (width, height) = (m.Rect.Right - m.Rect.Left, m.Rect.Bottom - m.Rect.Top);
                var name = $"显示器 {i + 1}{(m.Primary ? "（主）" : "")}";
                return new Monitor(new DisplayInfo(i, name, width, height, m.Primary), m.Handle, m.Rect.Left, m.Rect.Top, width, height);
            })
            .ToList();
    }

    private delegate bool MonitorEnumProc(nint monitor, nint hdc, nint rect, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
}
