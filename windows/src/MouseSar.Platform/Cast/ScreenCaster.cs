using System.Diagnostics;
using MouseSar.Core.Cast;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace MouseSar.Platform.Cast;

/// <summary>
/// 屏幕采集与编码 for one 投屏: captures a display with Windows.Graphics.Capture (cursor included), scales and converts
/// each frame to NV12 on the GPU with the D3D11 video processor, and encodes it to H.264. The compatible way does the
/// conversion on the CPU and encodes with Microsoft's software encoder instead. The screen only yields a frame when it
/// changes; while it does not, the last one is sent again now and then, or it would wait inside encoders and decoders
/// that release a frame only when another follows. When the encoder falls behind, it gets the newest frame.
/// </summary>
public sealed class ScreenCaster : ICaster
{
    /// <summary>Converted frames in flight; hardware encoders keep a few while they work on them.</summary>
    private const int RingSize = 6;

    private static readonly TimeSpan RepeatAfter = TimeSpan.FromMilliseconds(100);

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VideoDevice? _videoDevice;
    private readonly ID3D11VideoContext? _videoContext;
    private readonly byte[][] _cpuRing = new byte[RingSize][];
    private ID3D11Texture2D? _staging;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _framePool;
    private readonly GraphicsCaptureSession _session;
    private (int Width, int Height) _poolSize;
    private readonly H264Encoder _encoder;
    private readonly int _width;
    private readonly int _height;
    private readonly TimeSpan _minGap;
    private readonly ID3D11Texture2D[] _ring = new ID3D11Texture2D[RingSize];
    private readonly ID3D11VideoProcessorOutputView?[] _ringViews = new ID3D11VideoProcessorOutputView?[RingSize];
    private ID3D11Texture2D? _copy;
    private ID3D11VideoProcessorInputView? _copyView;
    private (int Width, int Height) _contentSize;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private Thread? _encoderThread;
    // A plain object, not System.Threading.Lock: frames are handed over with Monitor.Wait/PulseAll, which need the
    // Monitor that `lock` only takes on ordinary objects.
    private readonly object _frameLock = new();
    private ID3D11VideoProcessorEnumerator? _processorEnumerator;
    private ID3D11VideoProcessor? _processor;
    private (int Width, int Height) _inputSize;
    private int _nextSlot;
    private int? _pending;
    private int? _lastSent;
    private TimeSpan _lastSentAt;
    private bool _conversionChecked;

