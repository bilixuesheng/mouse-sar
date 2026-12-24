using System.Collections.Concurrent;
using System.Diagnostics;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Cast;

/// <summary>
/// One video connection: runs an <see cref="ICaster"/>, queues its frames for a writer thread, holds it back
/// while the 手机端 is behind (<see cref="PictureFlow"/>), and lets a <see cref="CastRateController"/> steer bitrate and
/// resolution as the network allows.
/// <para>
/// Graphics drivers fail in many ways: with an error, by never producing a picture, or with one the 手机端 cannot show.
/// Whichever it is, the cast restarts once in the compatible way, which needs no driver; only when that fails too does
/// it end, with a reason.
/// </para>
/// </summary>
public sealed class VideoSender : IDisposable
{
    /// <summary>The compatible way does the work on the CPU: keep it within what any PC manages.</summary>
    private const int CompatibleMaxHeight = 1080, CompatibleMaxFps = 30;

    private readonly Stream _stream;
    private readonly ICastSource _source;
    private readonly TimeSpan _patience;
    private readonly BlockingCollection<VideoPacket> _queue = new();
    private readonly PictureFlow _flow = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread _writer;
    private readonly Timer _watchdog;
    private readonly Lock _lock = new();
    private ICaster? _caster;
    private CastRateController _rate = null!;
    private CastTarget _target;
    private CastSettings _settings;
    private bool _compatible;
    private volatile int _generation;
    private volatile bool _pictureCame;
    private TimeSpan _startedAt;
    private volatile bool _ended;
    private volatile bool _cursorShown = true;

    /// <summary>Whether the running caster has it in its picture.</summary>
    private bool _cursorInPicture;

    /// <param name="compatible">Start in the compatible way right away.</param>
    /// <param name="patience">How long a caster may take to produce its first picture (default 3 s).</param>
    public VideoSender(Stream stream, ICastSource source, CastTarget target, CastSettings settings, bool compatible = false, TimeSpan? patience = null)
    {
        _stream = stream;
        _source = source;
        _target = target;
        _settings = settings;
        _compatible = compatible;
        _patience = patience ?? TimeSpan.FromSeconds(3);
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Mouse SAR video writer", Priority = ThreadPriority.AboveNormal };
        _watchdog = new Timer(_ => CheckForPicture());
    }

    public bool Ended => _ended;

    /// <summary>Progress and problems, for the log.</summary>
    public event Action<string, Exception?>? Report;

    /// <summary>The cast had to switch to the compatible way because this PC's graphics driver let it down.</summary>
    public event Action? FellBack;

    /// <summary>The cast is over because of a problem on this side, with a reason for the user.</summary>
    public event Action<string>? Failed;

    public void Start()
    {
        _writer.Start();
        Restart(resetRate: true);
        var interval = _patience / 4;
        try { _watchdog.Change(interval, interval); }
        catch (ObjectDisposedException) { /* it is over already */ }
    }

    /// <summary>Something else to show, or other settings: restart the picture on the same connection.</summary>
    public void Retarget(CastTarget target, CastSettings settings)
    {
        lock (_lock)
        {
            _target = target;
            _settings = settings;
        }
        Restart(resetRate: true);
    }

    /// <summary>Whether the system cursor is in the picture of a display. A running cast
    /// starts again if that changes. Does not wait for it.</summary>
    public void ShowSystemCursor(bool shown)
    {
        _cursorShown = shown;
        // Windows would let a running caster change that too, but tells only with the next change on the screen: until then the
        // old cursor would stay in the picture. A new one starts with what is there now.
        ThreadPool.QueueUserWorkItem(_ => Restart(resetRate: false, onlyForCursor: true));
    }

    public void RequestKeyframe()
    {
        lock (_lock) _caster?.RequestKeyframe();
    }

    /// <summary>The 手机端 will report every picture it takes.</summary>
    public void WillReport() => _flow.WillReport();

    /// <summary>The 手机端 has taken another picture (or let it go): one report for each, in order.</summary>
    public void PictureTaken() => _flow.Taken(_clock.Elapsed);

    /// <summary>Restarts in the compatible way, unless it already runs that way.</summary>
    public void UseCompatible(string why, Exception? exception)
    {
        lock (_lock)
        {
            if (_ended || _compatible) return;
            _compatible = true;
        }
        Report?.Invoke($"投屏改用兼容方式：{why}", exception);
        FellBack?.Invoke();
        Restart(resetRate: true);
    }

