using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

internal static class DressLook
{
    private const uint Magenta = 0xFFFF00FF, Green = 0xFF00FF00;
    private const int Arrow = 32512, IBeam = 32513;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly List<(TimeSpan At, int Magenta, int Green, int Other, Rectangle Box, uint Sample)> Frames = [];
    private static (int X, int Y) _at;
    private static uint[] _last = [];

    public static void Run()
    {
        Say($"{Environment.OSVersion.Version} cursor {GetSystemMetrics(13)}x{GetSystemMetrics(14)} dpi {GetDpiForSystem()} base {Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", "none")}");
        Form? form = null;
        using var shown = new ManualResetEventSlim();
        var ui = new Thread(() =>
        {
            form = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 800, 560), BackColor = Color.Gray, ShowInTaskbar = false, TopMost = true };
            form.Shown += (_, _) => shown.Set();
            Application.Run(form);
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        shown.Wait();
        form!.Invoke(() => SetWindowPos(form.Handle, -1, 0, 0, 0, 0, 0x13));
        _at = (500, 380);
        SetCursorPos(_at.X, _at.Y);
        mouse_event(1, 1, 0, 0, 0); mouse_event(1, -1, 0, 0, 0);
        Thread.Sleep(300);
        GetCursorPos(out var p); _at = (p.X, p.Y);
        Info("moved");
        var originals = SystemCursor.Standard.ToDictionary(c => c.Key, c => SystemCursorCopier.Pixels(c.Key)!.Value);
        using var capture = Capture();
        Thread.Sleep(500);
        Say($"capture {Frames.Count} frames, last {(Frames.Count > 0 ? Frames[^1].ToString() : "")}");

        foreach (var id in new[] { 32512, 32513, 32514, 32515, 32516, 32631, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651, 32671, 32672 })
        {
            var before = LoadCursorW(0, id);
            var ok = SetSystemCursor(Make(96, Magenta, 48), id);
            var error = Marshal.GetLastPInvokeError();
            var after = LoadCursorW(0, id);
            var size = SystemCursorCopier.Pixels(after);
            Say($"set {id}: {ok} {(ok ? "" : error)} handle {before:X} -> {after:X}, now {size?.Width}x{size?.Height} hot {size?.HotX} first {size?.Argb[0]:X}");
        }
        Info("all set");
        Until("magenta", f => f.Magenta > 100);
        for (var i = 0; i < 6; i++)
        {
            var green = i % 2 == 0;
            Mark(); SetSystemCursor(Make(96, green ? Green : Magenta, 48), Arrow);
            Until(green ? "at rest to green" : "at rest to magenta", f => green ? f.Green > 100 && f.Magenta == 0 : f.Magenta > 100 && f.Green == 0);
            Thread.Sleep(200);
        }
        foreach (var size in new[] { 32, 64, 128, 180, 256, 300, 360 })
        {
            Mark(); var ok = SetSystemCursor(Make(size, Green, size / 2), Arrow);
            Until($"size {size} ({ok})", f => f.Green > 100 && f.Box.Width != 96);
            Thread.Sleep(200);
            Say($"   then {(Frames.Count > 0 ? Frames[^1].ToString() : "")} mouse {_at}");
        }
        foreach (var color in new[] { 0x80FF00FFu, 0x80800080u })
        {
            Mark(); SetSystemCursor(Make(96, color, 48), Arrow);
            Thread.Sleep(400);
            Say($"alpha {color:X}: on gray 808080 it is {_last[200 * 400 + 200]:X}");
        }
        form.Invoke(() => form.Cursor = Cursors.IBeam);
        Mark(); SetSystemCursor(Make(96, Green, 48), IBeam);
        mouse_event(1, 1, 0, 0, 0); mouse_event(1, -1, 0, 0, 0);
        Until("the text cursor", f => f.Green > 100);
        Info("text cursor");
        form.Invoke(() => form.Cursor = Cursors.Arrow);
        mouse_event(1, 1, 0, 0, 0); mouse_event(1, -1, 0, 0, 0);
        Thread.Sleep(300);

