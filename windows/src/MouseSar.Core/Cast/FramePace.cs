namespace MouseSar.Core.Cast;

/// <summary>
/// Which of a display's pictures a cast takes: every one, every second and so on, whatever comes nearest to the wanted
/// rate. Taking them by the clock instead would catch a fast display now after one picture, now after two, and motion
/// would jerk although pictures come evenly.
/// </summary>
public sealed class FramePace
{
    /// <summary>How long after the last one a picture has to appear on the screen to be the next.</summary>
    private readonly TimeSpan _soonest;

    /// <summary>When to stop waiting for that one and take an earlier one: the screen has stopped changing.</summary>
    private readonly TimeSpan _latest;

    /// <summary>From one picture to the next, when the screen changes all the time.</summary>
    private readonly TimeSpan _step;

    /// <param name="displayRate">Pictures per second the display shows; 0 when unknown.</param>
    /// <param name="fps">Pictures per second asked for.</param>
    public FramePace(double displayRate, int fps)
    {
        // Some virtual displays name a rate far below the one they have, or none.
        if (displayRate < 50) displayRate = Math.Max(displayRate, fps);
        // Rather up to 1.7 times the rate than much less: 60 of a 100 Hz display can only be 100 or 50.
        var step = Math.Max(1, Math.Floor(displayRate / fps + 0.3));
        Rate = (int)Math.Round(displayRate / step);
        // Halfway between the one before and the right one, but what comes besides a window's own pictures (its cursor)
        // must not add up to more than the rate. And never much more than was asked for, whatever the display claims.
        _soonest = TimeSpan.FromSeconds(Math.Max(Math.Max(step - 0.5, step * 0.8) / displayRate, 1 / (1.8 * fps)));
        _latest = TimeSpan.FromSeconds((step + 0.5) / displayRate);
        _step = TimeSpan.FromSeconds(step / displayRate);
    }

    /// <summary>Pictures per second there will be at most.</summary>
    public int Rate { get; }

    /// <summary>When a picture that appeared at <paramref name="shown"/> goes out, the one before having counted as from <paramref name="before"/>.</summary>
    public TimeSpan Due(TimeSpan? before, TimeSpan shown) =>
        before is not { } last || shown - last >= _soonest ? shown : last + _latest;

    /// <summary>
    /// What the picture that went out counts as for the next: when it appeared, or, taken early for want of a right one,
    /// when that would have. Else a screen that misses a refresh now and then would be taken almost every time.
    /// </summary>
    public TimeSpan CountsAs(TimeSpan? before, TimeSpan shown) =>
        before is not { } last || shown - last >= _soonest ? shown : last + _step;
}
