using System.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace MouseSar.Platform.Cast;

/// <summary>
/// 屏幕采集与编码 for one 投屏: captures a display with Windows.Graphics.Capture (cursor included), scales and converts
/// each frame to NV12 on the GPU with the D3D11 video processor, and encodes it to H.264. Frames arrive only when the
/// screen changes, at most at its refresh rate; when the encoder falls behind, it gets the newest frame and older ones
/// are skipped. Encoded access units go to <c>output</c> on the encoder thread.
/// </summary>
public sealed class ScreenCaster : IDisposable
{
    private const int RingSize = 4;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VideoDevice? _videoDevice;
    private readonly ID3D11VideoContext? _videoContext;
    private readonly byte[][] _cpuRing = new byte[RingSize][];
    private ID3D11Texture2D? _staging;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _framePool;
    private readonly GraphicsCaptureSession _session;
    private readonly H264Encoder _encoder;
    private readonly int _width;
    private readonly int _height;
    private readonly ID3D11Texture2D[] _ring = new ID3D11Texture2D[RingSize];
    private readonly ID3D11VideoProcessorOutputView?[] _ringViews = new ID3D11VideoProcessorOutputView?[RingSize];
    private ID3D11Texture2D? _copy;
    private ID3D11VideoProcessorInputView? _copyView;
    private (int Width, int Height) _contentSize;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _encoderThread;
    // A plain object, not System.Threading.Lock: frames are handed over with Monitor.Wait/PulseAll, which need the
    // Monitor that `lock` only takes on ordinary objects.
    private readonly object _frameLock = new();
    private ID3D11VideoProcessorEnumerator? _processorEnumerator;
    private ID3D11VideoProcessor? _processor;
    private (int Width, int Height) _inputSize;
    private int _nextSlot;
    private (int Slot, long Time)? _pending;

    /// <param name="monitor">HMONITOR of the display to capture.</param>
    /// <param name="width">Encoded width (even).</param>
    /// <param name="height">Encoded height (even).</param>
    /// <param name="output">Receives each access unit, whether it is a keyframe, and its time in microseconds.</param>
    public ScreenCaster(nint monitor, int width, int height, int fps, int bitrateKbps, Action<byte[], bool, long> output)
    {
        _width = width;
        _height = height;
        // On machines with two GPUs (a laptop's Intel plus NVIDIA, say) the hardware encoder only takes textures from
        // its own GPU: create the device on the adapter of the best hardware encoder.
        var (adapter, vendor) = PickAdapter();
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
            _videoDevice = _device.QueryInterface<ID3D11VideoDevice>();
            _videoContext = _context.QueryInterface<ID3D11VideoContext>();
            for (var i = 0; i < RingSize; i++) _ring[i] = CreateNv12(width, height);
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            // No video processor on this device: scale and convert on the CPU, encode in software.
            _videoDevice = null;
            _videoContext = null;
            for (var i = 0; i < RingSize; i++) _cpuRing[i] = new byte[width * height * 3 / 2];
        }

        try
        {
            _encoder = new H264Encoder(_device, vendor, width, height, fps, bitrateKbps, allowHardware: _videoDevice is not null);
        }
        catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or System.Runtime.InteropServices.COMException)
        {
            // The hardware encoder refused this device or format: the software one always works.
            _encoder = new H264Encoder(_device, vendor, width, height, fps, bitrateKbps, allowHardware: false);
        }

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        {
            var winRtDevice = CaptureInterop.WinRtDevice(dxgiDevice.NativePointer);
            _item = CaptureInterop.ItemForMonitor(monitor);
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                winRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _item.Size);
        }
        _framePool.FrameArrived += (pool, _) => OnFrameArrived(pool);
        _session = _framePool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = true;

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

    /// <summary>Raised (on a background thread) when capturing or encoding fails for good.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Whether frames are encoded by the GPU's hardware encoder.</summary>
    public bool IsHardwareEncoding => _encoder.IsHardware;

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
        if (size != (_item.Size.Width, _item.Size.Height))
        {
            // The display changed resolution: let the pool follow.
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
            var slot = _nextSlot;
            _nextSlot = (_nextSlot + 1) % RingSize;
            var input = _copyView!;
            var output = _ringViews[slot] ??= _videoDevice!.CreateVideoProcessorOutputView(
                _ring[slot], _processorEnumerator!,
                new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
            _videoContext!.VideoProcessorBlt(_processor!, output, 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = input }]);
            _pending = (slot, _clock.Elapsed.Ticks);
            System.Threading.Monitor.PulseAll(_frameLock);
        }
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
    /// The adapter of the best hardware H.264 encoder and its vendor id; (null, 0) for the default adapter when there is
    /// none (the software encoder then takes over).
    /// </summary>
    private static (IDXGIAdapter1? Adapter, uint Vendor) PickAdapter()
    {
        IReadOnlyList<uint> vendors;
        try { vendors = H264Encoder.HardwareVendors(); }
        catch (SharpGen.Runtime.SharpGenException) { vendors = []; }
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        var adapters = new List<IDXGIAdapter1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++) adapters.Add(adapter);
        foreach (var vendor in vendors)
        {
            var match = adapters.FirstOrDefault(a => a.Description1.VendorId == vendor);
            if (match is null) continue;
            foreach (var other in adapters.Where(a => a != match)) other.Dispose();
            return (match, vendor);
        }
        var vendorOfDefault = adapters.FirstOrDefault()?.Description1.VendorId ?? 0;
        foreach (var a in adapters) a.Dispose();
        return (null, vendorOfDefault);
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
        var slot = _nextSlot;
        _nextSlot = (_nextSlot + 1) % RingSize;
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
        _pending = (slot, _clock.Elapsed.Ticks);
        System.Threading.Monitor.PulseAll(_frameLock);
    }

    /// <summary>Blocks until a frame newer than the last one is ready; null when stopping.</summary>
    private EncoderInput? NextFrame()
    {
        lock (_frameLock)
        {
            while (_pending is null && !_stop.IsCancellationRequested) System.Threading.Monitor.Wait(_frameLock, 100);
            if (_stop.IsCancellationRequested || _pending is not { } pending) return null;
            _pending = null;
            return _videoDevice is null
                ? new EncoderInput(null, (byte[])_cpuRing[pending.Slot].Clone(), pending.Time)
                : new EncoderInput(_ring[pending.Slot], null, pending.Time);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_frameLock) System.Threading.Monitor.PulseAll(_frameLock);
        _session.Dispose();
        _framePool.Dispose();
        _encoderThread.Join(TimeSpan.FromSeconds(2));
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
