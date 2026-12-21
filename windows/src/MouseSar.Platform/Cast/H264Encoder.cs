using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace MouseSar.Platform.Cast;

/// <summary>
/// H.264 encoding with a Media Foundation encoder: a hardware one fed straight from GPU textures when the machine has
/// it, else Microsoft's software encoder fed from CPU copies. Low-latency settings, no B-frames, a keyframe every two
/// seconds or on request. Output is Annex B access units; keyframes carry SPS and PPS.
/// </summary>
internal sealed class H264Encoder : IDisposable
{
    private const int HardwareFlags = 0x04 /* MFT_ENUM_FLAG_HARDWARE */ | 0x40 /* MFT_ENUM_FLAG_SORTANDFILTER */;
    private const int SyncFlags = 0x01 /* MFT_ENUM_FLAG_SYNCMFT */ | 0x40;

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
    public H264Encoder(ID3D11Device device, int width, int height, int fps, int bitrateKbps)
    {
        _device = device;
        _width = width;
        _height = height;
        _fps = fps;
        MediaFactory.MFStartup(true).CheckError();

        var output = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        var input = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 };
        (_transform, IsHardware) = Create(HardwareFlags, input, output, hardware: true)
            ?? Create(SyncFlags, input, output, hardware: false)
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
        _codec?.TrySet(CodecApi.MeanBitRate, (uint)(bitrateKbps * 1000));
        _codec?.TrySet(CodecApi.GopSize, (uint)(fps * 2));
        _codec?.TrySet(CodecApi.BPictureCount, 0u);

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

        var info = _transform.GetOutputStreamInfo(0);
        _providesSamples = (info.Flags & (int)(OutputStreamInfoFlags.OutputStreamProvidesSamples | OutputStreamInfoFlags.OutputStreamCanProvideSamples)) != 0;
        _outputSize = Math.Max(info.Size, width * height * 3 / 2);

        _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
    }

    /// <summary>Whether a hardware encoder is in use (it takes GPU textures and works asynchronously).</summary>
    public bool IsHardware { get; }

    public void SetBitrate(int kbps) => _codec?.TrySet(CodecApi.MeanBitRate, (uint)(kbps * 1000));

    public void RequestKeyframe() => _codec?.TrySet(CodecApi.ForceKeyFrame, 1u);

    /// <summary>
    /// Encodes until <paramref name="stop"/>: <paramref name="nextFrame"/> blocks until a new NV12 frame is ready (or
    /// returns null when stopping); <paramref name="output"/> receives each access unit, whether it is a keyframe, and
    /// its time in 100 ns units. Runs on the calling thread.
    /// </summary>
    public void Run(Func<(ID3D11Texture2D Texture, long Time)?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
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

    private void RunAsync(Func<(ID3D11Texture2D Texture, long Time)?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
    {
        using var events = _transform.QueryInterface<IMFMediaEventGenerator>();
        using var registration = stop.Register(Shutdown);
        while (!stop.IsCancellationRequested)
        {
            using var e = events.GetEvent(0);
            if (e.EventType == MediaEventTypes.TransformNeedInput)
            {
                if (nextFrame() is not { } frame) return;
                using var sample = GpuSample(frame.Texture, frame.Time);
                _transform.ProcessInput(0, sample, 0);
            }
            else if (e.EventType == MediaEventTypes.TransformHaveOutput)
            {
                Drain(output);
            }
        }
    }

    private void RunSync(Func<(ID3D11Texture2D Texture, long Time)?> nextFrame, Action<byte[], bool, long> output, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested && nextFrame() is { } frame)
        {
            using var sample = CpuSample(frame.Texture, frame.Time);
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

    private static (IMFTransform, bool)? Create(int flags, RegisterTypeInfo input, RegisterTypeInfo output, bool hardware)
    {
        using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)flags, input, output);
        foreach (var activate in found)
        {
            try { return (activate.ActivateObject<IMFTransform>(), hardware); }
            catch (SharpGenException) { /* try the next one */ }
        }
        return null;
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
