namespace MouseSar.Core.Cast;

/// <summary>What changes after another picture.</summary>
/// <param name="BitrateKbps">A new encoder bitrate, or null to keep it.</param>
/// <param name="MaxHeight">A new picture height limit (the pipeline restarts at that size), or null to keep it.</param>
public readonly record struct RateDecision(int? BitrateKbps, int? MaxHeight);

/// <summary>
/// 码率自适应 for 投屏. When pictures keep having to wait for the network, it lowers the bitrate to what gets through;
/// after a calm stretch it raises it again, but stays clear for a while of what turned out to be too much, as every try
/// costs a stutter. In automatic mode it also lowers the resolution when the bitrate gets too thin for it, and raises
/// it back when there is room. With a manual bitrate, the bitrate and resolution stay as chosen.
/// </summary>
public sealed class CastRateController
{
    public const int MinKbps = 800;
    public const int MaxKbps = 40_000;

    /// <summary>Pictures that had to wait, of the last few, before that counts as a slow network and not as a hiccup.</summary>
    private const double SlowAfter = 3;

    private static readonly TimeSpan DecreaseInterval = TimeSpan.FromMilliseconds(400);

    /// <summary>When it is not known what gets through, each step is a guess: time to see what it did.</summary>
    private static readonly TimeSpan BlindDecreaseInterval = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan IncreaseAfter = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ShrinkInterval = TimeSpan.FromSeconds(6);

    /// <summary>Another size restarts the picture, which shows: only once the network has been good for long.</summary>
    private static readonly TimeSpan GrowInterval = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RememberTooMuch = TimeSpan.FromSeconds(30);

    private readonly bool _auto;
    private readonly int _requestedMaxHeight;
    private readonly int _fps;
    private TimeSpan _lastDecrease;
    private TimeSpan _lastCongestion;
    private TimeSpan _lastIncrease;
    private TimeSpan _lastResize;
    private double _waited;
    private int _tooMuch = MaxKbps * 2;
    private TimeSpan _tooMuchAt;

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
        _lastDecrease = now - BlindDecreaseInterval;
    }

    public int BitrateKbps { get; private set; }

    /// <summary>The picture height limit currently in force.</summary>
    public int MaxHeight { get; private set; }

    /// <summary>A bitrate that gives a sharp picture of this height at this frame rate.</summary>
    public static int DefaultKbps(int height, int fps) =>
        Math.Clamp((int)(height * height * 16 / 9.0 * fps * 0.1 / 1000), MinKbps, MaxKbps);

    /// <summary>Another picture has been encoded.</summary>
    /// <param name="behind">It had to wait until earlier ones had got through.</param>
    /// <param name="throughputKbps">What has been getting through lately, or 0 when that is not known.</param>
    public RateDecision OnPicture(bool behind, int throughputKbps, TimeSpan now)
    {
        var slow = Slow(behind);
        if (slow) _lastCongestion = now;
        if (!_auto) return default;

        if (slow && now - _lastDecrease >= (throughputKbps > 0 ? DecreaseInterval : BlindDecreaseInterval))
        {
            _lastDecrease = now;
            (_tooMuch, _tooMuchAt) = (BitrateKbps, now);
            var wanted = throughputKbps > 0 ? Math.Clamp(throughputKbps * 8 / 10, BitrateKbps / 3, BitrateKbps * 9 / 10) : BitrateKbps * 7 / 10;
            return new RateDecision(Change(Math.Max(MinKbps, wanted)), MaybeShrink(now));
        }
        if (now - _lastCongestion >= IncreaseAfter && now - _lastIncrease >= IncreaseAfter)
        {
            _lastIncrease = now;
            if (now - _tooMuchAt >= RememberTooMuch) _tooMuch = MaxKbps * 2;
            // More than half as much again as a sharp picture needs only fills the network.
            var enough = Math.Min(Math.Min(MaxKbps, DefaultKbps(MaxHeight, _fps) * 8 / 5), _tooMuch * 85 / 100);
            return new RateDecision(Change(Math.Max(BitrateKbps, Math.Min(enough, BitrateKbps * 115 / 100))), MaybeGrow(now));
        }
        return default;
    }

    private int? Change(int kbps)
    {
        if (kbps == BitrateKbps) return null;
        return BitrateKbps = kbps;
    }

    /// <summary>Counts pictures that had to wait; ones that did not make up for them bit by bit.</summary>
    private bool Slow(bool behind)
    {
        _waited = behind ? Math.Min(_waited + 1, 2 * SlowAfter) : Math.Max(0, _waited - 0.25);
        return behind && _waited >= SlowAfter;
    }

    private int? MaybeShrink(TimeSpan now)
    {
        if (now - _lastResize < ShrinkInterval) return null;
        // Too few bits for this many pixels: a smaller picture at the same bitrate looks better than a blocky big one.
        var smaller = CastSizing.AutoHeights.FirstOrDefault(h => h < MaxHeight);
        if (smaller == 0 || BitrateKbps >= DefaultKbps(MaxHeight, _fps) / 3) return null;
        _lastResize = now;
        return MaxHeight = smaller;
    }

    private int? MaybeGrow(TimeSpan now)
    {
        if (MaxHeight >= _requestedMaxHeight || now - _lastResize < GrowInterval || now - _lastCongestion < GrowInterval) return null;
        var bigger = CastSizing.AutoHeights.Reverse().FirstOrDefault(h => h > MaxHeight);
        var target = bigger == 0 ? _requestedMaxHeight : Math.Min(bigger, _requestedMaxHeight);
        if (BitrateKbps < DefaultKbps(target, _fps) * 2 / 3) return null;
        _lastResize = now;
        return MaxHeight = target;
    }
}
