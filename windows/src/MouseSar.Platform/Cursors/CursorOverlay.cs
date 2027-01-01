using System.Drawing;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;
using MouseSar.Platform.Windowing;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// 独立光标渲染器: draws every 独立光标 the 会话核心 reports, once per display refresh while one of them moves. Each cursor gets its own small
/// window: layered (per-pixel alpha via UpdateLayeredWindow), topmost, click-through and never activated, so the
/// person at the PC keeps using their own mouse and keyboard. A cursor that belongs to a window (单独控制窗口) lies just
/// above that one instead of on top of everything, so whatever covers the window covers it too. The renderer only draws;
/// all state comes from <c>frame</c>.
/// </summary>
public sealed class CursorOverlay : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsExLayered = 0x80000, WsExTransparent = 0x20, WsExTopmost = 0x8, WsExToolWindow = 0x80, WsExNoActivate = 0x8000000;
    private const uint SwpNoMove = 0x2, SwpNoSize = 0x1, SwpNoActivate = 0x10;
    private const int SwShowNoActivate = 4;
    private const uint UlwAlpha = 0x2;
    private static readonly nint HwndTopmost = -1;
    private const string ClassName = "MouseSarCursor";
    private const uint WdaNone = 0, WdaExcludeFromCapture = 0x11;

    private readonly Func<IReadOnlyList<CursorVisual>> _frame;
    private readonly Thread _thread;
    private readonly Dictionary<int, CursorWindow> _windows = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly ManualResetEventSlim _awake = new(true);
    private readonly ManualResetEventSlim _moved = new();

    /// <summary>
    /// How often to look at cursors that rest: something may have come in front of one, or its style changed. And how often
    /// when there are none.
    /// </summary>
    private static readonly TimeSpan WhileResting = TimeSpan.FromMilliseconds(50), WhileNone = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How long without a change until a cursor counts as resting: longer than a move that has arrived may wait to be shown.
    /// </summary>
    private static readonly TimeSpan RestsAfter = TimeSpan.FromMilliseconds(100);
    private volatile bool _stop;

    public CursorOverlay(Func<IReadOnlyList<CursorVisual>> frame)
    {
        _frame = frame;
        // Above normal: one frame takes little time, but it has to come on time even while other programs are busy.
        _thread = new Thread(Run) { IsBackground = true, Name = "Mouse SAR cursor overlay", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>
    /// Whether this Windows keeps a cursor that is <see cref="CursorVisual.LeftOut"/> out of screen captures while it is
    /// on the screen: from Windows 10 2004. An older one would put a black box in its place.
    /// </summary>
    public static bool CanLeaveOut()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return false;
        RegisterWindowClass();
        using var window = new CursorWindow();
        return window.LeaveOut(true);
    }

    /// <summary>Something may have happened to a cursor: a resting one is drawn again at once.</summary>
    public void Wake() => _moved.Set();

    /// <summary>While true, and once the last cursor is gone, it does not even look for new ones.</summary>
    public bool Resting
    {
        set
        {
            if (value) _awake.Reset();
            else _awake.Set();
        }
    }

    private void Run()
    {
        RegisterWindowClass();
        var lastTopmost = TimeSpan.Zero;
        IReadOnlyList<CursorVisual> before = [];
        var changed = TimeSpan.Zero;
        while (!_stop)
        {
            _moved.Reset(); // before looking: what happens from here on wakes it again
            while (PeekMessageW(out var msg, 0, 0, 0, 1 /* PM_REMOVE */))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            IReadOnlyList<CursorVisual> visuals;
            try { visuals = _frame(); }
            catch (Exception) { visuals = []; }

            foreach (var gone in _windows.Keys.Except(visuals.Select(v => v.DeviceId)).ToList())
            {
                _windows[gone].Dispose();
                _windows.Remove(gone);
            }
            var reassert = _clock.Elapsed - lastTopmost > TimeSpan.FromSeconds(1);
            foreach (var visual in visuals)
            {
                if (!_windows.TryGetValue(visual.DeviceId, out var window)) _windows[visual.DeviceId] = window = new CursorWindow();
                try { window.Show(visual, _clock.Elapsed.TotalSeconds, reassert); }
                catch (Exception) { /* a bad frame must not stop the overlay */ }
            }
            if (reassert) lastTopmost = _clock.Elapsed;

            if (visuals.Count == 0)
            {
                _awake.Wait();
                _moved.Wait(WhileNone);
                continue;
            }
            if (!visuals.SequenceEqual(before) || visuals.Any(v => v.Style is CursorStyle.Wait or CursorStyle.AppStarting)) changed = _clock.Elapsed;
            before = visuals;
            if (_clock.Elapsed - changed > RestsAfter) _moved.Wait(WhileResting);
            else if (DwmFlush() < 0) Thread.Sleep(16); // wait for the next display refresh
        }
        foreach (var window in _windows.Values) window.Dispose();
        _windows.Clear();
    }

    public void Dispose()
    {
        _stop = true;
        _awake.Set();
        _moved.Set();
        _thread.Join(TimeSpan.FromSeconds(1));
    }

    private static void RegisterWindowClass()
    {
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
            hInstance = GetModuleHandleW(null),
            lpszClassName = ClassName,
        };
        RegisterClassExW(ref wc);
    }

    /// <summary>One cursor's window and its drawing surface (a 32-bit premultiplied DIB).</summary>
    private sealed class CursorWindow : IDisposable
    {
        /// <summary>The windows of all cursors, which do not have to be in front of each other.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, bool> s_all = new();

        private readonly nint _hwnd;
        private nint _dc;
        private nint _bitmap;
        private nint _oldBitmap;
        private nint _bits;
        private Size _size;
        private object? _drawnKey;
        private POINT _shownAt;
        private readonly CursorPainter _painter = new();
        private nint _above;
        private long _placedAt;
        private nint _front;
        private bool _hidden;
        private bool _leftOut;

        public CursorWindow()
        {
            _hwnd = CreateWindowExW(WsExLayered | WsExTransparent | WsExTopmost | WsExToolWindow | WsExNoActivate,
                ClassName, "Mouse SAR 独立光标", WsPopup, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);
            s_all[_hwnd] = true;
            ShowWindow(_hwnd, SwShowNoActivate);
        }

        public void Show(CursorVisual v, double seconds, bool reassertTopmost, float? dpiScale = null)
        {
            var scale = dpiScale ?? DpiScale((int)Math.Round(v.X), (int)Math.Round(v.Y));
            var unit = CursorArt.Unit * scale * (float)v.Size;
            var (size, origin) = _painter.Measure(v, unit, scale);
            var animated = v.Style is CursorStyle.Wait or CursorStyle.AppStarting;
            var key = (v.Style, Math.Round(v.Scale, 3), Math.Round(v.BlurX), Math.Round(v.BlurY), Math.Round(v.Angle, 1),
                v.EdgeRgb, v.GlowRgb, v.GlowStrength, v.Label, v.LabelSize, v.LabelRgb, unit, scale);
            var position = new POINT { X = (int)Math.Round(v.X) - origin, Y = (int)Math.Round(v.Y) - origin };

            if (size != _size || animated || !Equals(key, _drawnKey))
            {
                EnsureSurface(size);
                _painter.Paint(v, _bits, size.Width, size.Height, origin, unit, scale, seconds);
                _drawnKey = key;
                var screen = GetDC(0);
                var source = new POINT();
                var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
                var sz = new SIZE { cx = size.Width, cy = size.Height };
                UpdateLayeredWindow(_hwnd, screen, ref position, ref sz, _dc, ref source, 0, ref blend, UlwAlpha);
                ReleaseDC(0, screen);
            }
            else if (position.X != _shownAt.X || position.Y != _shownAt.Y)
            {
                // Only moved: no need to redraw. One that rests costs nothing: Windows would compose the screen again for it.
                var blend = new BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindowMove(_hwnd, 0, ref position, 0, 0, 0, 0, ref blend, UlwAlpha);
            }
            _shownAt = position;
            // The capture of a single window has nothing of this one anyway.
            LeaveOut(v.LeftOut && v.Window == 0);
            if (v.Window != 0) StayAbove((nint)v.Window);
            else if (reassertTopmost || _above != 0 || IsNewlyCovered())
            {
                Hide(false);
                SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                _above = 0;
            }
        }

        public bool LeaveOut(bool leaveOut)
        {
            if (leaveOut == _leftOut) return true;
            _leftOut = leaveOut;
            return SetWindowDisplayAffinity(_hwnd, leaveOut ? WdaExcludeFromCapture : WdaNone);
        }

        /// <summary>
        /// Whether a window has come in front that was not there when this one was last put on top. Some stay in front of any
        /// ordinary program (the Start menu, Task Manager when it is always on top): there is no use in trying each frame.
        /// </summary>
        private bool IsNewlyCovered()
        {
            var front = WindowNative.GetWindow(_hwnd, WindowNative.GwHwndPrev);
            // The limit: the order can change meanwhile, and then it could go round in circles.
            for (var i = 0; i < 100 && front != 0 && (!WindowNative.IsWindowVisible(front) || s_all.ContainsKey(front)); i++)
            {
                front = WindowNative.GetWindow(front, WindowNative.GwHwndPrev);
            }
            var isNew = front != 0 && front != _front;
            _front = front;
            return isNew;
        }

        /// <summary>Goes right above a window, or above the menu or dialog it has open.</summary>
        private void StayAbove(nint window)
        {
            var now = Environment.TickCount64;
            if (_above == window && now - _placedAt < 100) return;
            (_above, _placedAt) = (window, now);
            Hide(WindowNative.IsIconic(window) || WindowNative.Cloaked(window)); // cloaked: its virtual desktop is not the one that is shown
            if (_hidden) return;
            var top = WindowFinder.InFrontOf(window).FirstOrDefault(window);
            var next = WindowNative.GetWindow(top, WindowNative.GwHwndPrev);
            if (next == _hwnd) return;
            if (next == 0) next = ((long)WindowNative.GetWindowLongPtr(top, WindowNative.GwlExStyle) & WindowNative.WsExTopmost) != 0 ? HwndTopmost : 0;
            SetWindowPos(_hwnd, next, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }

        private void Hide(bool hide)
        {
            if (hide == _hidden) return;
            _hidden = hide;
            ShowWindow(_hwnd, hide ? 0 /* SW_HIDE */ : SwShowNoActivate);
        }

        private void EnsureSurface(Size size)
        {
            if (size == _size && _dc != 0) return;
            FreeSurface();
            _size = size;
            var screen = GetDC(0);
            _dc = CreateCompatibleDC(screen);
            ReleaseDC(0, screen);
            var info = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size.Width,
                biHeight = -size.Height, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            _bitmap = CreateDIBSection(_dc, ref info, 0, out _bits, 0, 0);
            _oldBitmap = SelectObject(_dc, _bitmap);
        }

        private void FreeSurface()
        {
            if (_dc == 0) return;
            SelectObject(_dc, _oldBitmap);
            DeleteObject(_bitmap);
            DeleteDC(_dc);
            _dc = _bitmap = _bits = 0;
        }

        public void Dispose()
        {
            FreeSurface();
            _painter.Dispose();
            s_all.TryRemove(_hwnd, out _);
            DestroyWindow(_hwnd);
        }
    }

    /// <summary>Renders one cursor frame to a straight BGRA image (for previews and checks), hotspot at (pad, pad).</summary>
    public static (byte[] Bgra, int Width, int Height, int Pad) RenderSample(CursorVisual visual, float dpiScale, double seconds = 0)
    {
        using var painter = new CursorPainter();
        var unit = CursorArt.Unit * dpiScale * (float)visual.Size;
        var (size, origin) = painter.Measure(visual, unit, dpiScale);
        var pixels = new byte[size.Width * size.Height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { painter.Paint(visual, handle.AddrOfPinnedObject(), size.Width, size.Height, origin, unit, dpiScale, seconds); }
        finally { handle.Free(); }
        return (pixels, size.Width, size.Height, origin);
    }

    /// <summary>How long drawing each of these frames in a real cursor window takes, in milliseconds (for checks).</summary>
    public static double[] MeasureFrames(IEnumerable<CursorVisual> frames, float dpiScale)
    {
        RegisterWindowClass();
        using var window = new CursorWindow();
        var watch = new System.Diagnostics.Stopwatch();
        return [.. frames.Select(frame =>
        {
            watch.Restart();
            window.Show(frame, 0, false, dpiScale);
            return watch.Elapsed.TotalMilliseconds;
        })];
    }

    /// <summary>Effective DPI of the display at a point, as a factor of 96.</summary>
    internal static float DpiScale(int x, int y)
    {
        var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, 2 /* MONITOR_DEFAULTTONEAREST */);
        return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1f;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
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
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint dst, ref POINT pos, ref SIZE size, nint src, ref POINT srcPos, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
    private static extern bool UpdateLayeredWindowMove(nint hwnd, nint dst, ref POINT pos, nint size, nint src, nint srcPos, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern nint GetProcAddress(nint module, string name);
}
