namespace MouseSar.Core.Session;

/// <summary>
/// When the moves of a 手机端 should be seen here. A finger makes them evenly, but on the way some take longer than others,
/// above all while the same Wi-Fi carries a 投屏. So each is shown as long after it was made as nearly all of the recent
/// ones took to come. Where all take the same, that adds nothing.
/// </summary>
internal sealed class MoveTimes
{
    /// <summary>What counts as recent: the clocks of the two drift apart, and Wi-Fi changes.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromSeconds(3);
    private const int Most = 128;

    /// <summary>The few that take longer still are shown late: waiting for them would hold up all others.</summary>
    private const double NearlyAll = 0.95;
    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(30);

    private readonly Queue<(TimeSpan Arrived, TimeSpan Took)> _recent = new();
    private uint _millis;

    /// <summary>By the 手机端's clock, but as a time that does not start over.</summary>
    private TimeSpan _made;

    /// <param name="millis">When the move was made, by the 手机端's clock (<see cref="Protocol.MovedAt"/>).</param>
    /// <param name="now">When it arrived.</param>
    public TimeSpan Due(uint millis, TimeSpan now)
    {
        _made += TimeSpan.FromMilliseconds(unchecked((int)(millis - _millis)));
        _millis = millis;
        while (_recent.Count >= Most || _recent.TryPeek(out var old) && now - old.Arrived > Recent) _recent.Dequeue();
        _recent.Enqueue((now, now - _made)); // and as much as the clocks differ, which is the same for all
        Span<TimeSpan> took = stackalloc TimeSpan[Most];
        took = took[.._recent.Count];
        var n = 0;
        foreach (var move in _recent) took[n++] = move.Took;
        took.Sort();
        var wait = took[(int)((n - 1) * NearlyAll)] - took[0];
        return _made + took[0] + (wait < LongestWait ? wait : LongestWait);
    }
}
