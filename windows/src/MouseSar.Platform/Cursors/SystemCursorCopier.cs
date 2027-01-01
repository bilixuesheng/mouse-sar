using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// Copies what the system cursor looks like, for a 手机端 that draws it itself. Windows draws it twice, once on black and
/// once on white: what differs is transparent, whichever of the many kinds of cursor it is. Where one inverts what is
/// below it (the text cursor), it becomes black with a white rim, to be seen on anything.
/// </summary>
public sealed class SystemCursorCopier
{
    /// <summary>How long to trust that one handle stands for the same picture: programs may give one back and get it again for another.</summary>
    private static readonly TimeSpan Trusted = TimeSpan.FromMilliseconds(500);

    /// <summary>Different looks to remember; more only cost sending one again.</summary>
    private const int Remembered = 128;

    private const uint Black = 0xFF000000, Rim = 0xE6FFFFFF;

    private readonly Lock _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, SystemCursorPicture> _known = [];
    private readonly Dictionary<int, SystemCursorPicture?> _steps = [];
    private (nint Handle, int Percent) _of;
    private (int Steps, double Seconds) _animation;
    private TimeSpan _copiedAt;

    /// <summary>鼠标换装, while it is on.</summary>
    public SystemCursorLook? Look { get; set; }

    /// <summary>The one on the screen now, the same object as long as it looks the same; null when there is none to see.</summary>
    public SystemCursorPicture? Current()
    {
        var info = new SystemCursor.CURSORINFO { cbSize = (uint)Marshal.SizeOf<SystemCursor.CURSORINFO>() };
        // Showing, and not put away because somebody touches the screen.
        if (!SystemCursor.GetCursorInfo(ref info) || info.flags != SystemCursor.CursorShowing || info.hCursor == 0) return null;
        if (Look?.Picture(info.hCursor) is { } look) return look;
        lock (_lock)
        {
            var now = _clock.Elapsed;
            var of = (info.hCursor, Percent(info));
            if (of != _of || (_animation.Steps <= 1 && now - _copiedAt > Trusted))
            {
                _steps.Clear();
                (_of, _animation, _copiedAt) = (of, Animation(info.hCursor), now);
            }
            var step = _animation.Steps > 1 ? (int)(now.TotalSeconds / _animation.Seconds % _animation.Steps) : 0;
            if (!_steps.TryGetValue(step, out var picture)) _steps[step] = picture = Copy(info.hCursor, step, of.Item2);
            return picture;
        }
    }

    /// <summary>Copies one picture of a cursor; null when nothing of it can be seen.</summary>
    /// <param name="step">Which one of an animated cursor.</param>
    public SystemCursorPicture? Copy(nint cursor, int step = 0, int percent = 100)
    {
        if (Pixels(cursor, step) is not { } copy || !copy.Argb.Any(p => p >> 24 != 0)) return null;
        var (argb, width, height, hotX, hotY) = copy;
        lock (_lock)
        {
            var look = $"{width} {height} {hotX} {hotY} {percent} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(argb.AsSpan())))}";
            if (_known.TryGetValue(look, out var known)) return known;
            if (_known.Count == Remembered) _known.Clear();
            return _known[look] = new SystemCursorPicture(argb, width, height, hotX, hotY, percent);
        }
    }