        foreach (var (size, moving) in new[] { (180, false), (180, true), (256, true) })
        {
            var (gdi, user) = (GetGuiResources(-1, 0), GetGuiResources(-1, 1));
            var took = new List<double>(); var made = new List<double>();
            Mark();
            for (var i = 0; i < 300; i++)
            {
                DwmFlush();
                if (moving) SetCursorPos(500 + (int)(60 * Math.Cos(i * 0.1)), 380 + (int)(60 * Math.Sin(i * 0.1)));
                var t = Clock.Elapsed;
                var cursor = Make(size, i % 2 == 0 ? Green : Magenta, size / 2);
                made.Add((Clock.Elapsed - t).TotalMilliseconds); t = Clock.Elapsed;
                SetSystemCursor(cursor, Arrow);
                took.Add((Clock.Elapsed - t).TotalMilliseconds);
            }
            List<(TimeSpan At, int Magenta, int Green, int Other, Rectangle Box, uint Sample)> seen;
            lock (Frames) seen = [.. Frames];
            made.Sort(); took.Sort();
            var flips = seen.Zip(seen.Skip(1), (a, b) => (a.Green > 100) != (b.Green > 100)).Count(x => x);
            Say($"swapping {size} {(moving ? "moving" : "at rest")}: made in {made[150]:0.00} (95% {made[285]:0.00}), set in {took[150]:0.00} (95% {took[285]:0.00}, worst {took[^1]:0.00}) ms; {seen.Count} pictures, without a cursor {seen.Count(f => f.Green + f.Magenta < 100)}, both {seen.Count(f => f.Green > 100 && f.Magenta > 100)}, changes {flips}; gdi {gdi}->{GetGuiResources(-1, 0)} user {user}->{GetGuiResources(-1, 1)}");
        }
        SetCursorPos(500, 380);
        Say($"hide {SystemCursor.Show(false)}"); Thread.Sleep(200); Info("hidden"); Say($"   {Frames[^1]}");
        form.Invoke(() => form.Cursor = Cursors.IBeam); mouse_event(1, 1, 0, 0, 0); Thread.Sleep(200); Info("hidden, moved, text");
        Say($"show {SystemCursor.Show(true)}"); Thread.Sleep(200); Info("shown"); Say($"   {Frames[^1]}");
        form.Invoke(() => form.Cursor = Cursors.Arrow); mouse_event(1, -1, 0, 0, 0); Thread.Sleep(200);

        Dpi(125); Dpi(100);

