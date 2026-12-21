using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// 独立光标渲染器: draws every 独立光标 the 会话核心 reports, once per display refresh. Each cursor gets its own small
/// window: layered (per-pixel alpha via UpdateLayeredWindow), topmost, click-through and never activated, so the
/// person at the PC keeps using their own mouse and keyboard. The renderer only draws; all state comes from
/// <c>frame</c>.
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

    private readonly Func<IReadOnlyList<CursorVisual>> _frame;
    private readonly Thread _thread;
    private readonly Dictionary<int, CursorWindow> _windows = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private volatile bool _stop;

    public CursorOverlay(Func<IReadOnlyList<CursorVisual>> frame)
    {
        _frame = frame;
        _thread = new Thread(Run) { IsBackground = true, Name = "Mouse SAR cursor overlay" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void Run()
    {
        RegisterWindowClass();
        var lastTopmost = TimeSpan.Zero;
        while (!_stop)
        {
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

            if (visuals.Count == 0) Thread.Sleep(50);
            else if (DwmFlush() < 0) Thread.Sleep(16); // wait for the next display refresh
        }
        foreach (var window in _windows.Values) window.Dispose();
        _windows.Clear();
    }

    public void Dispose()
    {
        _stop = true;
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
        private readonly nint _hwnd;
        private nint _dc;
        private nint _bitmap;
        private nint _oldBitmap;
        private nint _bits;
        private Size _size;
        private int _pad;
        private object? _drawnKey;

        public CursorWindow()
        {
            _hwnd = CreateWindowExW(WsExLayered | WsExTransparent | WsExTopmost | WsExToolWindow | WsExNoActivate,
                ClassName, "Mouse SAR 独立光标", WsPopup, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);
            ShowWindow(_hwnd, SwShowNoActivate);
        }

        public void Show(CursorVisual v, double seconds, bool reassertTopmost)
        {
            var scale = DpiScale((int)Math.Round(v.X), (int)Math.Round(v.Y));
            var unit = CursorArt.Unit * scale;
            var pad = (int)Math.Max(4 * unit, 100 * scale);
            var size = new Size(pad * 2 + (int)(12 * unit), pad * 2 + (int)(2 * unit));
            var animated = v.Style is CursorStyle.Wait or CursorStyle.AppStarting;
            var key = (v.Style, v.Scale, v.BlurX, v.BlurY, v.EdgeRgb, v.GlowRgb, v.GlowStrength, v.Label, scale);
            var position = new POINT { X = (int)Math.Round(v.X) - pad, Y = (int)Math.Round(v.Y) - pad };

            if (size != _size || animated || !Equals(key, _drawnKey))
            {
                EnsureSurface(size);
                _pad = pad;
                Draw(v, unit, scale, seconds);
                _drawnKey = key;
                var screen = GetDC(0);
                var source = new POINT();
                var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
                var sz = new SIZE { cx = size.Width, cy = size.Height };
                UpdateLayeredWindow(_hwnd, screen, ref position, ref sz, _dc, ref source, 0, ref blend, UlwAlpha);
                ReleaseDC(0, screen);
            }
            else
            {
                // Only moved: no need to redraw.
                var blend = new BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindowMove(_hwnd, 0, ref position, 0, 0, 0, 0, ref blend, UlwAlpha);
            }
            if (reassertTopmost) SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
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

        private void Draw(CursorVisual v, float unit, float dpiScale, double seconds)
        {
            using var canvas = new Bitmap(_size.Width, _size.Height, _size.Width * 4, PixelFormat.Format32bppPArgb, _bits);
            using var g = Graphics.FromImage(canvas);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var edge = Rgb(v.EdgeRgb);
            var glow = Rgb(v.GlowRgb);
            var strength = Math.Clamp(v.GlowStrength, 0, 100) / 100f;

            using var shape = CursorArt.Shape(v.Style, seconds);
            using var badge = CursorArt.Badge(v.Style, seconds);

            // Motion blur: fading copies trailing behind the direction of travel.
            const int trail = 4;
            for (var i = trail; i >= 1; i--)
            {
                var k = i / (float)trail;
                var state = g.Save();
                g.TranslateTransform(_pad - (float)v.BlurX * k, _pad - (float)v.BlurY * k);
                g.ScaleTransform(unit * (float)v.Scale, unit * (float)v.Scale);
                using var fill = new SolidBrush(Color.FromArgb((int)(70 * (1 - k * 0.8f)), Color.Black));
                g.FillPath(fill, shape);
                g.Restore(state);
            }

            var main = g.Save();
            g.TranslateTransform(_pad, _pad);
            g.ScaleTransform(unit * (float)v.Scale, unit * (float)v.Scale);
            foreach (var (width, alpha) in new[] { (0.30f, 0.16f), (0.20f, 0.26f), (0.12f, 0.40f) })
            {
                using var halo = new Pen(Color.FromArgb((int)(255 * alpha * strength), glow), width) { LineJoin = LineJoin.Round };
                g.DrawPath(halo, shape);
                if (badge is not null) g.DrawPath(halo, badge);
            }
            using (var black = new SolidBrush(Color.Black))
            using (var outline = new Pen(edge, 0.075f) { LineJoin = LineJoin.Round })
            {
                g.FillPath(black, shape);
                g.DrawPath(outline, shape);
                if (badge is not null)
                {
                    g.FillPath(black, badge);
                    g.DrawPath(outline, badge);
                }
            }
            if (CursorArt.Spinner(v.Style, seconds) is { } spinner)
            {
                using var arc = new Pen(glow.A == 0 ? edge : Color.FromArgb(255, glow), 0.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, spinner.Ring, spinner.Start, 100);
            }
            g.Restore(main);

            if (v.Label is { Length: > 0 } label) DrawLabel(g, label, unit, dpiScale, glow, strength);
        }

        private void DrawLabel(Graphics g, string label, float unit, float dpiScale, Color glow, float strength)
        {
            using var font = new Font("Microsoft YaHei UI", 9f * dpiScale, FontStyle.Regular, GraphicsUnit.Point);
            var text = g.MeasureString(label, font);
            var x = _pad + 0.62f * unit;
            var y = _pad + 0.92f * unit;
            var rect = new RectangleF(x, y, text.Width + 12 * dpiScale, text.Height + 4 * dpiScale);
            using var pill = new GraphicsPath();
            var r = rect.Height;
            pill.AddArc(rect.X, rect.Y, r, r, 90, 180);
            pill.AddArc(rect.Right - r, rect.Y, r, r, 270, 180);
            pill.CloseFigure();
            using var background = new SolidBrush(Color.FromArgb(200, 20, 20, 20));
            using var border = new Pen(Color.FromArgb((int)(255 * Math.Max(0.35f, strength)), glow), 1.2f * dpiScale);
            using var white = new SolidBrush(Color.White);
            g.FillPath(background, pill);
            g.DrawPath(border, pill);
            g.DrawString(label, font, white, x + 6 * dpiScale, y + 2 * dpiScale);
        }

        private static Color Rgb(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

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
            DestroyWindow(_hwnd);
        }
    }

    /// <summary>Effective DPI of the display at a point, as a factor of 96.</summary>
    private static float DpiScale(int x, int y)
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