    /// <summary>The pixels of a cursor, ARGB, the colour not multiplied with the alpha.</summary>
    public static (uint[] Argb, int Width, int Height, int HotX, int HotY)? Pixels(nint cursor, int step = 0)
    {
        if (!GetIconInfo(cursor, out var icon)) return null; // gone in the meantime
        var colored = icon.hbmColor != 0;
        var got = GetObjectW(colored ? icon.hbmColor : icon.hbmMask, Marshal.SizeOf<BITMAP>(), out var bitmap) != 0;
        if (colored) DeleteObject(icon.hbmColor);
        DeleteObject(icon.hbmMask);
        // Without colours, its two masks are one above the other.
        var (width, height) = (bitmap.bmWidth, colored ? bitmap.bmHeight : bitmap.bmHeight / 2);
        if (!got || width is <= 0 or > 1024 || height is <= 0 or > 1024) return null;
        if (Drawn(cursor, step, width, height, 0) is not { } onBlack || Drawn(cursor, step, width, height, 0xFFFFFFFF) is not { } onWhite) return null;

        var argb = new uint[width * height];
        List<int>? inverted = null;
        for (var i = 0; i < argb.Length; i++)
        {
            var (b, w) = (onBlack[i], onWhite[i]);
            var through = (int)((w >> 8) & 0xFF) - (int)((b >> 8) & 0xFF);
            if (through < -8)
            {
                argb[i] = Black;
                (inverted ??= []).Add(i);
                continue;
            }
            var alpha = 255 - (uint)Math.Clamp(through, 0, 255);
            if (alpha == 0) continue;
            argb[i] = alpha << 24 | Full((b >> 16) & 0xFF) << 16 | Full((b >> 8) & 0xFF) << 8 | Full(b & 0xFF);

            uint Full(uint color) => Math.Min(255, (color * 255 + alpha / 2) / alpha);
        }
        foreach (var i in inverted ?? [])
        {
            for (var y = Math.Max(0, i / width - 1); y <= Math.Min(height - 1, i / width + 1); y++)
                for (var x = Math.Max(0, i % width - 1); x <= Math.Min(width - 1, i % width + 1); x++)
                    if (argb[y * width + x] >> 24 < 0x40) argb[y * width + x] = Rim;
        }
        return (argb, width, height, icon.xHotspot, icon.yHotspot);
    }

    private static unsafe uint[]? Drawn(nint cursor, int step, int width, int height, uint ground)
    {
        var dc = CreateCompatibleDC(0);
        var header = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        var bitmap = CreateDIBSection(dc, ref header, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0) return null;
            var before = SelectObject(dc, bitmap);
            var pixels = new Span<uint>((void*)bits, width * height);
            pixels.Fill(ground);
            var drawn = DrawIconEx(dc, 0, 0, cursor, width, height, (uint)step, 0, 3 /* DI_NORMAL */);
            GdiFlush();
            var copy = drawn ? pixels.ToArray() : null;
            SelectObject(dc, before);
            return copy;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    /// <summary>
    /// Windows shows its own cursors bigger or smaller on a display with another scaling than the main one; the handle
    /// stays that of the main one's. And it stretches them by the size the user has set for the mouse pointer.
    /// </summary>
    private static int Percent(SystemCursor.CURSORINFO info)
    {
        if (!SystemCursor.IsStandard(info.hCursor)) return 100;
        var pointer = SystemCursorLook.PointerSize() * 100 / SystemCursorLook.NormalPointer;
        if (GetDpiForMonitor(MonitorFromPoint(info.ptScreenPos, 2 /* nearest */), 0, out var dpi, out _) != 0) return pointer;
        return (int)Math.Clamp(dpi * pointer / Math.Max(1, GetDpiForSystem()), 25, 1600);
    }

    /// <summary>How many pictures an animated cursor has, and how long each shows. Windows tells only in a way it does not document.</summary>
    private static (int Steps, double Seconds) Animation(nint cursor)
    {
        try
        {
            return GetCursorFrameInfo(cursor, 0, 0, out var sixtieths, out var steps) != 0 && steps is > 1 and < 1000
                ? ((int)steps, Math.Clamp(sixtieths, 1u, 600u) / 60.0)
                : (1, 1);
        }
        catch (EntryPointNotFoundException) { return (1, 1); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public int fIcon, xHotspot, yHotspot;
        public nint hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public nint bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);
    [DllImport("user32.dll")] private static extern nint GetCursorFrameInfo(nint cursor, nint reserved, uint step, out uint sixtieths, out uint steps);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(SystemCursor.POINT point, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint handle, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
}
