using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace MouseSar.Platform.Cast;

/// <summary>One frame for the encoder: an NV12 texture (GPU path) or NV12 bytes (CPU fallback), and its time (100 ns).</summary>
internal readonly record struct EncoderInput(ID3D11Texture2D? Texture, byte[]? Nv12, long Time);

/// <summary>
/// H.264 encoding with a Media Foundation encoder: a hardware one fed straight from GPU textures when the machine has
/// it, else Microsoft's software encoder fed from CPU copies. Low-latency settings, no B-frames, keyframes on request and
/// otherwise rarely, as each is many times the size of other frames and takes that much longer to arrive. Output is
/// Annex B access units; keyframes carry SPS and PPS.
/// </summary>
internal sealed class H264Encoder : IDisposable
{
    private const int HardwareFlags = 0x04 /* MFT_ENUM_FLAG_HARDWARE */ | 0x40 /* MFT_ENUM_FLAG_SORTANDFILTER */;
    private const int SyncFlags = 0x01 /* MFT_ENUM_FLAG_SYNCMFT */ | 0x40;

    /// <summary>
    /// How much of a second's bits a single picture may take at most. Encoders usually allow one about a second's worth, and
    /// when the screen changes as a whole (another window, a page scrolled) that one takes them: on a network just fast
    /// enough, everything after it is then late. With this it is a little blurred for a moment instead.
    /// </summary>
    private const double LargestPictureSeconds = 0.05;

    /// <summary>EXPERIMENT</summary>
    internal static Action<ICodecAPI, string>? Experiment;
    internal static int LastQp;
    private static readonly Guid EncodeQp = new("b2efe478-f979-4c66-b95e-ee2b82c82f36");

    private readonly ID3D11Device _device;
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly IMFTransform _transform;
    private readonly IMFDXGIDeviceManager? _deviceManager;
    private readonly ICodecAPI? _codec;
    private readonly bool _providesSamples;
    private readonly int _outputSize;
    private ID3D11Texture2D? _staging;

    /// <param name="device">Must be multithread protected; the textures passed to <see cref="Run"/> come from it.</param>
    /// <param name="vendorId">PCI vendor of the device's adapter: only that GPU's hardware encoder can take its textures.</param>
    /// <param name="allowHardware">False forces Microsoft's software encoder.</param>
    public H264Encoder(ID3D11Device device, uint vendorId, int width, int height, int fps, int bitrateKbps, bool allowHardware = true)
    {
        _device = device;
        _width = width;
        _height = height;
        _fps = fps;
        MediaFactory.MFStartup(true).CheckError();

        var output = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        var input = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 };
        (_transform, IsHardware) = (allowHardware ? Create(HardwareFlags, input, output, vendorId) : null)
            ?? Create(SyncFlags, input, output, null)
            ?? throw new NotSupportedException("这台电脑没有可用的 H.264 编码器");

