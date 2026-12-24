using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// 单独控制预览: while a 手机端 controls a window alone, a small live picture of that window in the corner of the screen,
/// with the 独立光标 on it. Dragging moves it, a click brings the window to the front, × ends the control.
/// </summary>
public sealed class WindowPreviews : IDisposable
{
    private const uint WsExNoActivateTool = 0x08000000 | 0x80 | 0x8; // no activate, tool window, topmost
    private const uint WmDestroy = 0x2, WmPaint = 0xF, WmNcHitTest = 0x84, WmMouseActivate = 0x21, WmLButtonUp = 0x202, WmMouseMove = 0x200;
    private const uint WmMouseLeave = 0x2A3, WmApp = 0x8000, WmTimer = 0x113;
    private const int Width = 336, Bar = 36, TallestPicture = 260, Margin = 20, Gap = 12;
    private static readonly Color Background = Color.FromArgb(0x1B, 0x1D, 0x24), Text = Color.FromArgb(0xE6, 0xE8, 0xF0), Hover = Color.FromArgb(0x3A, 0x3D, 0x49);

    private readonly Lock _lock = new();
    private readonly Dictionary<int, Preview> _previews = []; // by 手机端; changed on the window thread only, under the lock
    private readonly WndProc _wndProc;
    private readonly string _windowClass = $"MouseSarWindowPreview{Guid.NewGuid():N}"; // its own, as a class keeps the procedure it began with
    private readonly ManualResetEventSlim _ready = new();
    private IReadOnlyList<WindowControl> _wanted = [];
    private nint _host;
    private IDisposable? _drawing;

