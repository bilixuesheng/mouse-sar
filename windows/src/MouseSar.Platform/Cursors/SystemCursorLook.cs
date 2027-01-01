using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// 鼠标换装: while there is one of these, the PC's own system cursor looks like a 独立光标 (ADR 0005). Windows goes on moving
/// it, with no delay; only its picture is changed, for every standard cursor, and while the mouse moves once a frame for
/// the one on the screen. What a program brings along itself stays as it is, and one that a program hides stays hidden.
/// While the mouse rests this does next to nothing.
/// Windows keeps such a picture even when the program that set it ends: whoever ends this one takes it off
/// (<see cref="TakeOff"/>), and the installer does when it stops the program.
/// </summary>
public sealed class SystemCursorLook : IDisposable
{
    /// <summary>How often to see what the mouse does not tell: another cursor in the same place, and whether Windows has loaded its own again.</summary>
    private const uint LookAgain = 250;

    /// <summary>
    /// The least time between two pictures. On a fast display every other refresh does: the cursor itself moves with each
    /// one anyway.
    /// </summary>
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(9);

    private static SystemCursorLook? s_on;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly EventWaitHandle _stop = new(false, EventResetMode.ManualReset);
    private readonly Thread _thread;
    private readonly MouseLook _look;

    /// <summary>What each cursor looks like now, as far as this knows.</summary>
    private readonly Dictionary<CursorStyle, Drawing> _worn = [];
    private readonly Canvas _canvas = new();
    private readonly Dictionary<CursorStyle, (int Width, int Height, int HotX, int HotY)> _shapes = [];

    // For the 手机端, which draw it themselves. They ask from another thread.
    private readonly ConcurrentDictionary<(CursorStyle, int Step, float Unit), SystemCursorPicture> _pictures = new();
    private readonly Canvas _forPhones = new();
    private volatile float _dpi = 1, _size = 1;

    public static Action<string>? Trace;
    public static int Mode;

