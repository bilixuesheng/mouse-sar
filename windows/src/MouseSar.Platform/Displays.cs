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

    /// <summary>How many pictures per second a display shows; 0 when it does not say.</summary>
    public static int RefreshRate(nint monitor)
    {
        var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
        var mode = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        return GetMonitorInfoExW(monitor, ref info) && EnumDisplaySettingsW(info.szDevice, -1 /* ENUM_CURRENT_SETTINGS */, ref mode)
            && mode.dmDisplayFrequency > 1 // 0 and 1 stand for "the usual rate"
                ? (int)mode.dmDisplayFrequency
                : 0;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoExW(nint monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE settings);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
}