    /// <param name="monitor">HMONITOR of the display to capture.</param>
    /// <param name="spec">Encoded size (even), rate, and whether to stay clear of the graphics driver.</param>
    public ScreenCaster(nint monitor, CastSpec spec)
    {
        _width = spec.Width;
        _height = spec.Height;
        // A display faster than this must not eat the bitrate; some slack, so one at exactly this rate loses nothing.
        _minGap = TimeSpan.FromSeconds(0.8 / spec.Fps);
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
        if (_videoDevice is null) for (var i = 0; i < RingSize; i++) _cpuRing[i] = new byte[_width * _height * 3 / 2];

        _encoder = new H264Encoder(_device, vendor, _width, _height, spec.Fps, spec.BitrateKbps, allowHardware: _videoDevice is not null);
        Description = $"{(_encoder.IsHardware ? "硬件编码" : "软件编码")}，{(_videoDevice is null ? "CPU" : "GPU")} 转换，{card}";

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        {
            var winRtDevice = CaptureInterop.WinRtDevice(dxgiDevice.NativePointer);
            _item = CaptureInterop.ItemForMonitor(monitor);
            _poolSize = (_item.Size.Width, _item.Size.Height);
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                winRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _item.Size);
        }
        _framePool.FrameArrived += (pool, _) => OnFrameArrived(pool);
        _session = _framePool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = true;
    }

    public string Description { get; }

    public void Start(Action<byte[], bool, long> output)
    {
        _encoderThread = new Thread(() =>
        {
            try { _encoder.Run(NextFrame, (data, key, time) => output(data, key, time / 10), _stop.Token); }
            catch (Exception e) when (!_stop.IsCancellationRequested) { Failed?.Invoke(e); }
            catch (Exception) { /* stopping */ }
        })
        {
            IsBackground = true,
            Name = "Mouse SAR encoder",
            Priority = ThreadPriority.AboveNormal,
        };
        _encoderThread.Start();
        _session.StartCapture();
    }

    /// <summary>SPS/PPS the encoder reported in its media type, if any (some only send them there).</summary>
    public byte[]? SequenceHeader => _encoder.SequenceHeader();

    public event Action<Exception>? Failed;

    public void SetBitrate(int kbps) => _encoder.SetBitrate(kbps);

    public void RequestKeyframe() => _encoder.RequestKeyframe();

    private void OnFrameArrived(Direct3D11CaptureFramePool pool)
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
        using var frame = pool.TryGetNextFrame();
        if (frame is null || _stop.IsCancellationRequested) return;
        var size = (frame.ContentSize.Width, frame.ContentSize.Height);
        if (size.Width <= 0 || size.Height <= 0) return;
        if (size != _poolSize)
        {
            // The display changed resolution: let the pool follow.
            _poolSize = size;
            pool.Recreate(CaptureInterop.WinRtDeviceOf(_device), DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, frame.ContentSize);
        }
        var texturePointer = CaptureInterop.Texture(frame.Surface);
        using var texture = new ID3D11Texture2D(texturePointer);
        lock (_frameLock)
        {
            if (_stop.IsCancellationRequested) return;
            var description = texture.Description;
            if (_videoDevice is null)
            {
                ConvertOnCpu(texture, description, size);
                return;
            }
            EnsureProcessor(((int)description.Width, (int)description.Height), size);
            // Work on our own copy: the capture pool's textures are not meant to be bound to the video processor,
            // and go back to the pool as soon as this frame is disposed.
            _context.CopyResource(_copy!, texture);
            var slot = FreeSlot();
            var input = _copyView!;
            var output = _ringViews[slot] ??= _videoDevice!.CreateVideoProcessorOutputView(
                _ring[slot], _processorEnumerator!,
                new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
            _videoContext!.VideoProcessorBlt(_processor!, output, 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = input }]);
            if (!_conversionChecked) CheckConversion(slot);
            _pending = slot;
            System.Threading.Monitor.PulseAll(_frameLock);
        }
    }

    /// <summary>
    /// Where the next converted frame goes: over the one still waiting, if any (it is out of date now), else the slot
    /// used longest ago, which the encoder is done with.
    /// </summary>
    private int FreeSlot()
    {
        if (_pending is { } waiting) return waiting;
        var slot = _nextSlot;
        _nextSlot = (_nextSlot + 1) % RingSize;
        return slot;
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

    /// <summary>CPU fallback: copies the frame to a readable texture and converts it into the next NV12 buffer.</summary>
    private unsafe void ConvertOnCpu(ID3D11Texture2D texture, Texture2DDescription description, (int Width, int Height) content)
    {
        if (_staging is null || _staging.Description.Width != description.Width || _staging.Description.Height != description.Height)
        {
            _staging?.Dispose();
            _staging = _device.CreateTexture2D(new Texture2DDescription
            {
                Width = description.Width,
                Height = description.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read,
            });
        }
        _context.CopyResource(_staging, texture);
        var mapped = _context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        var slot = FreeSlot();
        try
        {
            Nv12Converter.Convert((byte*)mapped.DataPointer, (int)mapped.RowPitch,
                Math.Min(content.Width, (int)description.Width), Math.Min(content.Height, (int)description.Height),
                _cpuRing[slot], _width, _height);
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
        _pending = slot;
        System.Threading.Monitor.PulseAll(_frameLock);
    }

    /// <summary>
    /// Blocks until there is a frame to encode: a new one, or the last one again when the screen has not changed for
    /// <see cref="RepeatAfter"/>. Null when stopping.
    /// </summary>
    private EncoderInput? NextFrame()
    {
        lock (_frameLock)
        {
            while (true)
            {
                if (_stop.IsCancellationRequested) return null;
                var since = _clock.Elapsed - _lastSentAt;
                if (_pending is not null && (_lastSent is null || since >= _minGap)) break;
                if (_pending is null && _lastSent is not null && since >= RepeatAfter) break;
                var wait = _lastSent is null ? RepeatAfter : (_pending is null ? RepeatAfter : _minGap) - since;
                System.Threading.Monitor.Wait(_frameLock, Math.Clamp((int)Math.Ceiling(wait.TotalMilliseconds), 1, 100));
            }
            var slot = _pending ?? _lastSent!.Value;
            _pending = null;
            _lastSent = slot;
            _lastSentAt = _clock.Elapsed;
            return _videoDevice is null
                ? new EncoderInput(null, (byte[])_cpuRing[slot].Clone(), _lastSentAt.Ticks)
                : new EncoderInput(_ring[slot], null, _lastSentAt.Ticks);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_frameLock) System.Threading.Monitor.PulseAll(_frameLock);
        _session.Dispose();
        _framePool.Dispose();
        _encoderThread?.Join(TimeSpan.FromSeconds(2));
        _encoder.Dispose();
        lock (_frameLock)
        {
            _copyView?.Dispose();
            _copy?.Dispose();
            foreach (var view in _ringViews) view?.Dispose();
            _processor?.Dispose();
            _processorEnumerator?.Dispose();
        }
        foreach (var texture in _ring) texture?.Dispose();
        _staging?.Dispose();
        _videoContext?.Dispose();
        _videoDevice?.Dispose();
        _context.Dispose();
        _device.Dispose();
    }
}