        if (IsHardware)
        {
            using var attributes = _transform.Attributes;
            attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
            _deviceManager = MediaFactory.MFCreateDXGIDeviceManager();
            _deviceManager.ResetDevice(device).CheckError();
            _transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)_deviceManager.NativePointer);
        }

        _codec = TryCodecApi(_transform);
        _codec?.TrySet(CodecApi.LowLatencyMode, true);
        _codec?.TrySet(CodecApi.RateControlMode, CodecApi.RateControlCbr);
        SetBitrate(bitrateKbps);
        _codec?.TrySet(CodecApi.GopSize, (uint)(fps * (_codec.Supports(CodecApi.ForceKeyFrame) ? 10 : 2)));
        _codec?.TrySet(CodecApi.BPictureCount, 0u);

        if (_codec is not null) Experiment?.Invoke(_codec, "before");
        using (var outType = MediaFactory.MFCreateMediaType())
        {
            outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            outType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
            outType.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(bitrateKbps * 1000));
            MediaFactory.MFSetAttributeSize(outType, MediaTypeAttributeKeys.FrameSize, (uint)width, (uint)height);
            MediaFactory.MFSetAttributeRatio(outType, MediaTypeAttributeKeys.FrameRate, (uint)fps, 1);
            MediaFactory.MFSetAttributeRatio(outType, MediaTypeAttributeKeys.PixelAspectRatio, 1, 1);
            outType.Set(MediaTypeAttributeKeys.InterlaceMode, 2u /* MFVideoInterlace_Progressive */);
            outType.Set(MediaTypeAttributeKeys.Mpeg2Profile, 77u /* eAVEncH264VProfile_Main */);
            _transform.SetOutputType(0, outType, 0);
        }
        using (var inType = MediaFactory.MFCreateMediaType())
        {
            inType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            inType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
            MediaFactory.MFSetAttributeSize(inType, MediaTypeAttributeKeys.FrameSize, (uint)width, (uint)height);
            MediaFactory.MFSetAttributeRatio(inType, MediaTypeAttributeKeys.FrameRate, (uint)fps, 1);
            MediaFactory.MFSetAttributeRatio(inType, MediaTypeAttributeKeys.PixelAspectRatio, 1, 1);
            inType.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            _transform.SetInputType(0, inType, 0);
        }

        if (_codec is not null) Experiment?.Invoke(_codec, "after");
        var info = _transform.GetOutputStreamInfo(0);
        _providesSamples = (info.Flags & (int)(OutputStreamInfoFlags.OutputStreamProvidesSamples | OutputStreamInfoFlags.OutputStreamCanProvideSamples)) != 0;
        _outputSize = Math.Max(info.Size, width * height * 3 / 2);

        _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
    }

    /// <summary>Whether a hardware encoder is in use (it takes GPU textures and works asynchronously).</summary>
    public bool IsHardware { get; }

    public void SetBitrate(int kbps)
    {
        _codec?.TrySet(CodecApi.MeanBitRate, (uint)(kbps * 1000));
        // Never less than two pictures' share, or there is nothing left to spread.
        _codec?.TrySet(CodecApi.BufferSize, (uint)(kbps * 1000 / 8 * Math.Max(LargestPictureSeconds, 2.0 / _fps)));
    }

    public void RequestKeyframe() => _codec?.TrySet(CodecApi.ForceKeyFrame, 1u);

    /// <summary>
    /// Encodes until <paramref name="stop"/>: <paramref name="nextFrame"/> blocks until a new NV12 frame is ready (or
    /// returns null when stopping); <paramref name="output"/> receives each access unit, whether it is a keyframe, and
    /// its time in 100 ns units. Runs on the calling thread.
    /// </summary>
    public void Run(Func<EncoderInput?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
    {
        try
        {
            if (IsHardware) RunAsync(nextFrame, output, stop);
            else RunSync(nextFrame, output, stop);
        }
        catch (SharpGenException) when (stop.IsCancellationRequested)
        {
            // Shut down under our feet: normal end.
        }
    }

    /// <summary>
    /// The asynchronous model hardware encoders use: they announce when they can take a frame and when they have output.
    /// Frames are fed from a thread of their own, so waiting for the next one never holds back output that is ready.
    /// </summary>
    private void RunAsync(Func<EncoderInput?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
    {
        using var events = _transform.QueryInterface<IMFMediaEventGenerator>();
        using var wanted = new SemaphoreSlim(0);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var registration = ending.Token.Register(Shutdown); // wakes GetEvent below
        Exception? feedFailure = null;
        var feeder = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    wanted.Wait(ending.Token);
                    if (nextFrame() is not { Texture: { } texture } frame) return;
                    using var sample = GpuSample(texture, frame.Time);
                    _transform.ProcessInput(0, sample, 0);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception) when (ending.IsCancellationRequested) { }
            catch (Exception e)
            {
                feedFailure = e;
                ending.Cancel();
            }
        }) { IsBackground = true, Name = "Mouse SAR encoder input", Priority = ThreadPriority.AboveNormal };
        feeder.Start();
        try
        {
            while (!ending.IsCancellationRequested)
            {
                using var e = events.GetEvent(0);
                switch (e.EventType)
                {
                    case MediaEventTypes.TransformNeedInput: wanted.Release(); break;
                    case MediaEventTypes.TransformHaveOutput: Drain(output); break;
                    case MediaEventTypes.Error: e.Status.CheckError(); break;
                }
            }
        }
        catch (SharpGenException) when (feedFailure is not null) { /* woken by the feeder's failure, thrown below */ }
        finally
        {
            ending.Cancel();
            feeder.Join(TimeSpan.FromSeconds(2));
        }
        if (feedFailure is not null) throw new InvalidOperationException($"编码器不接受画面：{feedFailure.Message}", feedFailure);
    }

    private void RunSync(Func<EncoderInput?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested && nextFrame() is { } frame)
        {
            using var sample = frame.Nv12 is { } nv12 ? MemorySample(nv12, frame.Time) : CpuSample(frame.Texture!, frame.Time);
            _transform.ProcessInput(0, sample, 0);
            Drain(output);
        }
    }

    private void Drain(Action<byte[], bool, long> output)
    {
        while (true)
        {
            var buffer = new OutputDataBuffer { StreamID = 0 };
            if (!_providesSamples)
            {
                buffer.Sample = MediaFactory.MFCreateSample();
                using var memory = MediaFactory.MFCreateMemoryBuffer(_outputSize);
                buffer.Sample.AddBuffer(memory);
            }
            var result = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref buffer, out _);
            using var sample = buffer.Sample;
            buffer.Events?.Dispose();
            if (result == Vortice.MediaFoundation.ResultCode.TransformNeedMoreInput) return;
            if (result == Vortice.MediaFoundation.ResultCode.TransformStreamChange)
            {
                using var type = _transform.GetOutputAvailableType(0, 0);
                _transform.SetOutputType(0, type, 0);
                // A hardware encoder announces its output again; asking before that is an error (E_UNEXPECTED).
                if (IsHardware) return;
                continue;
            }
            result.CheckError();
            if (sample is null) return;
            using var contiguous = sample.ConvertToContiguousBuffer();
            contiguous.Lock(out var data, out _, out var length);
            byte[] bytes;
            try
            {
                bytes = new byte[length];
                Marshal.Copy(data, bytes, 0, length);
            }
            finally
            {
                contiguous.Unlock();
            }
            var keyframe = sample.GetUInt32(SampleAttributeKeys.CleanPoint, out var clean).Success && clean != 0;
            LastQp = Experiment is null ? 0 : sample.GetUInt64(EncodeQp, out var qp).Success ? (int)(qp & 0xFFFF) : -1;
            output(bytes, keyframe, sample.SampleTime);
            if (IsHardware) return; // the next output comes with its own HaveOutput event
        }
    }

    private IMFSample GpuSample(ID3D11Texture2D texture, long time)
    {
        var sample = MediaFactory.MFCreateSample();
        using var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, texture, 0, false);
        using (var twoD = buffer.QueryInterface<IMF2DBuffer>()) buffer.CurrentLength = twoD.ContiguousLength;
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = 10_000_000 / _fps;
        return sample;
    }

    /// <summary>Copies an NV12 texture into system memory for the software encoder.</summary>
    private IMFSample CpuSample(ID3D11Texture2D texture, long time)
    {
        _staging ??= _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_width,
            Height = (uint)_height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.NV12,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
        var context = _device.ImmediateContext;
        context.CopyResource(_staging, texture);
        var size = _width * _height * 3 / 2;
        var sample = MediaFactory.MFCreateSample();
        using var buffer = MediaFactory.MFCreateMemoryBuffer(size);
        var mapped = context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            buffer.Lock(out var target, out _, out _);
            unsafe
            {
                var source = (byte*)mapped.DataPointer;
                var destination = (byte*)target;
                // Y plane (height rows) then the interleaved UV plane (height / 2 rows), each row width bytes.
                for (var row = 0; row < _height * 3 / 2; row++)
                    Buffer.MemoryCopy(source + row * mapped.RowPitch, destination + row * _width, _width, _width);
            }
            buffer.Unlock();
            buffer.CurrentLength = size;
        }
        finally
        {
            context.Unmap(_staging, 0);
        }
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = 10_000_000 / _fps;
        return sample;
    }

    /// <summary>An NV12 frame already in system memory (the CPU fallback path).</summary>
    private IMFSample MemorySample(byte[] nv12, long time)
    {
        var size = _width * _height * 3 / 2;
        var sample = MediaFactory.MFCreateSample();
        using var buffer = MediaFactory.MFCreateMemoryBuffer(size);
        buffer.Lock(out var target, out _, out _);
        Marshal.Copy(nv12, 0, target, size);
        buffer.Unlock();
        buffer.CurrentLength = size;
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = 10_000_000 / _fps;
        return sample;
    }

    /// <summary>The first encoder that activates; for hardware ones (<paramref name="vendorId"/> set), only that GPU vendor's.</summary>
    private static (IMFTransform, bool)? Create(int flags, RegisterTypeInfo input, RegisterTypeInfo output, uint? vendorId)
    {
        using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)flags, input, output);
        foreach (var activate in found)
        {
            if (vendorId is { } vendor && VendorOf(activate) is { } encoderVendor && encoderVendor != vendor) continue;
            try { return (activate.ActivateObject<IMFTransform>(), vendorId is not null); }
            catch (SharpGenException) { /* try the next one */ }
        }
        return null;
    }

    /// <summary>The PCI vendor id from MFT_ENUM_HARDWARE_VENDOR_ID_Attribute ("VEN_10DE"), if the encoder has one.</summary>
    private static uint? VendorOf(IMFActivate activate)
    {
        try
        {
            var text = activate.GetString(TransformAttributeKeys.MftEnumHardwareVendorIdAttribute);
            return text.StartsWith("VEN_", StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(text.AsSpan(4), System.Globalization.NumberStyles.HexNumber, null, out var id) ? id : null;
        }
        catch (SharpGenException) { return null; }
    }

    /// <summary>Hardware vendors that have an H.264 encoder here, best first (the order Media Foundation ranks them).</summary>
    public static IReadOnlyList<uint> HardwareVendors()
    {
        MediaFactory.MFStartup(true).CheckError();
        var output = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        var input = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 };
        using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)HardwareFlags, input, output);
        return [.. found.Select(VendorOf).OfType<uint>().Distinct()];
    }

    /// <summary>SPS/PPS from the output media type, when the encoder puts them there (Annex B), else null.</summary>
    public byte[]? SequenceHeader()
    {
        try
        {
            using var type = _transform.GetOutputCurrentType(0);
            return type.GetBlob(MediaTypeAttributeKeys.MpegSequenceHeader);
        }
        catch (SharpGenException) { return null; }
    }

    private static ICodecAPI? TryCodecApi(IMFTransform transform)
    {
        try { return Marshal.GetObjectForIUnknown(transform.NativePointer) as ICodecAPI; }
        catch (Exception e) when (e is InvalidCastException or COMException) { return null; }
    }

    private void Shutdown()
    {
        try
        {
            using var shutdown = _transform.QueryInterface<IMFShutdown>();
            shutdown.Shutdown();
        }
        catch (SharpGenException) { }
    }

    public void Dispose()
    {
        try
        {
            _transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0);
            _transform.ProcessMessage(TMessageType.MessageNotifyEndStreaming, 0);
        }
        catch (SharpGenException) { }
        if (IsHardware) Shutdown();
        if (_codec is not null) Marshal.ReleaseComObject(_codec);
        _staging?.Dispose();
        _transform.Dispose();
        _deviceManager?.Dispose();
    }
}
