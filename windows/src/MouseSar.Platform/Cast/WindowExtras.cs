using System.Numerics;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Windowing;

namespace MouseSar.Platform.Cast;

/// <summary>
/// What the capture of a single window leaves out: the menus, drop-downs and dialogs it has open (windows of their own
/// to Windows), and the 独立光标 on it. The former are looked for and photographed on a thread of their own: that takes
/// as long as the program behind them takes to answer, and the pictures of the window must not wait for it.
/// </summary>
internal sealed class WindowExtras : IDisposable
{
    /// <summary>How often to look for menus and dialogs, and how often while one of them changes.</summary>
    private static readonly TimeSpan Seldom = TimeSpan.FromMilliseconds(60), Often = TimeSpan.FromMilliseconds(30);

    /// <summary>One that has not changed for this long is probably done with it.</summary>
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(1);

    /// <summary>Of its time, photographing takes a quarter at most, however large the dialogs are.</summary>
    private const int RestPerWork = 3;

    private readonly nint _window;
    private readonly Func<IReadOnlyList<CursorVisual>> _cursors;
    private readonly Dictionary<int, Drawing> _drawings = [];
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _looking;
    private IReadOnlyList<CursorVisual> _drawnCursors = [];
    private WindowNative.RECT _frame;
    private volatile List<(nint Window, Picture Picture)> _popups = [];
    private List<(nint Window, Picture Picture)> _shownPopups = [];
    private List<Picture> _cursorPictures = [];

    public WindowExtras(nint window, Func<IReadOnlyList<CursorVisual>> cursors)
    {
        (_window, _cursors) = (window, cursors);
        _looking = new Thread(LookForPopups) { IsBackground = true, Name = "Mouse SAR popups", Priority = ThreadPriority.BelowNormal };
    }

    /// <summary>A picture to put on the window's: premultiplied BGRA, its place in pixels from the window's top left corner.</summary>
    public sealed record Picture(uint[] Pixels, int Width, int Left, int Top, bool Opaque)
    {
        public int Height => Pixels.Length / Width;
    }

    /// <summary>
    /// What to draw on the window's picture, back to front, or null when nothing has changed since the last time. The
    /// result before the last one is drawn over: it must not be in use any more.
    /// </summary>
    public IReadOnlyList<Picture>? Update(TimeSpan now)
    {
        if (_looking.ThreadState.HasFlag(ThreadState.Unstarted)) _looking.Start();
        var frame = WindowNative.Frame(_window);
        var popups = _popups;
        var changed = popups != _shownPopups;
        changed |= UpdateCursors(frame, now);
        (_frame, _shownPopups) = (frame, popups);
        return changed ? [.. popups.Select(p => p.Picture), .. _cursorPictures] : null;
    }

    private void LookForPopups()
    {
        using var camera = new Camera();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var changedAt = -Settled;
        while (!_stop.IsSet)
        {
            var began = clock.Elapsed;
            try
            {
                var within = WindowNative.Frame(_window);
                var before = _popups;
                List<(nint, Picture)> found = [.. WindowFinder.InFrontOf(_window).Where(w => !WindowNative.IsHungAppWindow(w)).Reverse()
                    .Select(w => (Window: w, Picture: camera.Photograph(w, within, before.Find(p => p.Window == w).Picture)))
                    .Where(p => p.Picture is not null).Select(p => (p.Window, p.Picture!))];
                if (!found.SequenceEqual(before)) (_popups, changedAt) = (found, clock.Elapsed);
            }
            catch (Exception e) when (e is ExternalException or OutOfMemoryException) { /* then they are not in the picture */ }
            var (now, pause) = (clock.Elapsed, _popups.Count > 0 && clock.Elapsed - changedAt < Settled ? Often : Seldom);
            var rest = (now - began) * RestPerWork;
            _stop.Wait(rest > pause ? rest : pause);
        }
    }

    private bool UpdateCursors(WindowNative.RECT frame, TimeSpan now)
    {
        var here = _cursors().Where(c => c.Window == (uint)_window && !c.LeftOut).ToList();
        var animated = here.Any(c => c.Style is CursorStyle.Wait or CursorStyle.AppStarting);
        if (!animated && here.SequenceEqual(_drawnCursors) && (here.Count == 0 || (frame.Left, frame.Top) == (_frame.Left, _frame.Top))) return false;
        var scale = WindowNative.GetDpiForWindow(_window) is var dpi and > 0 ? dpi / 96f : 1f;
        _drawnCursors = here;
        _cursorPictures = [.. here.Select(c => Draw(c, frame, scale, now.TotalSeconds))];
        return true;
    }

