using System.Runtime.InteropServices;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Windowing;

namespace MouseSar.Platform.Cast;

/// <summary>
/// What the capture of a single window leaves out: the menus, drop-downs and dialogs it has open (windows of their own
/// to Windows), and the 独立光标 on it.
/// </summary>
internal sealed class WindowExtras(nint window, Func<IReadOnlyList<CursorVisual>> cursors) : IDisposable
{
    private static readonly TimeSpan LookForPopups = TimeSpan.FromMilliseconds(100);

    private readonly Dictionary<int, CursorPainter> _painters = [];
    private IReadOnlyList<CursorVisual> _drawnCursors = [];
    private WindowNative.RECT _frame;
    private List<Picture> _popups = [], _cursorPictures = [];
    private TimeSpan _lookedAt = -LookForPopups;

    /// <summary>A picture to put on the window's: premultiplied BGRA, its place in pixels from the window's top left corner.</summary>
    public sealed record Picture(uint[] Pixels, int Width, int Left, int Top, bool Opaque)
    {
        public int Height => Pixels.Length / Width;
    }

    /// <summary>Back to front.</summary>
    public IReadOnlyList<Picture> Pictures { get; private set; } = [];

    /// <summary>Looks again. True when <see cref="Pictures"/> changed.</summary>
    public bool Update(TimeSpan now)
    {
        var frame = WindowNative.Frame(window);
        var changed = now - _lookedAt >= LookForPopups && UpdatePopups(frame, now);
        changed |= UpdateCursors(frame, now);
        _frame = frame;
        if (changed) Pictures = [.. _popups, .. _cursorPictures];
        return changed;
    }

    private bool UpdatePopups(WindowNative.RECT frame, TimeSpan now)
    {
        _lookedAt = now;
        var found = WindowFinder.InFrontOf(window).Where(w => !WindowNative.IsHungAppWindow(w)).Reverse()
            .Select(w => Photograph(w, frame)).OfType<Picture>().ToList();
        var same = found.Count == _popups.Count && found.Zip(_popups).All(p =>
            (p.First.Left, p.First.Top, p.First.Width) == (p.Second.Left, p.Second.Top, p.Second.Width) && p.First.Pixels.AsSpan().SequenceEqual(p.Second.Pixels));
        if (!same) _popups = found;
        return !same;
    }

    private bool UpdateCursors(WindowNative.RECT frame, TimeSpan now)
    {
        var here = cursors().Where(c => c.Window == (uint)window && !c.LeftOut).ToList();
        var animated = here.Any(c => c.Style is CursorStyle.Wait or CursorStyle.AppStarting);
        if (!animated && here.SequenceEqual(_drawnCursors) && (frame.Left, frame.Top) == (_frame.Left, _frame.Top)) return false;
        var scale = WindowNative.GetDpiForWindow(window) is var dpi and > 0 ? dpi / 96f : 1f;
        _drawnCursors = here;
        _cursorPictures = [.. here.Select(c => Draw(c, frame, scale, now.TotalSeconds))];
        return true;
    }

    private Picture Draw(CursorVisual cursor, WindowNative.RECT frame, float scale, double seconds)
    {
        if (!_painters.TryGetValue(cursor.DeviceId, out var painter)) _painters[cursor.DeviceId] = painter = new CursorPainter();
        var unit = CursorArt.Unit * scale * (float)cursor.Size;
        var (size, origin) = painter.Measure(cursor, unit, scale);
        var pixels = new uint[size.Width * size.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { painter.Paint(cursor, handle.AddrOfPinnedObject(), size.Width, size.Height, origin, unit, scale, seconds); }
        finally { handle.Free(); }
        return new Picture(pixels, size.Width, (int)Math.Round(cursor.X) - frame.Left - origin, (int)Math.Round(cursor.Y) - frame.Top - origin, Opaque: false);
    }

    /// <summary>A window's picture, whatever covers it.</summary>
    private static Picture? Photograph(nint hwnd, WindowNative.RECT within)
    {
        if (!WindowNative.GetWindowRect(hwnd, out var whole)) return null;
        var visible = WindowNative.Frame(hwnd); // without the invisible borders
        if (visible.Width <= 0 || visible.Height <= 0 || whole.Width > 8192 || whole.Height > 8192 || !visible.Overlaps(within)) return null;
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var info = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = whole.Width, biHeight = -whole.Height, biPlanes = 1, biBitCount = 32,
        };
        var bitmap = CreateDIBSection(dc, ref info, 0, out var bits, 0, 0);
        var old = SelectObject(dc, bitmap);
        try
        {
            if (bits == 0 || !PrintWindow(hwnd, dc, 2 /* PW_RENDERFULLCONTENT */)) return null;
            var pixels = new uint[visible.Width * visible.Height];
            unsafe
            {
                var all = new ReadOnlySpan<uint>((void*)bits, whole.Width * whole.Height);
                for (var y = 0; y < visible.Height; y++)
                {
                    var from = (y + visible.Top - whole.Top) * whole.Width + visible.Left - whole.Left;
                    all.Slice(from, visible.Width).CopyTo(pixels.AsSpan(y * visible.Width));
                }
            }
            for (var i = 0; i < pixels.Length; i++) pixels[i] |= 0xFF000000; // most programs leave this byte empty
            return new Picture(pixels, visible.Width, visible.Left - within.Left, visible.Top - within.Top, Opaque: true);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // moved or resized in between
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    public void Dispose()
    {
        foreach (var painter in _painters.Values) painter.Dispose();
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

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
}
