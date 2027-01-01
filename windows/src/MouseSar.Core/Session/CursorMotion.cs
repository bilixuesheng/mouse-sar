namespace MouseSar.Core.Session;

/// <summary>
/// How a cursor shows that it moves and clicks: it leans into its motion and sways back, leaves a streak, and dips briefly
/// for a click. The same for every 独立光标 and for the system cursor in that look (<see cref="MouseLook"/>).
/// </summary>
internal sealed class CursorMotion
{
    public static readonly TimeSpan ClickAnimation = TimeSpan.FromMilliseconds(220);
    private const double ClickScale = 0.78;

    /// <summary>
    /// How long the motion blur "shutter" is open: the streak covers this much of the recent travel. The renderer also
    /// limits it to a little over the cursor's own size (<see cref="CursorVisual.MaxBlurSizes"/>).
    /// </summary>
    private static readonly TimeSpan Exposure = TimeSpan.FromMilliseconds(14);

    /// <summary>Tilt per unit of horizontal speed (degrees per pixel/ms), and its limit.</summary>
    private const double TiltPerSpeed = 14, MaxTilt = 35;

    /// <summary>The tilt spring: natural frequency (rad/s) and damping ratio; well under 1 so it sways past upright.</summary>
    private const double SpringOmega = 14, SpringDamping = 0.36;

    private (double X, double Y) _speed;
    private double _turning;

    /// <summary>Tilt in degrees, clockwise.</summary>
    public double Angle { get; private set; }

    /// <summary>The streak, in pixels. Past the limit it gets no longer, but keeps its direction.</summary>
    public (double X, double Y) Blur
    {
        get
        {
            var (x, y) = (_speed.X * Exposure.TotalMilliseconds, _speed.Y * Exposure.TotalMilliseconds);
            var shorten = Math.Min(1, CursorVisual.MaxBlur / Math.Max(Math.Sqrt(x * x + y * y), 1e-9));
            return (x * shorten, y * shorten);
        }
    }

    /// <summary>The next frame, <paramref name="ms"/> after the one before, in which the cursor moved this fast (pixels/ms).</summary>
    public void Step(double speedX, double speedY, double ms)
    {
        _speed = (speedX, speedY);
        var target = Math.Clamp(speedX * TiltPerSpeed, -MaxTilt, MaxTilt);
        // Small fixed steps, for stability.
        for (var left = Math.Min(ms / 1000, 0.5); left > 0; left -= 0.004)
        {
            var dt = Math.Min(0.004, left);
            _turning += (SpringOmega * SpringOmega * (target - Angle) - 2 * SpringDamping * SpringOmega * _turning) * dt;
            Angle += _turning * dt;
        }
        // It would go on swaying by less and less for minutes: stop, so a resting cursor needs no more drawing.
        if (target == 0 && Math.Abs(Angle) < 0.05 && Math.Abs(_turning) < 0.5) (Angle, _turning) = (0, 0);
    }

    /// <summary>How big the cursor is after a click: dips from 1 and comes back, half a sine.</summary>
    public static double ScaleAt(TimeSpan? click, TimeSpan now)
    {
        if (click is not { } start || now < start || now - start >= ClickAnimation) return 1;
        return 1 - (1 - ClickScale) * Math.Sin(Math.PI * ((now - start) / ClickAnimation));
    }
}
