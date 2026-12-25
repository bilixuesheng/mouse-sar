using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Windowing;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace MouseSar.Platform.Cast;

/// <summary>
/// 屏幕采集与编码 for one 投屏: captures a display or a single window with Windows.Graphics.Capture (cursor included), scales and converts
/// each frame to NV12 on the GPU with the D3D11 video processor, and encodes it to H.264. The compatible way does the
/// conversion on the CPU and encodes with Microsoft's software encoder instead. The screen only yields a frame when it
/// changes; while it does not, the last one is sent again now and then, or it would wait inside encoders and decoders
/// that release a frame only when another follows. When the encoder, the network or the 手机端 falls behind, the next
/// frame encoded is the newest one: until one is wanted, nothing is done with those that come but to keep the last. Nor
/// with one that looks just like the last (<see cref="PictureComparer"/>).
///
/// A window is captured whatever covers it, but by itself: <see cref="WindowExtras"/> draws its menus and the 独立光标 on.
/// </summary>
public sealed class ScreenCaster : ICaster
{
    /// <summary>Converted frames in flight; hardware encoders keep a few while they work on them.</summary>
    private const int RingSize = 6;

    /// <summary>Captured pictures: the newest one is kept here, and the next two can come meanwhile.</summary>
    private const int PoolSize = 3;

    private static readonly TimeSpan RepeatAfter = TimeSpan.FromMilliseconds(100);

    /// <summary>After that many repeats no decoder has anything left to show: then only as often as shows that the cast goes on.</summary>
    private const int EnoughRepeats = 12;

    private static readonly TimeSpan RestingRepeat = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The first repeats come at once: a decoder may hold a picture back until one or two more follow, and what the user
    /// waits for (a letter typed, a menu opened) is often a single change.
    /// </summary>
    private const int QuickRepeats = 2;

    /// <summary>
    /// How many more come at once while each still makes the picture clearer: no single one may take long to arrive, so
    /// when the whole screen changes the first is coarse (see <see cref="H264Encoder"/>).
    /// </summary>
    private const int SharpeningRepeats = 30;

    /// <summary>How often to look whether the 手机端 has caught up.</summary>
    private static readonly TimeSpan CatchUpCheck = TimeSpan.FromMilliseconds(2);

    /// <summary>How long a window must keep a new size before the picture follows: it changes all the time while being resized.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(300);

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VideoDevice? _videoDevice;
    private readonly ID3D11VideoContext? _videoContext;
    private readonly Nv12Converter _converter = new();
    private ID3D11Texture2D? _staging;

    /// <summary>Looks for pictures that are the same as the last; on the processor with room for another picture to look at.</summary>
    private PictureComparer? _comparer;
    private ID3D11Texture2D? _compared;

    /// <summary>How many different ones came since the last that was the same.</summary>
    private int _different;

    /// <summary>After that many different ones in a row the screen is in motion: then only one in so many is looked at.</summary>
    private const int InMotion = 4, LookedAtInMotion = 8;
    private readonly IDirect3DDevice _winRtDevice;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _framePool;
    private readonly GraphicsCaptureSession _session;
    private (int Width, int Height) _poolSize;
    private readonly H264Encoder _encoder;
    private readonly int _width;
    private readonly int _height;
    private readonly FramePace _pace;
    private readonly TimeSpan _quickRepeat;
    private readonly ID3D11Texture2D[] _ring = new ID3D11Texture2D[RingSize];
    private readonly ID3D11VideoProcessorOutputView?[] _ringViews = new ID3D11VideoProcessorOutputView?[RingSize];
    private ID3D11Texture2D? _copy;
    private ID3D11VideoProcessorInputView? _copyView;
    private (int Width, int Height) _contentSize;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private Thread? _encoderThread;
    private Func<bool> _ready = () => true;
    private IDisposable? _timing;
    // A plain object, not System.Threading.Lock: frames are handed over with Monitor.Wait/PulseAll, which need the
    // Monitor that `lock` only takes on ordinary objects.
    private readonly object _frameLock = new();
    private ID3D11VideoProcessorEnumerator? _processorEnumerator;
    private ID3D11VideoProcessor? _processor;
    private (int Width, int Height) _inputSize;

