using System.Collections.Concurrent;
using System.Diagnostics;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;

namespace MouseSar.Platform.Cast;

/// <summary>
/// The real 投屏 port: remembers what each 手机端 asked to watch, and once its video connection arrives
/// (<see cref="ServeVideo"/>), streams that display to it.
/// </summary>
public sealed class CastManager : IScreenCastPort, IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<int, (Monitor Monitor, StartCast Request)> _requests = [];
    private readonly Dictionary<int, VideoSender> _senders = [];

    /// <summary>Reports problems worth showing (a short text) and logging (the exception), e.g. that no encoder is available.</summary>
    public event Action<string, Exception?>? Problem;

    public IReadOnlyList<CastDisplay> GetDisplays() => [.. Displays.Enumerate().Select(m => new CastDisplay(m.Info, m.Left, m.Top))];

    public void StartCast(int deviceId, DisplayInfo display, StartCast request)
    {
        var monitor = Displays.Enumerate().FirstOrDefault(m => m.Info.Id == display.Id)
            ?? throw new InvalidOperationException("Display vanished");
        VideoSender? sender;
        lock (_lock)
        {
            _requests[deviceId] = (monitor, request);
            _senders.TryGetValue(deviceId, out sender);
        }
        sender?.Retarget(monitor, request);
    }

    public void StopCast(int deviceId)
    {
        VideoSender? sender;
        lock (_lock)
        {
            _requests.Remove(deviceId);
            _senders.Remove(deviceId, out sender);
        }
        sender?.Dispose();
    }

    /// <summary>
    /// Streams to a 手机端's video connection until the cast stops or the connection drops. Blocks the calling
    /// (connection) thread.
    /// </summary>
    public void ServeVideo(int deviceId, Stream stream)
    {
        VideoSender sender;
        lock (_lock)
        {
            if (!_requests.TryGetValue(deviceId, out var request)) return;
            if (_senders.Remove(deviceId, out var old)) old.Dispose();
            sender = new VideoSender(stream, request.Monitor, request.Request, (message, e) => Problem?.Invoke(message, e));
            _senders[deviceId] = sender;
        }
        // The 手机端 sends nothing on this connection: reading just tells us when it goes away.
        var buffer = new byte[64];
        try
        {
            while (!sender.Ended && stream.Read(buffer) > 0) { }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        lock (_lock)
        {
            if (_senders.TryGetValue(deviceId, out var current) && current == sender) _senders.Remove(deviceId);
        }
        sender.Dispose();
    }

    public void Dispose()
    {
        List<VideoSender> senders;
        lock (_lock)
        {
            senders = [.. _senders.Values];
            _senders.Clear();
            _requests.Clear();
        }
        foreach (var sender in senders) sender.Dispose();
    }
}

/// <summary>
/// One video connection: runs a <see cref="ScreenCaster"/>, queues its frames for a writer thread, and lets a
/// <see cref="CastRateController"/> drop frames and steer bitrate and resolution as the network allows.
/// </summary>
internal sealed class VideoSender : IDisposable
{
    private readonly Stream _stream;
    private readonly Action<string, Exception?> _problem;
    private readonly BlockingCollection<VideoPacket> _queue = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread _writer;
    private readonly Lock _lock = new();
    private ScreenCaster? _caster;
    private H264ParameterSets _parameterSets = new();
    private CastRateController _rate = null!;
    private Monitor _monitor;
    private StartCast _request;
    private int _generation;
    private volatile bool _ended;

    public VideoSender(Stream stream, Monitor monitor, StartCast request, Action<string, Exception?> problem)
    {
        _stream = stream;
        _problem = problem;
        _monitor = monitor;
        _request = request;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Mouse SAR video writer" };
        _writer.Start();
        Restart(resetRate: true);
    }

    public bool Ended => _ended;

    /// <summary>Another display or other settings: restart the picture on the same connection.</summary>
    public void Retarget(Monitor monitor, StartCast request)
    {
        lock (_lock)
        {
            _monitor = monitor;
            _request = request;
        }
        Restart(resetRate: true);
    }

    private void Restart(bool resetRate, int? maxHeight = null)
    {
        lock (_lock)
        {
            if (_ended) return;
            _caster?.Dispose();
            _caster = null;
            if (resetRate) _rate = new CastRateController(_request.BitrateKbps, _request.MaxHeight, _monitor.Height, _request.Fps, _clock.Elapsed);
            var (width, height) = CastSizing.OutputSize(_monitor.Width, _monitor.Height, maxHeight ?? _rate.MaxHeight);
            var generation = ++_generation;
            _parameterSets = new H264ParameterSets();
            Enqueue(new VideoFormat(width, height));
            try
            {
                _caster = new ScreenCaster(_monitor.Handle, width, height, _request.Fps, _rate.BitrateKbps,
                    (data, keyframe, pts) => OnEncoded(generation, data, keyframe, pts));
                _caster.Failed += e =>
                {
                    _problem($"投屏出错：{e.Message}", e);
                    End();
                };
            }
            catch (Exception e)
            {
                _problem($"投屏启动失败：{e.Message}", e);
                End();
            }
        }
    }

    private void OnEncoded(int generation, byte[] encoded, bool flaggedKeyframe, long ptsMicros)
    {
        if (generation != _generation || _ended) return;
        var caster = _caster;
        // Keyframes are told by their IDR slice (encoders flag them inconsistently) and always carry SPS/PPS, so the
        // 手机端 can start decoding from any of them.
        if (!_parameterSets.Known && caster?.SequenceHeader is { } header) _parameterSets.Learn(header);
        var (data, keyframe) = _parameterSets.Prepare(encoded);
        keyframe |= flaggedKeyframe && _parameterSets.Known;
        var decision = _rate.OnFrame(keyframe, _queue.Count, _clock.Elapsed);
        if (decision.BitrateKbps is { } kbps) caster?.SetBitrate(kbps);
        if (decision.RequestKeyframe) caster?.RequestKeyframe();
        if (decision.Send) Enqueue(new VideoFrame(keyframe, ptsMicros, data));
        if (decision.MaxHeight is { } height)
        {
            // Not on the encoder thread: restarting disposes the caster, which waits for this thread.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { if (generation == _generation) Restart(resetRate: false, height); }
                catch (Exception e) { _problem($"投屏出错：{e.Message}", e); End(); }
            });
        }
    }

    private void Enqueue(VideoPacket packet)
    {
        try { _queue.Add(packet); }
        catch (InvalidOperationException) { /* ended meanwhile */ }
    }

    private void WriteLoop()
    {
        try
        {
            foreach (var packet in _queue.GetConsumingEnumerable())
            {
                _stream.Write(VideoPackets.Encode(packet));
                _stream.Flush();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            End();
        }
    }

    private void End()
    {
        _ended = true;
        try { _queue.CompleteAdding(); }
        catch (ObjectDisposedException) { }
        try { _stream.Dispose(); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _generation++;
            _caster?.Dispose();
            _caster = null;
        }
        End();
    }
}
