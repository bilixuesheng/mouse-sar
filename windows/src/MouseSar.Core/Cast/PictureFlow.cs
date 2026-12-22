namespace MouseSar.Core.Cast;

/// <summary>
/// How far behind the 手机端 is. It reports every picture it takes, so what is still under way is known, wherever it is
/// held up: in this PC's network buffers (which hold seconds of video on a slow network), in the air, or at a phone
/// that cannot decode this fast. While the oldest one is late, no new picture is made: the next one is then the newest,
/// and none has to be thrown away, which would break every one after it up to the next, big, keyframe.
/// </summary>
public sealed class PictureFlow
{
    /// <summary>How much later than on a free network a picture may be before new ones have to wait.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(45);

    private static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan BestFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MeasureOver = TimeSpan.FromMilliseconds(300);

    /// <summary>After this long without a report, a picture now and then: that is how a dead connection gets noticed.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly Queue<(TimeSpan At, int Bytes)> _underWay = new();
    private readonly Queue<(TimeSpan At, int Bytes)> _taken = new();
    private bool _reports, _began;
    private TimeSpan _lastSent, _lastReport, _bestSince;
    private TimeSpan _best = MaxDelay, _bestBefore = MaxDelay;
    private bool _wasBehind;

    /// <summary>The 手机端 will report what it takes; ones older than that never do.</summary>
    public void WillReport()
    {
        lock (_lock) _reports = true;
    }

    /// <summary>A picture goes to the network.</summary>
    public void Sent(int bytes, TimeSpan now)
    {
        lock (_lock)
        {
            _lastSent = now;
            // Also before WillReport, which may cross with the first ones. An older 手机端 never takes any off again.
            if (_underWay.Count < 1000) _underWay.Enqueue((now, bytes));
        }
    }

    /// <summary>The 手机端 has taken the oldest picture under way.</summary>
    public void Taken(TimeSpan now)
    {
        lock (_lock)
        {
            if (!_underWay.TryDequeue(out var picture)) return;
            _began = true;
            _lastReport = now;
            var delay = now - picture.At;
            // The best of the last 5 to 10 seconds: the way there may have become longer for good.
            if (now - _bestSince > BestFor) (_bestBefore, _best, _bestSince) = (_best, delay, now);
            else if (delay < _best) _best = delay;
            _taken.Enqueue((now, picture.Bytes));
            Forget(now);
        }
    }

    /// <summary>Whether another picture may be made.</summary>
    /// <param name="queued">Pictures that have not even gone to the network yet: all there is to go by with an older 手机端.</param>
    public bool Ready(int queued, TimeSpan now)
    {
        lock (_lock)
        {
            // Until it has set up its decoder a few are enough: it would only have to catch up with the rest.
            if (_reports && !_began) return _underWay.Count < 3 || now - _lastSent > Silence;
            if (_reports ? !Late(now) : queued < 2) return true;
            _wasBehind = true;
            return _reports && now - _lastReport > Silence && now - _lastSent > Silence / 2;
        }
    }

    /// <summary>Whether a picture had to wait since this was last asked.</summary>
    public bool WasBehind()
    {
        lock (_lock)
        {
            var was = _wasBehind;
            _wasBehind = false;
            return was;
        }
    }

    /// <summary>
    /// What has been getting through lately, or 0 when that is not known; while the 手机端 is behind, that is all the
    /// network can take.
    /// </summary>
    public int ThroughputKbps(TimeSpan now)
    {
        lock (_lock)
        {
            Forget(now);
            return (int)(_taken.Sum(t => (long)t.Bytes) * 8 / MeasureOver.TotalMilliseconds);
        }
    }

    private bool Late(TimeSpan now)
    {
        if (!_underWay.TryPeek(out var oldest)) return false;
        var best = _best < _bestBefore ? _best : _bestBefore;
        var limit = best + Slack < MaxDelay ? best + Slack : MaxDelay;
        return now - oldest.At > limit;
    }

    private void Forget(TimeSpan now)
    {
        while (_taken.TryPeek(out var first) && now - first.At > MeasureOver) _taken.Dequeue();
    }
}