    private Picture Draw(CursorVisual cursor, WindowNative.RECT frame, float scale, double seconds)
    {
        if (!_drawings.TryGetValue(cursor.DeviceId, out var drawing)) _drawings[cursor.DeviceId] = drawing = new Drawing();
        var unit = CursorArt.Unit * scale * (float)cursor.Size;
        var (size, origin) = drawing.Painter.Measure(cursor, unit, scale);
        var pixels = drawing.Next(size.Width * size.Height);
        drawing.Painter.Paint(cursor, Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0), size.Width, size.Height, origin, unit, scale, seconds);
        return new Picture(pixels, size.Width, (int)Math.Round(cursor.X) - frame.Left - origin, (int)Math.Round(cursor.Y) - frame.Top - origin, Opaque: false);
    }

    /// <summary>
    /// What one cursor is drawn with. Two canvases in turn: one is still on its way into a picture while the next is being
    /// drawn, and a new one for every step of a moving cursor would keep .NET busy cleaning up.
    /// </summary>
    private sealed class Drawing : IDisposable
    {
        private readonly uint[][] _canvases = [[], []];
        private int _last;

        public CursorPainter Painter { get; } = new();

        public uint[] Next(int pixels)
        {
            _last = 1 - _last;
            if (_canvases[_last].Length != pixels) _canvases[_last] = GC.AllocateUninitializedArray<uint>(pixels, pinned: true);
            return _canvases[_last];
        }

        public void Dispose() => Painter.Dispose();
    }

    /// <summary>Takes a window's picture, whatever covers it. Keeps what that needs from one to the next.</summary>
    private sealed class Camera : IDisposable
    {
        private readonly nint _dc = CreateCompatibleDC(0);
        private nint _bitmap, _old, _bits;
        private (int Width, int Height) _size;

        /// <param name="before">The picture of it that there is, if any: comes back when it still looks like that.</param>
        public unsafe Picture? Photograph(nint hwnd, WindowNative.RECT within, Picture? before)
        {
            if (!WindowNative.GetWindowRect(hwnd, out var whole)) return null;
            var visible = WindowNative.Frame(hwnd); // without the invisible borders
            // It may have moved in between.
            (visible.Left, visible.Top) = (Math.Max(visible.Left, whole.Left), Math.Max(visible.Top, whole.Top));
            (visible.Right, visible.Bottom) = (Math.Min(visible.Right, whole.Right), Math.Min(visible.Bottom, whole.Bottom));
            if (visible.Width <= 0 || visible.Height <= 0 || whole.Width > 8192 || whole.Height > 8192 || !visible.Overlaps(within)) return null;
            if (!Fits(whole.Width, whole.Height)) return null;
            var all = new Span<uint>((void*)_bits, _size.Width * _size.Height);
            all[..(_size.Width * whole.Height)].Clear();
            if (!PrintWindow(hwnd, _dc, 2 /* PW_RENDERFULLCONTENT */)) return null;

            var (left, top) = (visible.Left - within.Left, visible.Top - within.Top);
            var same = before is not null && (before.Width, before.Height) == (visible.Width, visible.Height);
            for (var y = 0; y < visible.Height; y++)
            {
                var row = Row(all, y);
                MakeOpaque(row); // most programs leave that empty
                same = same && row.SequenceEqual(before!.Pixels.AsSpan(y * visible.Width, visible.Width));
            }
            if (same) return (before!.Left, before.Top) == (left, top) ? before : before with { Left = left, Top = top };
            var pixels = GC.AllocateUninitializedArray<uint>(visible.Width * visible.Height);
            for (var y = 0; y < visible.Height; y++) Row(all, y).CopyTo(pixels.AsSpan(y * visible.Width));
            return new Picture(pixels, visible.Width, left, top, Opaque: true);

            Span<uint> Row(Span<uint> from, int y) => from.Slice((y + visible.Top - whole.Top) * _size.Width + visible.Left - whole.Left, visible.Width);
        }

        private static void MakeOpaque(Span<uint> pixels)
        {
            var (many, x) = (new Vector<uint>(0xFF000000), 0);
            for (; x + Vector<uint>.Count <= pixels.Length; x += Vector<uint>.Count) (new Vector<uint>(pixels[x..]) | many).CopyTo(pixels[x..]);
            for (; x < pixels.Length; x++) pixels[x] |= 0xFF000000;
        }

        /// <summary>Makes room for a window of this size.</summary>
        private bool Fits(int width, int height)
        {
            if (_bitmap != 0 && width <= _size.Width && height <= _size.Height) return true;
            var size = (Width: Math.Max(width, _size.Width), Height: Math.Max(height, _size.Height));
            var info = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = size.Width, biHeight = -size.Height, biPlanes = 1, biBitCount = 32,
            };
            var bitmap = CreateDIBSection(_dc, ref info, 0, out var bits, 0, 0);
            if (bitmap == 0) return false;
            var before = SelectObject(_dc, bitmap);
            if (_bitmap == 0) _old = before;
            else DeleteObject(_bitmap);
            (_bitmap, _bits, _size) = (bitmap, bits, size);
            return true;
        }

        public void Dispose()
        {
            if (_bitmap != 0)
            {
                SelectObject(_dc, _old);
                DeleteObject(_bitmap);
            }
            DeleteDC(_dc);
        }
    }

    public void Dispose()
    {
        _stop.Set();
        // A program that does not answer may hold it up; then it ends by itself later.
        if (!_looking.ThreadState.HasFlag(ThreadState.Unstarted)) _looking.Join(TimeSpan.FromMilliseconds(500));
        foreach (var drawing in _drawings.Values) drawing.Dispose();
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
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
}