    private void Restart(bool resetRate, int? maxHeight = null, bool onlyForCursor = false)
    {
        Exception? problem = null;
        lock (_lock)
        {
            if (_ended) return;
            if (onlyForCursor && (_caster is null || _target is WindowTarget || _cursorInPicture == _cursorShown)) return;
            var generation = ++_generation;
            _caster?.Dispose();
            _caster = null;
            var fps = _compatible ? Math.Min(_settings.Fps, CompatibleMaxFps) : _settings.Fps;
            var limit = _compatible && (_settings.MaxHeight == 0 || _settings.MaxHeight > CompatibleMaxHeight) ? CompatibleMaxHeight : _settings.MaxHeight;
            if (resetRate) _rate = new CastRateController(_settings.BitrateKbps, limit, _target.Height, fps, _clock.Elapsed);
            var (width, height) = CastSizing.OutputSize(_target.Width, _target.Height, maxHeight ?? _rate.MaxHeight);
            _pictureCame = false;
            _startedAt = _clock.Elapsed;
            Enqueue(new VideoFormat(width, height));
            ICaster? caster = null;
            try
            {
                _cursorInPicture = _cursorShown;
                caster = _source.Create(new CastSpec(_target, width, height, fps, _rate.BitrateKbps, _compatible, _cursorInPicture));
                caster.Failed += e => ThreadPool.QueueUserWorkItem(_ => OnCasterFailed(generation, e));
                caster.Resized += (w, h) => ThreadPool.QueueUserWorkItem(_ => OnResized(generation, w, h));
                _caster = caster;
                var parameterSets = new H264ParameterSets();
                caster.Start((data, keyframe, pts) => OnEncoded(generation, caster, parameterSets, data, keyframe, pts), Ready);
                Report?.Invoke($"投屏开始：{_target.Name} {_target.Width}×{_target.Height} → {width}×{height}，{fps} fps，{_rate.BitrateKbps} kbps，{caster.Description}", null);
            }
            catch (Exception e) // whatever the graphics stack throws; there is another way to try
            {
                caster?.Dispose();
                _caster = null;
                problem = e;
            }
            if (problem is not null && _compatible)
            {
                End($"电脑端启动投屏失败：{problem.Message}", problem);
                return;
            }
        }
        if (problem is not null) UseCompatible($"启动失败，{problem.Message}", problem);
    }

    /// <summary>The window (or the display's resolution) has another size now: a new picture of that shape.</summary>
    private void OnResized(int generation, int width, int height)
    {
        lock (_lock)
        {
            if (generation != _generation || _ended) return;
            _target = _target with { Width = width, Height = height };
        }
        Restart(resetRate: true);
    }

    private void OnCasterFailed(int generation, Exception e)
    {
        bool compatible;
        lock (_lock)
        {
            if (generation != _generation || _ended) return;
            compatible = _compatible;
        }
        if (compatible) End($"电脑端投屏出错：{e.Message}", e);
        else UseCompatible($"运行出错，{e.Message}", e);
    }

    /// <summary>Notices a caster that neither fails nor delivers.</summary>
    private void CheckForPicture()
    {
        bool compatible;
        lock (_lock)
        {
            if (_ended || _pictureCame || _caster is null || _clock.Elapsed - _startedAt < _patience) return;
            compatible = _compatible;
        }
        if (compatible) End("电脑端没有抓到屏幕画面", null);
        else UseCompatible($"{_patience.TotalSeconds:0.#} 秒内没有编码出画面", null);
    }

    private void OnEncoded(int generation, ICaster caster, H264ParameterSets parameterSets, byte[] encoded, bool flaggedKeyframe, long ptsMicros)
    {
        if (generation != _generation || _ended) return;
        // Keyframes are told by their IDR slice (encoders flag them inconsistently) and always carry SPS/PPS, so the
        // 手机端 can start decoding from any of them.
        if (!parameterSets.Known && caster.SequenceHeader is { } header) parameterSets.Learn(header);
        var (data, keyframe) = parameterSets.Prepare(encoded);
        keyframe |= flaggedKeyframe && parameterSets.Known;
        if (!_pictureCame)
        {
            // Nothing can be shown before a keyframe with its parameter sets.
            if (!keyframe || !parameterSets.Known)
            {
                caster.RequestKeyframe();
                return;
            }
            _pictureCame = true;
        }
        var now = _clock.Elapsed;
        _flow.Sent(data.Length, now);
        Enqueue(new VideoFrame(keyframe, ptsMicros, data));
        var decision = _rate.OnPicture(_flow.WasBehind(), _flow.ThroughputKbps(now), now);
        if (decision.BitrateKbps is { } kbps) caster.SetBitrate(kbps);
        if (decision.MaxHeight is { } height)
        {
            // Not on the encoder thread: restarting disposes the caster, which waits for this thread.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (generation == _generation) Restart(resetRate: false, height);
            });
        }
    }

    private bool Ready() => _ended || _flow.Ready(_queue.Count, _clock.Elapsed);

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
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        Close();
    }

    private void End(string reason, Exception? exception)
    {
        if (_ended) return;
        Close();
        Report?.Invoke(reason, exception);
        Failed?.Invoke(reason);
    }

    private void Close()
    {
        _ended = true;
        _watchdog.Dispose();
        _queue.CompleteAdding();
        try { _stream.Dispose(); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        Close();
        lock (_lock)
        {
            _generation++;
            _caster?.Dispose();
            _caster = null;
        }
    }
}
