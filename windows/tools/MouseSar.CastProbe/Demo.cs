using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using System.Runtime.InteropServices;
using MouseSar.Platform.Cast;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

/// <summary>
/// Films a part of the screen while it moves the real mouse in it: 60 times a second where the mouse is and what it looks like
/// just then, and apart from that what is behind it. The screen of a virtual machine leaves out a picture now and then.
/// </summary>
internal static class Demo
{
    private static readonly List<(double At, byte[] Pixels)> Frames = [];
    private static readonly List<(double At, int X, int Y, int Look)> Samples = [];
    private static readonly List<(int Width, int Height, int HotX, int HotY, uint[] Pixels)> Looks = [];
    private static readonly Stopwatch Time = Stopwatch.StartNew();
    private static volatile bool _done;
    private static (double X, double Y) _at;
    private static Rectangle _area;

    public static void Run(string[] args)
    {
        SetProcessDpiAwarenessContext(-4);
        timeBeginPeriod(1);
        var n = args.Take(8).Select(int.Parse).ToArray();
        _area = new Rectangle(n[0], n[1], n[2] / 2 * 2, n[3] / 2 * 2);
        var (toggle, box) = ((X: (double)n[4], Y: (double)n[5]), (X: (double)n[6], Y: (double)n[7]));
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        _at = In(0.8, 0.85); Move();
        Thread.Sleep(500);
        var session = Capture();
        Thread.Sleep(400);
        var sampler = new Thread(Sample) { Priority = ThreadPriority.Highest };
        sampler.Start();
        Thread.Sleep(300);

        Glide(In(0.45, 0.45), 600, 0.2);
        Glide(In(0.7, 0.8), 400, -0.25);
        Glide(toggle, 650, -0.15);
        Rest(300); Click(); Rest(700);
        Console.WriteLine($"dressed at {Clock()}");
        Glide(In(0.55, 0.6), 450, 0.25);
        Round(2000);
        Rest(600);
        Glide(In(0.3, 0.55), 300, 0);
        for (var i = 0; i < 3; i++) { Glide(In(0.9, 0.6), 230, 0.05); Glide(In(0.3, 0.55), 230, 0.05); }
        Rest(900);
        Glide(box, 500, 0.2); Rest(600);
        Glide(In(0.55, 0.88), 400, -0.2); Rest(250);
        Click(); Rest(300); Click(); Rest(350);
        Glide(In(0.85, 0.3), 260, 0.1); Rest(150); Glide(In(0.35, 0.9), 260, -0.1); Rest(900);
        _done = true;
        sampler.Join();
        session.Dispose();
        Thread.Sleep(200);

        var late = Samples.Zip(Samples.Skip(1), (a, b) => b.At - a.At).ToList();
        var moving = Samples.Zip(Samples.Skip(1)).Where(p => p.First.At > 4000 && Math.Abs(p.First.X - p.Second.X) + Math.Abs(p.First.Y - p.Second.Y) > 8).ToList();
        Console.WriteLine($"{Samples.Count} pictures of {_area}, {late.Min():0.0} to {late.Max():0.0} ms apart, {late.Count(d => d > 18)} late; {Looks.Count} looks; while it moved fast {moving.Count(p => p.First.Look != p.Second.Look)} of {moving.Count} had a new look; {Frames.Count} behind it");
        using var file = new BinaryWriter(File.Create(args[8]));
        file.Write(_area.X); file.Write(_area.Y); file.Write(_area.Width); file.Write(_area.Height);
        file.Write(Samples.Count); file.Write(Looks.Count); file.Write(Frames.Count);
        foreach (var (at, x, y, look) in Samples) { file.Write(at); file.Write(x); file.Write(y); file.Write(look); }
        foreach (var (at, _) in Frames) file.Write(at);
        file.Flush();
        using var packed = new ZLibStream(file.BaseStream, CompressionLevel.Fastest);
        foreach (var (w, h, x, y, pixels) in Looks)
        {
            packed.Write(MemoryMarshal.AsBytes<int>(new[] { w, h, x, y }));
            packed.Write(MemoryMarshal.AsBytes<uint>(pixels));
        }
        foreach (var (_, pixels) in Frames) packed.Write(pixels);
    }