    /// <summary>The newest picture of the screen, still the capture's own: it gets it back when the next one comes.</summary>
    private Captured? _newest;

    /// <summary>When that appeared, or what is on top of it changed.</summary>
    private TimeSpan _newestShown;

    /// <summary>It has not been sent like that yet.</summary>
    private bool _waiting;

    /// <summary>The converted frame that was sent last.</summary>
    private int? _slot;
    private TimeSpan? _lastShown;
    private TimeSpan _lastSentAt;
    private int _repeats;

    /// <summary>The last picture still had much to add, more than <see cref="_much"/> bytes.</summary>
    private bool _sharpening;

    /// <summary>Half of what a picture may take when every one takes the same.</summary>
    private volatile int _much;
    private byte[]? _cpuFrame;
    private bool _conversionChecked;

    // Only for a window: what goes on top of it, and since when it has had another size.
    private readonly nint _window;
    private readonly WindowExtras? _extras;
    private IReadOnlyList<WindowExtras.Picture> _onTop = [];
    private Thread? _extrasThread;
    private IDisposable? _drawing;
    private ID3D11Texture2D? _patch;
    private (int Width, int Height) _expectedSize;
    private (int Width, int Height, TimeSpan Since)? _otherSize;

    /// <summary>Captures a display.</summary>
    /// <param name="monitor">HMONITOR of the display.</param>
    /// <param name="spec">Encoded size (even), rate, and whether to stay clear of the graphics driver.</param>
    public ScreenCaster(nint monitor, CastSpec spec) : this(monitor, 0, null, spec) { }

    /// <summary>Captures a window, with the cursors that are on it.</summary>
    public ScreenCaster(nint window, Func<IReadOnlyList<CursorVisual>> cursors, CastSpec spec)
        : this(MonitorFromWindow(window, 2 /* MONITOR_DEFAULTTONEAREST */), window, new WindowExtras(window, cursors), spec) { }

