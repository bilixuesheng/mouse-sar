namespace MouseSar.Core.Cast;

/// <summary>What the video sender should do with one encoded frame.</summary>
/// <param name="Send">False: drop it (the network is backed up).</param>
/// <param name="RequestKeyframe">Ask the encoder for a keyframe: frames were dropped, so the picture must restart.</param>
/// <param name="BitrateKbps">A new encoder bitrate, or null to keep it.</param>
/// <param name="MaxHeight">A new picture height limit (the pipeline restarts at that size), or null to keep it.</param>
public sealed record RateDecision(bool Send, bool RequestKeyframe, int? BitrateKbps, int? MaxHeight);

/// <summary>
/// 码率自适应 for 投屏. Watches how many encoded frames wait to be sent. When they pile up, it drops frames until
/// the queue drains and the next keyframe arrives (a dropped delta frame would corrupt every frame up to the next
/// keyframe), and lowers the bitrate. After a calm stretch it raises the bitrate again. In automatic mode it also
/// lowers the resolution when the bitrate gets too thin for it, and raises it back when there is room.
/// With a manual bitrate it only drops frames and recovers; the bitrate and resolution stay as chosen.
/// </summary>
public sealed class CastRateController
{
    public const int MinKbps = 800;
    public const int MaxKbps = 40_000;

    /// <summary>Encoded frames waiting to be sent that count as a backed-up network.</summary>
    public const int CongestedQueue = 6;

    private static readonly TimeSpan DecreaseInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan IncreaseAfter = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ResizeInterval = TimeSpan.FromSeconds(6);

    private readonly bool _auto;
    private readonly int _requestedMaxHeight;
    private readonly int _fps;
    private TimeSpan _lastDecrease;
    private TimeSpan _lastCongestion;
    private TimeSpan _lastIncrease;
    private TimeSpan _lastResize;
    private bool _dropping;
    private bool _waitingForKeyframe;

    /// <param name="manualKbps">0 for automatic.</param>
    /// <param name="requestedMaxHeight">The user's resolution limit (0 = native); automatic mode never goes above it.</param>
    /// <param name="nativeHeight">The display's height.</param>
    public CastRateController(int manualKbps, int requestedMaxHeight, int nativeHeight, int fps, TimeSpan now)
    {
        _auto = manualKbps == 0;
        _fps = Math.Max(1, fps);
        _requestedMaxHeight = requestedMaxHeight > 0 ? Math.Min(requestedMaxHeight, nativeHeight) : nativeHeight;
        BitrateKbps = _auto ? DefaultKbps(_requestedMaxHeight, _fps) : Math.Clamp(manualKbps, MinKbps, MaxKbps);
        MaxHeight = _requestedMaxHeight;
        _lastCongestion = _lastIncrease = _lastResize = now;
        _lastDecrease = now - DecreaseInterval;
    }

    public int BitrateKbps { get; private set; }

    /// <summary>The picture height limit currently in force.</summary>
    public int MaxHeight { get; private set; }

    /// <summary>A bitrate that gives a sharp picture of this height at this frame rate.</summary>
    public static int DefaultKbps(int height, int fps) =>
        Math.Clamp((int)(height * height * 16 / 9.0 * fps * 0.1 / 1000), MinKbps, MaxKbps);

    public RateDecision OnFrame(bool keyframe, int queuedFrames, TimeSpan now)
    {
        int? newKbps = null;
        int? newHeight = null;
        var requestKeyframe = false;

        if (queuedFrames >= CongestedQueue)
        {
            _lastCongestion = now;
            if (!_dropping) _dropping = true;
            if (_auto && now - _lastDecrease >= DecreaseInterval)
            {
                _lastDecrease = now;
                var lowered = Math.Max(MinKbps, BitrateKbps * 7 / 10);
                if (lowered != BitrateKbps) newKbps = BitrateKbps = lowered;
                newHeight = MaybeShrink(now);
            }
        }
        else if (_dropping && queuedFrames == 0)
        {
            // Caught up: restart the picture from a fresh keyframe.
            _dropping = false;
            _waitingForKeyframe = true;
            requestKeyframe = true;
        }

        var send = !_dropping && (!_waitingForKeyframe || keyframe);
        if (send && keyframe) _waitingForKeyframe = false;

        if (_auto && !_dropping && now - _lastCongestion >= IncreaseAfter && now - _lastIncrease >= IncreaseAfter)
        {
            _lastIncrease = now;
            var raised = Math.Min(MaxKbps, BitrateKbps * 115 / 100);
            if (raised != BitrateKbps) newKbps = BitrateKbps = raised;
            newHeight ??= MaybeGrow(now);
        }
        return new RateDecision(send, requestKeyframe, newKbps, newHeight);
    }

    private int? MaybeShrink(TimeSpan now)
    {
        if (now - _lastResize < ResizeInterval) return null;
        // Too few bits for this many pixels: a smaller picture at the same bitrate looks better than a blocky big one.
        var smaller = CastSizing.AutoHeights.FirstOrDefault(h => h < MaxHeight);
        if (smaller == 0 || BitrateKbps >= DefaultKbps(MaxHeight, _fps) / 3) return null;
        _lastResize = now;
        return MaxHeight = smaller;
    }

    private int? MaybeGrow(TimeSpan now)
    {
        if (MaxHeight >= _requestedMaxHeight || now - _lastResize < ResizeInterval) return null;
        var bigger = CastSizing.AutoHeights.Reverse().FirstOrDefault(h => h > MaxHeight);
        var target = bigger == 0 ? _requestedMaxHeight : Math.Min(bigger, _requestedMaxHeight);
        if (BitrateKbps < DefaultKbps(target, _fps) * 2 / 3) return null;
        _lastResize = now;
        return MaxHeight = target;
    }
}