    private static void Sample()
    {
        var start = Time.Elapsed.TotalMilliseconds;
        byte[] last = [];
        for (var i = 0; !_done; i++)
        {
            var due = start + i * 1000 / 60.0;
            while (Time.Elapsed.TotalMilliseconds is var now && now < due)
                if (due - now > 2) Thread.Sleep(1);
            var at = Time.Elapsed.TotalMilliseconds;
            var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (!GetCursorInfo(ref info)) continue;
            var copy = CopyIcon(info.hCursor);
            if (copy == 0 || !GetIconInfo(copy, out var icon) || icon.hbmColor == 0) { Samples.Add((at, info.x, info.y, Looks.Count - 1)); continue; }
            GetObjectW(icon.hbmColor, Marshal.SizeOf<BITMAP>(), out var bitmap);
            var header = new BITMAPINFOHEADER { biSize = 40, biWidth = bitmap.bmWidth, biHeight = -bitmap.bmHeight, biPlanes = 1, biBitCount = 32 };
            var pixels = new uint[bitmap.bmWidth * bitmap.bmHeight];
            var dc = GetDC(0);
            GetDIBits(dc, icon.hbmColor, 0, (uint)bitmap.bmHeight, pixels, ref header, 0);
            ReleaseDC(0, dc);
            DeleteObject(icon.hbmColor); DeleteObject(icon.hbmMask); DestroyIcon(copy);
            if (Looks.Count == 0 || Looks[^1] is var l && (l.Width != bitmap.bmWidth || l.HotX != icon.xHotspot || l.HotY != icon.yHotspot || !l.Pixels.AsSpan().SequenceEqual(pixels)))
                Looks.Add((bitmap.bmWidth, bitmap.bmHeight, icon.xHotspot, icon.yHotspot, pixels));
            Samples.Add((at, info.x, info.y, Looks.Count - 1));
        }
    }

    private static string Clock() => $"{Time.Elapsed.TotalMilliseconds:0} ms";

    private static (double X, double Y) In(double x, double y) => (_area.X + _area.Width * x, _area.Y + _area.Height * y);

    /// <summary>As a hand does it: speeds up and slows down evenly, on a slight arc.</summary>
    private static void Glide((double X, double Y) to, int ms, double bend)
    {
        var from = _at;
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        For(ms, t =>
        {
            var s = t * t * t * (10 - 15 * t + 6 * t * t);
            var side = Math.Sin(Math.PI * s) * bend;
            _at = (from.X + dx * s - dy * side, from.Y + dy * s + dx * side);
        });
    }

    private static void Round(int ms)
    {
        var from = _at;
        var (w, h) = (_area.Width * 0.24, _area.Height * 0.24);
        For(ms, t =>
        {
            var s = (t - Math.Sin(2 * Math.PI * t) / (2 * Math.PI)) * 2 * Math.PI * 2; // twice round, an eight
            _at = (from.X + w * Math.Sin(s), from.Y + h * Math.Sin(2 * s) / 1.6);
        });
    }

    private static void Rest(int ms) => Thread.Sleep(ms);

    private static void Click()
    {
        mouse_event(2, 0, 0, 0, 0); Thread.Sleep(70); mouse_event(4, 0, 0, 0, 0);
    }

    private static void For(int ms, Action<double> step)
    {
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(1)) { step(clock.Elapsed.TotalMilliseconds / ms); Move(); }
        step(1); Move();
    }

    private static void Move()
    {
        var (x, y) = ((int)Math.Round(_at.X), (int)Math.Round(_at.Y));
        mouse_event(0x8001, (x * 65536 + 32768) / GetSystemMetrics(0), (y * 65536 + 32768) / GetSystemMetrics(1), 0, 0);
    }

    private static IDisposable Capture()
    {
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out ID3D11Device? device, out ID3D11DeviceContext? context).CheckError();
        using var dxgi = device!.QueryInterface<IDXGIDevice>();
        var item = CaptureInterop.ItemForMonitor(MonitorFromPoint(_area.Location, 2));
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(CaptureInterop.WinRtDevice(dxgi.NativePointer), DirectXPixelFormat.B8G8R8A8UIntNormalized, 4, item.Size);
        var staging = device.CreateTexture2D(new Texture2DDescription { Width = (uint)_area.Width, Height = (uint)_area.Height, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
        pool.FrameArrived += (p, _) =>
        {
            lock (staging)
            {
                using var frame = p.TryGetNextFrame();
                if (frame is null) return;
                using var texture = new ID3D11Texture2D(CaptureInterop.Texture(frame));
                context!.CopySubresourceRegion(staging, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(_area.Left, _area.Top, 0, _area.Right, _area.Bottom, 1));
                var map = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                var pixels = GC.AllocateUninitializedArray<byte>(_area.Width * _area.Height * 4);
                unsafe { for (var y = 0; y < _area.Height; y++) new ReadOnlySpan<byte>((byte*)map.DataPointer + y * map.RowPitch, _area.Width * 4).CopyTo(pixels.AsSpan(y * _area.Width * 4)); }
                context.Unmap(staging, 0);
                lock (Frames) if (Frames.Count == 0 || !Frames[^1].Pixels.AsSpan().SequenceEqual(pixels)) Frames.Add((Time.Elapsed.TotalMilliseconds, pixels));
            }
        };
        var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        CaptureInterop.HideBorder(session);
        CaptureInterop.TakeEveryPicture(session);
        session.StartCapture();
        return session;
    }

    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize, flags; public nint hCursor; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public int fIcon, xHotspot, yHotspot; public nint hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public ushort biPlanes, biBitCount; public int biCompression, biSizeImage, a, b, c, d, colors; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern nint CopyIcon(nint icon);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint handle, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint first, uint lines, [Out] uint[] pixels, ref BITMAPINFOHEADER header, uint usage);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(nint context);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point at, uint flags);
}