        Mark();
        Say($"restore {SystemParametersInfoW(0x57, 0, 0, 0)}");
        Until("restored", f => f.Green + f.Magenta == 0);
        Info("restored");
        foreach (var (handle, was) in originals)
        {
            var now = SystemCursorCopier.Pixels(handle);
            if (now is not { } n || !n.Argb.SequenceEqual(was.Argb) || (n.HotX, n.HotY) != (was.HotX, was.HotY)) Say($"   {SystemCursor.Standard[handle]} is not as before: {now?.Width}x{now?.Height}, was {was.Width}x{was.Height}");
        }
        form.Invoke(form.Close);
    }

    private static void Dpi(int percent)
    {
        try
        {
            var path = new byte[72 * 4]; var mode = new byte[64 * 8]; uint np = 4, nm = 8;
            var r = QueryDisplayConfig(2, ref np, path, ref nm, mode, 0);
            if (r != 0 || np == 0) { Say($"dpi: no paths {r}"); return; }
            var get = new byte[32];
            BitConverter.TryWriteBytes(get.AsSpan(0), -3); BitConverter.TryWriteBytes(get.AsSpan(4), 32);
            path.AsSpan(0, 12).CopyTo(get.AsSpan(8)); // adapter and source of the first path
            r = DisplayConfigGetDeviceInfo(get);
            var (min, cur, max) = (BitConverter.ToInt32(get, 20), BitConverter.ToInt32(get, 24), BitConverter.ToInt32(get, 28));
            Say($"dpi get {r}: {min} {cur} {max}");
            var set = new byte[24];
            BitConverter.TryWriteBytes(set.AsSpan(0), -4); BitConverter.TryWriteBytes(set.AsSpan(4), 24);
            path.AsSpan(0, 12).CopyTo(set.AsSpan(8));
            BitConverter.TryWriteBytes(set.AsSpan(20), min + (percent == 100 ? 0 : 1));
            r = DisplayConfigSetDeviceInfo(set);
            Thread.Sleep(1500);
            mouse_event(1, 1, 0, 0, 0); mouse_event(1, -1, 0, 0, 0);
            Mark(); SetSystemCursor(Make(96, Green, 48), Arrow);
            Thread.Sleep(500);
            GetDpiForMonitor(MonitorFromPoint(new Point(500, 380), 2), 0, out var x, out _);
            Say($"dpi {percent}: set {r}, display now {x}, system {GetDpiForSystem()}; a cursor of 96 is {(Frames.Count > 0 ? Frames[^1].ToString() : "nothing")}");
        }
        catch (Exception e) { Say($"dpi: {e.Message}"); }
    }

    private static void Info(string when)
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        var ok = GetCursorInfo(ref info);
        Say($"info {when}: {ok} flags {info.flags} cursor {info.hCursor:X} at {info.X},{info.Y}; arrow is {LoadCursorW(0, Arrow):X}, style {SystemCursor.CurrentStyle()}");
    }

    private static TimeSpan _marked;
    private static void Mark() { lock (Frames) Frames.Clear(); _marked = Clock.Elapsed; }

    private static void Until(string what, Func<(TimeSpan At, int Magenta, int Green, int Other, Rectangle Box, uint Sample), bool> good)
    {
        var end = Clock.Elapsed + TimeSpan.FromSeconds(1.5);
        while (Clock.Elapsed < end)
        {
            lock (Frames)
            {
                var found = Frames.FindIndex(f => good(f));
                if (found >= 0) { Say($"{what}: after {(Frames[found].At - _marked).TotalMilliseconds:0} ms, {Frames[found]}"); return; }
            }
            Thread.Sleep(2);
        }
        Say($"{what}: NEVER; {(Frames.Count > 0 ? Frames[^1].ToString() : "no pictures")}");
    }

    private static void Say(string text) => Console.WriteLine("DRESS " + text);

    private static unsafe nint Make(int size, uint argb, int hot)
    {
        var header = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = size, biHeight = -size, biPlanes = 1, biBitCount = 32 };
        var color = CreateDIBSection(0, ref header, 0, out var bits, 0, 0);
        new Span<uint>((void*)bits, size * size).Fill(argb);
        var mask = CreateBitmap(size, size, 1, 1, new byte[(size + 15) / 16 * 2 * size]);
        var icon = new ICONINFO { fIcon = 0, xHotspot = hot, yHotspot = hot, hbmMask = mask, hbmColor = color };
        var cursor = CreateIconIndirect(ref icon);
        DeleteObject(color); DeleteObject(mask);
        return cursor;
    }

    private static IDisposable Capture()
    {
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out ID3D11Device? device, out ID3D11DeviceContext? context).CheckError();
        using var dxgi = device!.QueryInterface<IDXGIDevice>();
        var winrt = CaptureInterop.WinRtDevice(dxgi.NativePointer);
        var item = CaptureInterop.ItemForMonitor(MonitorFromPoint(new Point(500, 380), 2));
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrt, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, item.Size);
        var staging = device.CreateTexture2D(new Texture2DDescription { Width = 400, Height = 400, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
        pool.FrameArrived += (p, _) =>
        {
            using var frame = p.TryGetNextFrame();
            if (frame is null) return;
            using var texture = new ID3D11Texture2D(CaptureInterop.Texture(frame));
            lock (staging)
            {
                context!.CopySubresourceRegion(staging, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(300, 180, 0, 700, 580, 1));
                var map = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                var pixels = new uint[400 * 400];
                unsafe { for (var y = 0; y < 400; y++) new ReadOnlySpan<uint>((byte*)map.DataPointer + y * map.RowPitch, 400).CopyTo(pixels.AsSpan(y * 400)); }
                context.Unmap(staging, 0);
                int magenta = 0, green = 0, other = 0, l = 999, t = 999, r = -1, b = -1;
                for (var i = 0; i < pixels.Length; i++)
                {
                    var c = pixels[i] & 0xFFFFFF;
                    if (c == 0x808080) continue;
                    if (c == 0xFF00FF) magenta++; else if (c == 0x00FF00) green++; else other++;
                    l = Math.Min(l, i % 400); r = Math.Max(r, i % 400); t = Math.Min(t, i / 400); b = Math.Max(b, i / 400);
                }
                _last = pixels;
                lock (Frames) Frames.Add((Clock.Elapsed, magenta, green, other, r < 0 ? default : Rectangle.FromLTRB(300 + l, 180 + t, 301 + r, 181 + b), pixels[200 * 400 + 200]));
            }
        };
        var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = true;
        CaptureInterop.HideBorder(session);
        CaptureInterop.TakeEveryPicture(session);
        session.StartCapture();
        return session;
    }

    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize, flags; public nint hCursor; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public int fIcon, xHotspot, yHotspot; public nint hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int a, b; public uint c, d; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetSystemCursor(nint cursor, int id);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref ICONINFO icon);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point at);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint a, nint b, uint c);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint kind);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point at, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, nint topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte[] packet);
    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(byte[] packet);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