    private ScreenCaster(nint monitor, nint window, WindowExtras? extras, CastSpec spec)
    {
        _window = window;
        _extras = extras;
        _expectedSize = (spec.Target.Width, spec.Target.Height);
        _width = spec.Width;
        _height = spec.Height;
        _pace = new FramePace(Displays.RefreshRate(monitor), spec.Fps);
        _quickRepeat = TimeSpan.FromSeconds(1.2 / Math.Min(_pace.Rate, spec.Fps)); // later than the next change would come
        var (adapter, vendor, card) = PickAdapter(monitor, spec.Compatible);
        using (adapter)
        {
            var driver = adapter is null ? DriverType.Hardware : DriverType.Unknown;
            FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1];
            if (D3D11.D3D11CreateDevice(adapter, driver, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, levels,
                    out ID3D11Device device, out ID3D11DeviceContext context).Failure)
            {
                D3D11.D3D11CreateDevice(adapter, driver, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
            }
            _device = device;
            _context = context;
        }
        using (var multithread = _device.QueryInterface<ID3D11Multithread>()) multithread.SetMultithreadProtected(true);
        try
        {
            if (!spec.Compatible)
            {
                _videoDevice = _device.QueryInterface<ID3D11VideoDevice>();
                _videoContext = _context.QueryInterface<ID3D11VideoContext>();
                for (var i = 0; i < RingSize; i++) _ring[i] = CreateNv12(_width, _height);
            }
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            // No video processor on this device: scale and convert on the CPU, encode in software.
            _videoDevice = null;
            _videoContext = null;
        }
        if (_videoDevice is null) _cpuFrame = new byte[_width * _height * 3 / 2];
        else if (extras is null) _comparer = PictureComparer.Create(_device, _context);

        _encoder = new H264Encoder(_device, vendor, _width, _height, _pace.Rate, spec.BitrateKbps, allowHardware: _videoDevice is not null);
        _much = MuchAt(spec.BitrateKbps);
        Description = $"{(_encoder.IsHardware ? "硬件编码" : "软件编码")}，{(_videoDevice is null ? "CPU" : "GPU")} 转换，{card}，最多 {_pace.Rate} fps";

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        {
            // Ahead of a game that keeps the graphics card busy; without it the picture stutters just then.
            try { dxgiDevice.SetGPUThreadPriority(7); }
            catch (SharpGen.Runtime.SharpGenException) { /* then at the usual one */ }
            _winRtDevice = CaptureInterop.WinRtDevice(dxgiDevice.NativePointer);
            _item = window != 0 ? CaptureInterop.ItemForWindow(window) : CaptureInterop.ItemForMonitor(monitor);
            _poolSize = (_item.Size.Width, _item.Size.Height);
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, PoolSize, _item.Size);
        }
        _framePool.FrameArrived += OnFrameArrived;
        _session = _framePool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = spec.SystemCursor && window == 0; // a controlled window has a cursor of its own
        CaptureInterop.HideBorder(_session);
        CaptureInterop.TakeEveryPicture(_session);
    }

    public string Description { get; }

    public void Start(Action<byte[], bool, long> output, Func<bool> ready)
    {
        _ready = ready;
        _timing = PreciseTiming.Hold();
        _encoderThread = new Thread(() =>
        {
            try
            {
                _encoder.Run(NextFrame, (data, key, time) =>
                {
                    output(data, key, time / 10);
                    lock (_frameLock)
                    {
                        _sharpening = data.Length > _much;
                        if (_sharpening) System.Threading.Monitor.PulseAll(_frameLock);
                    }
                }, _stop.Token);
            }
            catch (Exception e) when (!_stop.IsCancellationRequested) { Failed?.Invoke(e); }
            catch (Exception) { /* stopping */ }
        })
        {
            IsBackground = true,
            Name = "Mouse SAR encoder",
            Priority = ThreadPriority.AboveNormal,
        };
        _encoderThread.Start();
        if (_window != 0) _drawing = CoveredWindows.KeepDrawing();
        _session.StartCapture();
        if (_extras is null) return;
        _extrasThread = new Thread(WatchExtras) { IsBackground = true, Name = "Mouse SAR window extras" };
        _extrasThread.Start();
    }

    /// <summary>SPS/PPS the encoder reported in its media type, if any (some only send them there).</summary>
    public byte[]? SequenceHeader => _encoder.SequenceHeader();

    public event Action<Exception>? Failed;

    public event Action<int, int>? Resized;

    public void SetBitrate(int kbps)
    {
        _much = MuchAt(kbps);
        _encoder.SetBitrate(kbps);
    }

    private int MuchAt(int kbps) => kbps * 1000 / 8 / _pace.Rate / 2;

    public void RequestKeyframe() => _encoder.RequestKeyframe();

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object _)
    {
        try
        {
            ProcessFrame(pool);
        }
        catch (Exception e) when (!_stop.IsCancellationRequested)
        {
            _stop.Cancel();
            Failed?.Invoke(e);
        }
        catch (Exception)
        {
            // Stopping: frames still in flight may hit disposed objects.
        }
    }

    private void ProcessFrame(Direct3D11CaptureFramePool pool)
    {
        var frame = pool.TryGetNextFrame();
        if (frame is null) return;
        Captured? unneeded = new Captured(frame, new ID3D11Texture2D(CaptureInterop.Texture(frame)), (frame.ContentSize.Width, frame.ContentSize.Height));
        try
        {
            var size = unneeded.Size;
            if (_stop.IsCancellationRequested || size.Width <= 0 || size.Height <= 0) return;
            if (size != _poolSize)
            {
                // The display changed resolution: let the pool follow.
                _poolSize = size;
                pool.Recreate(_winRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, PoolSize, frame.ContentSize);
            }
            // When it appeared on the screen, not when Windows got round to telling: pictures are chosen by that.
            var late = Stopwatch.GetElapsedTime(0) - frame.SystemRelativeTime;
            var shown = _clock.Elapsed - (late > TimeSpan.Zero && late < TimeSpan.FromMilliseconds(100) ? late : TimeSpan.Zero);
            lock (_frameLock)
            {
                if (_stop.IsCancellationRequested) return;
                (_newest, unneeded) = (unneeded, _newest);
                if (_extras is not null) NoticeSize(size);
                Announce(shown);
            }
        }
        finally
        {
            unneeded?.Dispose();
        }
    }

    /// <summary>There is something new to send. Call with <see cref="_frameLock"/> held.</summary>
    private void Announce(TimeSpan shown)
    {
        (_newestShown, _waiting) = (shown, true);
        System.Threading.Monitor.PulseAll(_frameLock);
    }

    /// <summary>Makes a picture into one for the encoder. Call with <see cref="_frameLock"/> held.</summary>
    private void Convert(ID3D11Texture2D texture, (int Width, int Height) size)
    {
        var description = texture.Description;
        if (_videoDevice is null)
        {
            ConvertOnCpu(texture, description, size);
            return;
        }
        EnsureProcessor(((int)description.Width, (int)description.Height), size);
        // Work on our own copy: the capture pool's textures are not meant to be bound to the video processor.
        _context.CopyResource(_copy!, texture);
        foreach (var picture in _onTop) Draw(picture, _copy!, size);
        // The one used longest ago, which the encoder is done with.
        var slot = _slot is { } last ? (last + 1) % RingSize : 0;
        var input = _copyView!;
        var output = _ringViews[slot] ??= _videoDevice!.CreateVideoProcessorOutputView(
            _ring[slot], _processorEnumerator!,
            new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
        _videoContext!.VideoProcessorBlt(_processor!, output, 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = input }]);
        if (!_conversionChecked) CheckConversion(slot);
        _slot = slot;
    }

    /// <summary>The cursor and menus move while the window itself does not change, and then no frame comes: makes one.</summary>
    private void WatchExtras()
    {
        // By a timetable, however long each time takes: evenly, and never more pictures than were asked for.
        var step = TimeSpan.FromSeconds(1.0 / _pace.Rate);
        var next = _clock.Elapsed;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var onTop = _extras!.Update(_clock.Elapsed);
                (int Width, int Height)? resized = null;
                lock (_frameLock)
                {
                    if (_stop.IsCancellationRequested) return;
                    if (onTop is not null)
                    {
                        _onTop = onTop;
                        Announce(_clock.Elapsed);
                    }
                    if (_otherSize is { } other && _clock.Elapsed - other.Since > SettleTime && !WindowNative.IsIconic(_window))
                    {
                        resized = (other.Width, other.Height);
                        (_expectedSize, _otherSize) = (resized.Value, null);
                    }
                }
                if (resized is { } size) Resized?.Invoke(size.Width, size.Height);
            }
            catch (Exception e) when (!_stop.IsCancellationRequested)
            {
                _stop.Cancel();
                Failed?.Invoke(e);
            }
            catch (Exception) { /* stopping */ }
            var now = _clock.Elapsed;
            next = next + step > now ? next + step : now;
            _stop.Token.WaitHandle.WaitOne(next - now);
        }
    }

    /// <summary>Until the picture is made anew for a window of another size, it is shown whole, with bars at the sides.</summary>
    private void NoticeSize((int Width, int Height) size)
    {
        if (Math.Abs(size.Width - _expectedSize.Width) <= 2 && Math.Abs(size.Height - _expectedSize.Height) <= 2) _otherSize = null;
        else if (_otherSize is not { } other || (other.Width, other.Height) != size) _otherSize = (size.Width, size.Height, _clock.Elapsed);
    }

    /// <summary>Puts a picture on a texture, cut off at the edges of the window.</summary>
    private unsafe void Draw(WindowExtras.Picture picture, ID3D11Texture2D onto, (int Width, int Height) content)
    {
        var (left, top) = (Math.Max(0, picture.Left), Math.Max(0, picture.Top));
        var right = Math.Min(Math.Min(content.Width, (int)onto.Description.Width), picture.Left + picture.Width);
        var bottom = Math.Min(Math.Min(content.Height, (int)onto.Description.Height), picture.Top + picture.Height);
        var (width, height) = (right - left, bottom - top);
        if (width <= 0 || height <= 0) return;
        var box = new Box(left, top, 0, right, bottom, 1);
        if (picture.Opaque)
        {
            var from = (top - picture.Top) * picture.Width + left - picture.Left;
            _context.UpdateSubresource(picture.Pixels.AsSpan(from), onto, 0, (uint)picture.Width * 4, 0, box);
            return;
        }
        // Blending a small spot on the CPU spares a whole drawing pipeline on the GPU.
        if (_patch is null || _patch.Description.Width < width || _patch.Description.Height < height)
        {
            _patch?.Dispose();
            _patch = _device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)Math.Max(width, 256),
                Height = (uint)Math.Max(height, 256),
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read,
            });
        }
        _context.CopySubresourceRegion(_patch, 0, 0, 0, 0, onto, 0, box);
        var spot = new uint[width * height];
        var mapped = _context.Map(_patch, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            for (var y = 0; y < height; y++)
                new ReadOnlySpan<uint>((byte*)mapped.DataPointer + y * mapped.RowPitch, width).CopyTo(spot.AsSpan(y * width));
        }
        finally
        {
            _context.Unmap(_patch, 0);
        }
        CursorCompositor.Blend(spot, width, height, picture.Pixels, picture.Width, picture.Left - left, picture.Top - top);
        _context.UpdateSubresource(spot.AsSpan(), onto, 0, (uint)width * 4, 0, box);
    }

    /// <summary>
    /// (Re)creates the BGRA copy texture and the video processor for this capture texture size, scaling the
    /// <paramref name="content"/> part of it to the output while keeping its aspect ratio (letterboxed).
    /// </summary>
    private void EnsureProcessor((int Width, int Height) input, (int Width, int Height) content)
    {
        if (_processor is not null && input == _inputSize && content == _contentSize) return;
        _inputSize = input;
        _contentSize = content;
        _copyView?.Dispose();
        _copy?.Dispose();
        foreach (var view in _ringViews) view?.Dispose();
        Array.Clear(_ringViews);
        _processor?.Dispose();
        _processorEnumerator?.Dispose();

        _copy = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)input.Width,
            Height = (uint)input.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
        });

        var videoDevice = _videoDevice!;
        var videoContext = _videoContext!;
        _processorEnumerator = videoDevice.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive,
            InputWidth = (uint)input.Width,
            InputHeight = (uint)input.Height,
            OutputWidth = (uint)_width,
            OutputHeight = (uint)_height,
            InputFrameRate = new Rational(60, 1),
            OutputFrameRate = new Rational(60, 1),
            Usage = VideoUsage.PlaybackNormal,
        });
        _processor = videoDevice.CreateVideoProcessor(_processorEnumerator, 0);
        _copyView = videoDevice.CreateVideoProcessorInputView(_copy, _processorEnumerator, new VideoProcessorInputViewDescription
        {
            FourCC = 0,
            ViewDimension = VideoProcessorInputViewDimension.Texture2D,
        });
        var scale = Math.Min((double)_width / content.Width, (double)_height / content.Height);
        var (w, h) = ((int)(content.Width * scale), (int)(content.Height * scale));
        var target = new Vortice.RawRect((_width - w) / 2, (_height - h) / 2, (_width - w) / 2 + w, (_height - h) / 2 + h);
        videoContext.VideoProcessorSetStreamFrameFormat(_processor, 0, VideoFrameFormat.Progressive);
        videoContext.VideoProcessorSetStreamAutoProcessingMode(_processor, 0, false);
        videoContext.VideoProcessorSetStreamSourceRect(_processor, 0, true, new Vortice.RawRect(0, 0, content.Width, content.Height));
        videoContext.VideoProcessorSetStreamDestRect(_processor, 0, true, target);
        videoContext.VideoProcessorSetOutputTargetRect(_processor, true, new Vortice.RawRect(0, 0, _width, _height));
        // Desktop pixels are full-range RGB; H.264 decoders expect BT.709 limited-range YCbCr.
        videoContext.VideoProcessorSetStreamColorSpace(_processor, 0, new VideoProcessorColorSpace { RGB_Range = 0 });
        videoContext.VideoProcessorSetOutputColorSpace(_processor, new VideoProcessorColorSpace { YCbCr_Matrix = 1, Nominal_Range = 1 });
    }

    private ID3D11Texture2D CreateNv12(int width, int height)
    {
        var description = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.NV12,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.VideoEncoder,
        };
        try { return _device.CreateTexture2D(description); }
        catch (SharpGen.Runtime.SharpGenException)
        {
            // Some drivers do not allow the video-encoder binding: encoders take plain render targets too.
            description.BindFlags = BindFlags.RenderTarget;
            return _device.CreateTexture2D(description);
        }
    }

    /// <summary>
    /// Some drivers "convert" to a black picture without any error. Looks once whether the screen had something on it
    /// that the converted picture lost.
    /// </summary>
    private unsafe void CheckConversion(int slot)
    {
        bool screenHasContent, pictureHasContent;
        try
        {
            screenHasContent = AnyBrightPixel(_copy!, bytesPerPixel: 4, threshold: 60);
            pictureHasContent = AnyBrightPixel(_ring[slot], bytesPerPixel: 1, threshold: 30); // luma: black is 16
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            _conversionChecked = true; // this driver cannot copy it back to look: nothing to say about it
            return;
        }
        if (!screenHasContent) return; // a black screen proves nothing: look again at the next frame
        _conversionChecked = true;
        if (!pictureHasContent) throw new InvalidOperationException("显卡转换出来的画面是黑的");
    }

    /// <summary>Whether any of a grid of pixels is brighter than the threshold (in the texture's first plane).</summary>
    private unsafe bool AnyBrightPixel(ID3D11Texture2D texture, int bytesPerPixel, int threshold)
    {
        var description = texture.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CPUAccessFlags = CpuAccessFlags.Read;
        description.MiscFlags = ResourceOptionFlags.None;
        using var readable = _device.CreateTexture2D(description);
        _context.CopyResource(readable, texture);
        var mapped = _context.Map(readable, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            for (var y = 0; y < description.Height; y += 8)
            {
                var row = (byte*)mapped.DataPointer + y * mapped.RowPitch;
                for (var x = 0; x < description.Width; x += 8)
                {
                    var pixel = row + x * bytesPerPixel;
                    if (pixel[0] > threshold || (bytesPerPixel == 4 && (pixel[1] > threshold || pixel[2] > threshold))) return true;
                }
            }
            return false;
        }
        finally
        {
            _context.Unmap(readable, 0);
        }
    }

    /// <summary>
    /// The graphics card to work on, its vendor id and its name. A hardware encoder only takes textures from its own
    /// card, and on a laptop with two the picture reaches the other one by detours: so the card that drives the display
    /// if it has an encoder, else one that has, else (or to be compatible) the display's.
    /// </summary>
    private static (IDXGIAdapter1? Adapter, uint Vendor, string Name) PickAdapter(nint monitor, bool compatible)
    {
        IReadOnlyList<uint> encoders = [];
        if (!compatible)
        {
            try { encoders = H264Encoder.HardwareVendors(); }
            catch (SharpGen.Runtime.SharpGenException) { /* then in software */ }
        }
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        var adapters = new List<IDXGIAdapter1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++) adapters.Add(adapter);
        var shows = adapters.Find(a => Drives(a, monitor));
        var chosen = shows is not null && encoders.Contains(shows.Description1.VendorId)
            ? shows
            : encoders.Select(vendor => adapters.Find(a => a.Description1.VendorId == vendor)).FirstOrDefault(a => a is not null) ?? shows;
        foreach (var other in adapters.Where(a => a != chosen)) other.Dispose();
        return chosen is null ? (null, 0, "默认显卡") : (chosen, chosen.Description1.VendorId, chosen.Description1.Description.TrimEnd('\0', ' '));
    }

    private static bool Drives(IDXGIAdapter1 adapter, nint monitor)
    {
        for (uint i = 0; adapter.EnumOutputs(i, out var output).Success; i++)
        {
            using (output) if (output.Description.Monitor == monitor) return true;
        }
        return false;
    }

    /// <summary>CPU fallback: copies the frame to a readable texture and converts it.</summary>
    private unsafe void ConvertOnCpu(ID3D11Texture2D texture, Texture2DDescription description, (int Width, int Height) content)
    {
        if (_staging is null || _staging.Description.Width != description.Width || _staging.Description.Height != description.Height)
        {
            _staging?.Dispose();
            _staging = CreateReadable(description);
            _compared?.Dispose();
            _compared = null;
        }
        _contentSize = content;
        _context.CopyResource(_staging, texture);
        var mapped = _context.Map(_staging, 0, MapMode.ReadWrite, Vortice.Direct3D11.MapFlags.None);
        try
        {
            foreach (var picture in _onTop)
            {
                // Rows may be longer than the picture is wide.
                var canvas = new Span<uint>((void*)mapped.DataPointer, (int)(mapped.RowPitch / 4 * description.Height));
                CursorCompositor.Blend(canvas, (int)(mapped.RowPitch / 4), (int)description.Height, picture.Pixels, picture.Width, picture.Left, picture.Top);
            }
            _converter.Convert((byte*)mapped.DataPointer, (int)mapped.RowPitch,
                Math.Min(content.Width, (int)description.Width), Math.Min(content.Height, (int)description.Height),
                _cpuFrame, _width, _height);
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
        _slot = 0;
    }

    /// <summary>A texture for pictures of this size that the processor may work on.</summary>
    private ID3D11Texture2D CreateReadable(Texture2DDescription picture) => _device.CreateTexture2D(new Texture2DDescription
    {
        Width = picture.Width,
        Height = picture.Height,
        MipLevels = 1,
        ArraySize = 1,
        Format = Format.B8G8R8A8_UNorm,
        SampleDescription = new SampleDescription(1, 0),
        Usage = ResourceUsage.Staging,
        CPUAccessFlags = CpuAccessFlags.Read | CpuAccessFlags.Write,
    });

    /// <summary>
    /// Blocks until there is a frame to encode and it is not too soon for it: a new one, or the last one again when the
    /// screen has not changed for a while. Null when stopping.
    /// </summary>
    private EncoderInput? NextFrame()
    {
        lock (_frameLock)
        {
            while (true)
            {
                if (_stop.IsCancellationRequested) return null;
                // Something new never has to wait because of a repeat.
                var isNew = _waiting && _newest is not null;
                var due = isNew ? _pace.Due(_lastShown, _newestShown) : _lastSentAt + NextRepeat();
                var wait = isNew || _slot is not null ? due - _clock.Elapsed : RepeatAfter;
                if (wait <= TimeSpan.Zero)
                {
                    if (_ready())
                    {
                        if (!isNew || !SameAsLast(_newest!)) break;
                        (_waiting, _lastShown) = (false, _pace.CountsAs(_lastShown, _newestShown));
                        continue;
                    }
                    wait = CatchUpCheck;
                }
                System.Threading.Monitor.Wait(_frameLock, Math.Clamp((int)Math.Ceiling(wait.TotalMilliseconds), 1, 500));
            }
            _lastSentAt = _clock.Elapsed;
            if (_waiting && _newest is { } newest)
            {
                (_waiting, _repeats, _lastShown) = (false, 0, _pace.CountsAs(_lastShown, _newestShown));
                Convert(newest.Texture, newest.Size);
            }
            else
            {
                _repeats++;
            }
            // On the CPU always the same memory: the encoder is done with it before it asks again.
            return _videoDevice is not null ? new EncoderInput(_ring[_slot!.Value], null, _lastSentAt.Ticks) : new EncoderInput(null, _cpuFrame, _lastSentAt.Ticks);
        }
    }

    /// <summary>
    /// Whether there is nothing on a picture of a display that was not on the one sent last. Call with
    /// <see cref="_frameLock"/> held.
    /// </summary>
    private bool SameAsLast(Captured picture)
    {
        // On the graphics card the last one is in _copy, else in _staging.
        if (_extras is not null || _slot is null || (_videoDevice is not null ? _copy : _staging) is not { } last) return false;
        var (was, now) = (last.Description, picture.Texture.Description);
        if (picture.Size != _contentSize || (was.Width, was.Height) != (now.Width, now.Height)) return false;
        if (_different >= InMotion && _different % LookedAtInMotion != 0)
        {
            _different++;
            return false;
        }
        bool same;
        if (_videoDevice is null)
        {
            _compared ??= CreateReadable(now);
            _context.CopyResource(_compared, picture.Texture);
            same = PictureComparer.Same(_context, last, _compared);
        }
        else
        {
            try { same = _comparer?.Same(last, picture.Texture) ?? false; }
            catch (SharpGen.Runtime.SharpGenException)
            {
                // Not on this graphics card, then.
                (_comparer, same) = (null, false);
            }
        }
        _different = same ? 0 : _different + 1;
        return same;
    }

    private TimeSpan NextRepeat() =>
        _repeats < (_sharpening ? SharpeningRepeats : QuickRepeats) ? _quickRepeat : _repeats < EnoughRepeats ? RepeatAfter : RestingRepeat;

    /// <summary>A picture that belongs to the capture until it is disposed.</summary>
    private sealed record Captured(Direct3D11CaptureFrame Frame, ID3D11Texture2D Texture, (int Width, int Height) Size) : IDisposable
    {
        public void Dispose()
        {
            Texture.Dispose();
            Frame.Dispose();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_frameLock) System.Threading.Monitor.PulseAll(_frameLock);
        _drawing?.Dispose();
        _timing?.Dispose();
        _session.Dispose();
        lock (_frameLock)
        {
            _newest?.Dispose();
            _newest = null;
        }
        // Windows' pool holds what it calls, which holds the pool: neither .NET nor Windows can see that nobody else does.
        _framePool.FrameArrived -= OnFrameArrived;
        _framePool.Dispose();
        _encoderThread?.Join(TimeSpan.FromSeconds(2));
        if (_extrasThread != Thread.CurrentThread) _extrasThread?.Join(TimeSpan.FromSeconds(2));
        _encoder.Dispose();
        lock (_frameLock)
        {
            _copyView?.Dispose();
            _copy?.Dispose();
            foreach (var view in _ringViews) view?.Dispose();
            _processor?.Dispose();
            _processorEnumerator?.Dispose();
            _patch?.Dispose();
            _comparer?.Dispose();
        }
        _extras?.Dispose();
        foreach (var texture in _ring) texture?.Dispose();
        _staging?.Dispose();
        _compared?.Dispose();
        _videoContext?.Dispose();
        _videoDevice?.Dispose();
        _winRtDevice.Dispose();
        // Direct3D puts off taking its resources apart until the next work, which does not come any more.
        _context.ClearState();
        _context.Flush();
        _context.Dispose();
        _device.Dispose();
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
}