    public SystemCursorLook()
    {
        _look = new MouseLook(() => _clock.Elapsed);
        s_on = this;
        AppDomain.CurrentDomain.ProcessExit += OnExit;
        _thread = new Thread(Run) { IsBackground = true, Name = "Mouse SAR mouse look", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Gives the system cursor its own look back, if it has this one.</summary>
    public static void TakeOff() => s_on?.Dispose();

    /// <summary>
    /// What a cursor looks like at rest, the same object as long as that stays the same; null for a program's own. Not
    /// what Windows has at the moment, which may be in the middle of a motion.
    /// </summary>
    internal SystemCursorPicture? Picture(nint cursor)
    {
        if (!SystemCursor.Standard.TryGetValue(cursor, out var style)) return null;
        var (dpi, size) = (_dpi, _size);
        var unit = CursorArt.Unit * dpi * size;
        var step = IsAnimated(style) ? (int)(_clock.Elapsed.TotalSeconds * Steps) % Steps : 0;
        return _pictures.GetOrAdd((style, step, unit), _ =>
        {
            lock (_forPhones)
            {
                var (width, height, hotX, hotY) = _forPhones.Paint(MouseLook.Look(style, size), unit, dpi, step / (double)Steps);
                return new SystemCursorPicture(_forPhones.Pixels[..(width * height)].ToArray(), width, height, hotX, hotY, 100);
            }
        });
    }

    /// <summary>How many pictures a turn of the ring has on a 手机端; it takes a second.</summary>
    private const int Steps = 12;

    private static bool IsAnimated(CursorStyle style) => style is CursorStyle.Wait or CursorStyle.AppStarting;

    /// <summary>All that one picture depends on.</summary>
    private readonly record struct Drawing(double Scale, double BlurX, double BlurY, double Angle, double Seconds, float Unit, float Dpi)
    {
        /// <summary>Whether one may follow the other in a motion without a jump.</summary>
        public bool Resembles(Drawing other) => (Unit, Dpi) == (other.Unit, other.Dpi) && Math.Abs(Scale - other.Scale) < 0.05
            && Math.Abs(Angle - other.Angle) < 5 && Math.Abs(BlurX - other.BlurX) < 6 && Math.Abs(BlurY - other.BlurY) < 6;
    }

    private void Run()
    {
        var window = CreateWindowExW(0, "Static", "Mouse SAR 鼠标换装", 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, 0, 0);
        // Tells of every move and click wherever it is, without standing in the way of any.
        var mouse = new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = 0x100 /* RIDEV_INPUTSINK */, hwndTarget = window };
        var told = Mode != 7 && RegisterRawInputDevices(ref mouse, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        if (Mode == 8) Thread.CurrentThread.Priority = ThreadPriority.Normal;
        var registered = told;
        var ids = SystemCursor.Ids.ToDictionary(c => c.Style, c => c.Id);
        CursorStyle[] kinds = [.. Usual, .. ids.Keys.Except(Usual)];
        var (drawn, checkedAt, next) = (TimeSpan.Zero, TimeSpan.MinValue / 2, 0);
        var (touched, backAt, awaited) = (false, TimeSpan.MinValue / 2, false);
        try
        {
            while (!_stop.WaitOne(0))
            {
                var clicked = Messages();
                var now = SystemCursor.OnScreen();
                if (touched && !now.Touched) (backAt, awaited) = (_clock.Elapsed, true);
                touched = now.Touched;
                if (Mode == 10 && registered && now.Touched)
                {
                    var no = mouse with { dwFlags = 1, hwndTarget = 0 };
                    RegisterRawInputDevices(ref no, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                    registered = false;
                }
                else if (Mode == 10 && !registered && now.Style is not null)
                {
                    RegisterRawInputDevices(ref mouse, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                    registered = true;
                }
                Trace?.Invoke($"look: {now.Style?.ToString() ?? "none"}{(now.Touched ? " touched" : "")} {now.X},{now.Y}");
                var back = _clock.Elapsed - backAt;
                if (back < JustBack || _clock.Elapsed - checkedAt > TimeSpan.FromMilliseconds(4 * LookAgain))
                {
                    checkedAt = _clock.Elapsed;
                    // Windows has loaded its own again: another display, the user chose others, or the mouse moves after a
                    // touch, and then only some of them.
                    var loaded = _shapes.Where(s => Shape(SystemCursor.Handle(s.Key)) != s.Value).Select(s => s.Key).ToList();
                    foreach (var its in loaded) _worn.Remove(its);
                    if (loaded.Count > 0) Trace?.Invoke($"look: loaded {string.Join(" ", loaded)}");
                    TakePointerSize(loaded.Count > 0);
                    awaited &= loaded.Count == 0;
                }
                if (awaited && back < Soon)
                {
                    Thread.Sleep(0);
                    continue;
                }

                if (Mode == 4 && back < JustBack && now.Style is null)
                {
                    Thread.Sleep(1);
                    continue;
                }
                _dpi = CursorOverlay.DpiScale(now.X, now.Y);
                var unit = CursorArt.Unit * _dpi * _size;
                var rest = new Drawing(1, 0, 0, 0, 0, unit, _dpi);
                // The others wait for their turn, one a frame: all at once would take a moment.
                var other = kinds.FirstOrDefault(s => s != now.Style && !_worn.ContainsKey(s), CursorStyle.Unknown);
                if (now.Style is { } style)
                {
                    var frame = _look.Frame(now.X, now.Y, style, clicked, _size);
                    // What is hardly different is drawn the same, not again.
                    frame = frame with { Scale = Math.Round(frame.Scale, 3), BlurX = Math.Round(frame.BlurX), BlurY = Math.Round(frame.BlurY), Angle = Math.Round(frame.Angle, 1) };
                    var moved = new Drawing(frame.Scale, frame.BlurX, frame.BlurY, frame.Angle, 0, unit, _dpi);
                    Dress(ids[style], frame, moved with { Seconds = IsAnimated(style) ? _clock.Elapsed.TotalSeconds : 0 });
                    if (other == CursorStyle.Unknown && !_look.Rests)
                    {
                        // Over a text or a link it becomes another one in the middle of the motion, which must not start upright.
                        next = (next + 1) % Usual.Length;
                        if (Usual[next] == style) next = (next + 1) % Usual.Length;
                        if (!_worn[Usual[next]].Resembles(moved)) Dress(ids[Usual[next]], frame with { Style = Usual[next] }, moved);
                        NextFrame(ref drawn);
                        continue;
                    }
                }
                else
                {
                    _look.Forget();
                }
                if (other == CursorStyle.Unknown) other = kinds.FirstOrDefault(s => s != now.Style && _worn[s] != rest, CursorStyle.Unknown);
                if (other != CursorStyle.Unknown) Dress(ids[other], MouseLook.Look(other, _size), rest);

                if (other != CursorStyle.Unknown || (now.Style is not null && !_look.Rests) || back < JustBack) NextFrame(ref drawn);
                else if (now.Touched) Wait(Mode is 7 or 10 ? 8u : 100);
                else if (now.Style is null) _stop.WaitOne(100); // a game may have the mouse: not at every move of it
                else if (IsAnimated(now.Style.Value)) _stop.WaitOne(33);
                else Wait(told ? LookAgain : 30);
            }
        }
        finally
        {
            mouse = mouse with { dwFlags = 1 /* RIDEV_REMOVE */, hwndTarget = 0 };
            RegisterRawInputDevices(ref mouse, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            DestroyWindow(window);
            _canvas.Dispose();
        }
    }

    /// <summary>The ones it changes between most of the time.</summary>
    private static readonly CursorStyle[] Usual = [CursorStyle.Arrow, CursorStyle.IBeam, CursorStyle.Hand];

    /// <summary>
    /// When the mouse moves after a touch, Windows loads some of its own ones, two milliseconds later where that was measured,
    /// and shows the mouse at once or up to a third of a second later. They are not to be seen: it is watched without a pause
    /// until then, and every frame for a while after.
    /// </summary>
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(20), JustBack = TimeSpan.FromMilliseconds(500);

    private void NextFrame(ref TimeSpan drawn)
    {
        do
        {
            if (DwmFlush() < 0) Thread.Sleep(16);
        }
        while (_clock.Elapsed - drawn < Between);
        drawn = _clock.Elapsed;
    }

    private unsafe void Wait(uint ms)
    {
        var stop = _stop.SafeWaitHandle.DangerousGetHandle();
        MsgWaitForMultipleObjectsEx(1, &stop, ms, 0x4FF /* QS_ALLINPUT */, 4 /* MWMO_INPUTAVAILABLE */);
    }

    /// <summary>Takes what the mouse told; whether a button went down.</summary>
    private static unsafe bool Messages()
    {
        var clicked = false;
        while (PeekMessageW(out var message, 0, 0, 0, 1 /* PM_REMOVE */))
        {
            if (message.message == 0xFF /* WM_INPUT */)
            {
                var input = new RAWINPUT();
                var size = (uint)sizeof(RAWINPUT);
                var got = GetRawInputData(message.lParam, 0x10000003 /* RID_INPUT */, &input, ref size, (uint)sizeof(RAWINPUTHEADER));
                if (got != uint.MaxValue && input.header.dwType == 0) clicked |= (input.usButtonFlags & (0x1 | 0x4 | 0x10)) != 0; // left, right, middle
            }
            DispatchMessageW(ref message);
        }
        return clicked;
    }

    private void Dress(int id, CursorVisual look, Drawing drawing)
    {
        if (_worn.TryGetValue(look.Style, out var worn) && worn == drawing) return;
        _worn[look.Style] = drawing;
        int width, height, hotX, hotY;
        try { (width, height, hotX, hotY) = _canvas.Paint(look, drawing.Unit, drawing.Dpi, drawing.Seconds); }
        catch (Exception) { return; /* a bad frame must not end the program */ }
        var cursor = Cursor(_canvas.Pixels[..(width * height)], width, height, hotX, hotY);
        if (cursor == 0) return;
        if (Mode == 2) { DestroyCursor(cursor); return; }
        if (!SetSystemCursor(cursor, id)) DestroyCursor(cursor); // otherwise it is Windows's now
        if (Mode == 5 && look.Style == CursorStyle.Arrow && SystemCursor.OnScreen() is { Style: null, Touched: false } p) SystemCursor.MoveTo(p.X, p.Y);
        _shapes[look.Style] = (width, height, hotX, hotY);
        Trace?.Invoke($"look: dressed {look.Style} {width}x{height}");
    }

    private static unsafe nint Cursor(ReadOnlySpan<uint> argb, int width, int height, int hotX, int hotY)
    {
        var header = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        var color = CreateDIBSection(0, ref header, 0, out var bits, 0, 0);
        // The alpha tells it all, but there has to be one. Its rows are whole numbers of two bytes.
        var mask = CreateBitmap(width, height, 1, 1, new byte[(width + 15) / 16 * 2 * height]);
        try
        {
            if (color == 0 || mask == 0) return 0;
            argb.CopyTo(new Span<uint>((void*)bits, argb.Length));
            var icon = new ICONINFO { xHotspot = hotX, yHotspot = hotY, hbmMask = mask, hbmColor = color };
            return CreateIconIndirect(ref icon);
        }
        finally
        {
            if (color != 0) DeleteObject(color);
            if (mask != 0) DeleteObject(mask);
        }
    }

    private static (int Width, int Height, int HotX, int HotY) Shape(nint cursor)
    {
        if (!GetIconInfo(cursor, out var icon)) return default;
        GetObjectW(icon.hbmColor != 0 ? icon.hbmColor : icon.hbmMask, Marshal.SizeOf<BITMAP>(), out var bitmap);
        if (icon.hbmColor != 0) DeleteObject(icon.hbmColor);
        DeleteObject(icon.hbmMask);
        return (bitmap.bmWidth, bitmap.bmHeight, icon.xHotspot, icon.yHotspot);
    }

    /// <summary>
    /// How big the user has set the mouse pointer in Windows: it stretches every cursor by that, but a new picture sometimes
    /// only a moment after it is there, and then one that changes all the time flickers. So while this is on, Windows is
    /// to leave the size alone, and the pictures are made as big. What the user has set stays as it is in the registry.
    /// </summary>
    private void TakePointerSize(bool again)
    {
        var size = PointerSize();
        if (size == _pointer && !again) return;
        _pointer = size;
        _size = Math.Clamp(size / (float)NormalPointer, 1, Core.Protocol.CursorAppearance.MaxSizePercent / 100f);
        if (size != NormalPointer) SetPointerSize(NormalPointer);
    }

    internal const int NormalPointer = 32;
    private int _pointer = NormalPointer;

    internal static int PointerSize() => Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", null) as int? ?? NormalPointer;

    /// <summary>What the slider in the settings of Windows does, but not to be kept. It is not documented.</summary>
    private static void SetPointerSize(int size) => SystemParametersInfoW(0x2029, 0, size, 0);

    private void OnExit(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        if (Interlocked.CompareExchange(ref s_on, null, this) != this) return;
        _stop.Set();
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(1));
        if (_pointer != NormalPointer) SetPointerSize(PointerSize());
        SystemParametersInfoW(0x57 /* SPI_SETCURSORS: what the user has chosen */, 0, 0, 0);
    }

    /// <summary>Paints a cursor as Windows wants one: no larger than it has to be, the colour not multiplied with the alpha.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly CursorPainter _painter = new();
        private uint[] _pixels = [];

        /// <summary>The last one painted, row by row without a gap, and whatever is left behind it.</summary>
        public Span<uint> Pixels => _pixels;

        public unsafe (int Width, int Height, int HotX, int HotY) Paint(CursorVisual look, float unit, float dpi, double seconds)
        {
            var (size, origin) = _painter.Measure(look, unit, dpi);
            var (width, height) = (size.Width, size.Height);
            if (_pixels.Length < width * height) _pixels = new uint[width * height];
            fixed (uint* pixels = _pixels) _painter.Paint(look, (nint)pixels, width, height, origin, unit, dpi, seconds);

            // What there is of it. The spot it points with has to be inside.
            int left = origin, top = origin, right = origin, bottom = origin;
            for (var y = 0; y < height; y++)
            {
                var row = _pixels.AsSpan(y * width, width);
                var first = row.IndexOfAnyExcept(0u);
                if (first < 0) continue;
                (left, right) = (Math.Min(left, first), Math.Max(right, row.LastIndexOfAnyExcept(0u)));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
            var (w, h) = (right - left + 1, bottom - top + 1);
            for (var y = 0; y < h; y++)
            {
                var from = _pixels.AsSpan((top + y) * width + left, w);
                var to = _pixels.AsSpan(y * w, w); // never past what is still to be read
                for (var x = 0; x < w; x++) to[x] = Straight(from[x]);
            }
            return (w, h, origin - left, origin - top);
        }

        private static uint Straight(uint premultiplied)
        {
            var alpha = premultiplied >> 24;
            if (alpha is 0 or 255) return premultiplied;
            return alpha << 24 | Full((premultiplied >> 16) & 0xFF) << 16 | Full((premultiplied >> 8) & 0xFF) << 8 | Full(premultiplied & 0xFF);

            uint Full(uint color) => Math.Min(255, (color * 255 + alpha / 2) / alpha);
        }

        public void Dispose() => _painter.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage, usUsage;
        public uint dwFlags;
        public nint hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType, dwSize;
        public nint hDevice, wParam;
    }

    /// <summary>RAWINPUT, as a mouse fills it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public uint usFlags; // two bytes, and two to fill up
        public ushort usButtonFlags, usButtonData;
        public uint ulRawButtons;
        public int lLastX, lLastY;
        public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam, lParam;
        public uint time;
        public int x, y;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE device, uint count, uint size);
    [DllImport("user32.dll")] private static extern unsafe uint GetRawInputData(nint input, uint command, RAWINPUT* data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG message);
    [DllImport("user32.dll")] private static extern unsafe uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint wakeMask, uint flags);
    [DllImport("user32.dll")] private static extern bool SetSystemCursor(nint cursor, int id);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref ICONINFO icon);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint a, nint b, uint c);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint handle, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