    public WindowPreviews()
    {
        _wndProc = OnMessage;
        var thread = new Thread(Run) { IsBackground = true, Name = "Mouse SAR window previews" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _ready.Wait();
    }

    /// <summary>The person at the PC wants this 手机端 to stop controlling its window. Raised on the window thread.</summary>
    public event Action<int>? StopRequested;

    /// <summary>The person at the PC wants to see this window. Raised on the window thread.</summary>
    public event Action<uint>? FrontRequested;

    /// <summary>Shows a preview for each of these, and no others.</summary>
    public void Show(IReadOnlyList<WindowControl> controls)
    {
        lock (_lock) _wanted = controls;
        PostMessageW(_host, WmApp, 0, 0);
    }

    /// <summary>Adds small copies of the cursors on the previewed windows, over their pictures.</summary>
    public IReadOnlyList<CursorVisual> WithCursors(IReadOnlyList<CursorVisual> visuals)
    {
        lock (_lock)
        {
            if (_previews.Count == 0) return visuals;
            var all = visuals.ToList();
            foreach (var visual in visuals)
            {
                if (!_previews.TryGetValue(visual.DeviceId, out var p) || visual.Window != p.Control.Window || p.Picture.Width <= 0) continue;
                var from = Frame((nint)visual.Window);
                if (from.Width <= 0 || IsIconic((nint)visual.Window) || !GetWindowRect(p.Handle, out var at)) continue;
                var scale = (double)p.Picture.Width / from.Width;
                all.Add(visual with
                {
                    DeviceId = -1 - visual.DeviceId, Window = 0, LeftOut = false, Label = null, Size = visual.Size * 0.6,
                    X = at.Left + p.Picture.Left + (visual.X - from.Left) * scale, Y = at.Top + p.Picture.Top + (visual.Y - from.Top) * scale,
                    BlurX = visual.BlurX * scale, BlurY = visual.BlurY * scale,
                });
            }
            return all;
        }
    }

    /// <summary>One preview window.</summary>
    private sealed class Preview(WindowControl control, nint handle, float scale)
    {
        public WindowControl Control { get; set; } = control;
        public nint Handle { get; } = handle;
        public float Scale { get; } = scale;
        public nint Thumbnail { get; set; }
        public RECT Picture { get; set; }
        public bool OverClose { get; set; }
        public int Px(int dips) => (int)Math.Round(dips * Scale);
    }

    private void Run()
    {
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandleW(null), hCursor = LoadCursorW(0, 32512 /* IDC_ARROW */), lpszClassName = _windowClass,
        };
        RegisterClassExW(ref wc);
        _host = CreateWindowExW(0, _windowClass, "", 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, wc.hInstance, 0);
        _ready.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0) DispatchMessageW(ref msg);
    }

    private nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam)
    {
        try
        {
            if (hwnd == _host && _host != 0)
            {
                if (message is WmApp or WmTimer) Update();
                if (message == WmDestroy) PostQuitMessage(0);
                return DefWindowProcW(hwnd, message, wParam, lParam);
            }
            var preview = _previews.Values.FirstOrDefault(p => p.Handle == hwnd);
            if (preview is null) return DefWindowProcW(hwnd, message, wParam, lParam);
            var (x, y) = ((int)(short)(lParam & 0xFFFF), (int)(short)((lParam >> 16) & 0xFFFF));
            switch (message)
            {
                case WmMouseActivate: return 3; // MA_NOACTIVATE
                case WmNcHitTest:
                    GetWindowRect(hwnd, out var rect);
                    return y - rect.Top < preview.Px(Bar) && x - rect.Left < rect.Width - preview.Px(Bar) ? 2 /* HTCAPTION */ : 1 /* HTCLIENT */;
                case WmMouseMove:
                    Mark(preview, y < preview.Px(Bar));
                    var track = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 2 /* TME_LEAVE */, hwndTrack = hwnd };
                    TrackMouseEvent(ref track);
                    return 0;
                case WmMouseLeave:
                    Mark(preview, false);
                    return 0;
                case WmLButtonUp:
                    if (y < preview.Px(Bar)) StopRequested?.Invoke(preview.Control.DeviceId);
                    else FrontRequested?.Invoke(preview.Control.Window);
                    return 0;
                case WmPaint:
                    Paint(preview);
                    return 0;
            }
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException)
        {
            // A preview that cannot be drawn must not take the app down.
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private static void Mark(Preview preview, bool overClose)
    {
        if (preview.OverClose == overClose) return;
        preview.OverClose = overClose;
        InvalidateRect(preview.Handle, 0, false);
    }

    private void Update()
    {
        IReadOnlyList<WindowControl> wanted;
        lock (_lock) wanted = _wanted;
        foreach (var gone in _previews.Where(p => !wanted.Any(w => w.DeviceId == p.Key && w.Window == p.Value.Control.Window)).ToList())
        {
            lock (_lock) _previews.Remove(gone.Key);
            if (gone.Value.Thumbnail != 0) DwmUnregisterThumbnail(gone.Value.Thumbnail);
            DestroyWindow(gone.Value.Handle);
        }
        foreach (var control in wanted)
        {
            if (!_previews.TryGetValue(control.DeviceId, out var preview)) preview = Open(control);
            Fit(preview);
        }
        // Looked after every so often, but only while there are any.
        if (_previews.Count > 0)
        {
            if (_drawing is null) SetTimer(_host, 1, 300, 0);
            _drawing ??= CoveredWindows.KeepDrawing();
        }
        else if (_drawing is not null)
        {
            KillTimer(_host, 1);
            _drawing.Dispose();
            _drawing = null;
        }
    }

    private Preview Open(WindowControl control)
    {
        var scale = GetDpiForSystem() / 96f;
        var handle = CreateWindowExW(WsExNoActivateTool, _windowClass, "Mouse SAR 单独控制预览", 0x80000000 /* WS_POPUP */, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);
        var round = 2; // DWMWCP_ROUND, on Windows 11
        DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
        var preview = new Preview(control, handle, scale);
        if (DwmRegisterThumbnail(handle, (nint)control.Window, out var thumbnail) == 0) preview.Thumbnail = thumbnail;
        lock (_lock) _previews[control.DeviceId] = preview;
        return preview;
    }

    /// <summary>Gives the preview the shape of its window. A new one goes to the bottom right, above the others.</summary>
    private void Fit(Preview preview)
    {
        var from = Frame((nint)preview.Control.Window);
        if (from.Width <= 0 || from.Height <= 0 || IsIconic((nint)preview.Control.Window)) return;
        var most = (Width: preview.Px(Width), Height: preview.Px(TallestPicture));
        var scale = Math.Min((double)most.Width / from.Width, (double)most.Height / from.Height);
        var (w, h) = (Math.Max(1, (int)(from.Width * scale)), Math.Max(1, (int)(from.Height * scale)));
        var bar = preview.Px(Bar);
        var picture = new RECT { Left = (most.Width - w) / 2, Top = bar, Right = (most.Width - w) / 2 + w, Bottom = bar + h };
        if (picture.Equals(preview.Picture)) return;
        var isNew = preview.Picture.Width == 0;
        GetWindowRect(preview.Handle, out var now);
        lock (_lock) preview.Picture = picture;
        if (isNew)
        {
            SystemParametersInfoW(0x30 /* SPI_GETWORKAREA */, 0, out var area, 0);
            var below = _previews.Values.Where(p => p != preview && p.Picture.Width > 0)
                .Select(p => GetWindowRect(p.Handle, out var r) ? r.Top : area.Bottom).DefaultIfEmpty(area.Bottom - preview.Px(Margin) + preview.Px(Gap)).Min();
            now = new RECT { Left = area.Right - preview.Px(Margin) - most.Width, Bottom = below - preview.Px(Gap) };
        }
        // The bottom edge stays where it is.
        SetWindowPos(preview.Handle, -1 /* HWND_TOPMOST */, now.Left, now.Bottom - bar - h, most.Width, bar + h, SwpNoActivate);
        var properties = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = 0x1 | 0x4 | 0x8, // destination, opacity, visible
            rcDestination = picture, opacity = 255, fVisible = 1,
        };
        if (preview.Thumbnail != 0) DwmUpdateThumbnailProperties(preview.Thumbnail, ref properties);
        ShowWindow(preview.Handle, 4 /* SW_SHOWNOACTIVATE */);
        InvalidateRect(preview.Handle, 0, false);
    }

    private static void Paint(Preview preview)
    {
        var dc = BeginPaint(preview.Handle, out var paint);
        try
        {
            GetWindowRect(preview.Handle, out var size);
            using var image = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Background);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                var bar = preview.Px(Bar);
                using var font = new Font("Microsoft YaHei UI", 12 * preview.Scale, GraphicsUnit.Pixel);
                using var ink = new SolidBrush(Text);
                using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
                g.DrawString($"{preview.Control.DeviceName} 正在操作：{preview.Control.Title}", font, ink,
                    new RectangleF(preview.Px(12), 0, size.Width - bar - preview.Px(16), bar), format);
                if (preview.OverClose)
                {
                    using var highlight = new SolidBrush(Hover);
                    g.FillEllipse(highlight, size.Width - bar + preview.Px(5), preview.Px(5), bar - preview.Px(10), bar - preview.Px(10));
                }
                using var pen = new Pen(Text, 1.4f * preview.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                var (cx, cy, d) = (size.Width - bar / 2f, bar / 2f, 4.5f * preview.Scale);
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx - d, cy + d, cx + d, cy - d);
            }
            using var target = Graphics.FromHdc(dc);
            target.DrawImageUnscaled(image, 0, 0);
        }
        finally
        {
            EndPaint(preview.Handle, ref paint);
        }
    }

    public void Dispose()
    {
        Show([]);
        PostMessageW(_host, 0x10 /* WM_CLOSE */, 0, 0);
    }

    private delegate nint WndProc(nint hwnd, uint message, nint wParam, nint lParam);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore, fIncUpdate;
        private readonly long _r1, _r2, _r3, _r4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize, dwFlags;
        public nint hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination, rcSource;
        public byte opacity;
        public int fVisible, fSourceClientAreaOnly;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern nint SetTimer(nint hwnd, nint id, uint ms, nint callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint hwnd, nint id);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint hwnd, out PAINTSTRUCT paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint hwnd, ref PAINTSTRUCT paint);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT track);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint parameter, out RECT value, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref DWM_THUMBNAIL_PROPERTIES properties);
}
