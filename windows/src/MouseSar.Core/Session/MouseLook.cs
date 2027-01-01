using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>
/// 鼠标换装: what the PC's own system cursor should look like at each moment, as a 独立光标 of the usual look would, with the
/// same streak, sway and click. The mouse itself stays what it is: nothing here moves it.
/// </summary>
public sealed class MouseLook(Func<TimeSpan> clock)
{
    /// <summary>
    /// What the speed is measured over. A mouse reports whole pixels, and not in step with the display: from one frame to
    /// the next the streak would flicker.
    /// </summary>
    private static readonly TimeSpan Recent = TimeSpan.FromMilliseconds(35);

    /// <summary>Frames further apart than this: it rested in between, which is not a slow motion.</summary>
    private static readonly TimeSpan Rested = TimeSpan.FromMilliseconds(100);

    private readonly Queue<(TimeSpan At, int X, int Y)> _been = [];
    private CursorMotion _motion = new();
    private TimeSpan? _click;
    private (TimeSpan At, int X, int Y)? _last;

    /// <summary>What to draw now that the mouse is at a point. Call it for every frame that is drawn until it <see cref="Rests"/>.</summary>
    /// <param name="clicked">A button went down since the frame before.</param>
    /// <param name="size">1 is the normal size.</param>
    public CursorVisual Frame(int x, int y, CursorStyle style, bool clicked, double size = 1)
    {
        var now = clock();
        if (clicked) _click = now;
        else if (now - _click >= CursorMotion.ClickAnimation) _click = null;
        var last = _last ?? (now, x, y);
        if (_last is null || now - last.At > Rested)
        {
            _been.Clear();
            _been.Enqueue(last with { At = now });
        }
        while (_been.Count > 1 && now - _been.Peek().At > Recent) _been.Dequeue();
        var from = _been.Peek();
        var since = (now - from.At).TotalMilliseconds;
        if (since > 0) _motion.Step((x - from.X) / since, (y - from.Y) / since, (now - last.At).TotalMilliseconds);
        _last = (now, x, y);
        _been.Enqueue((now, x, y));
        Rests = _click is null && (from.X, from.Y) == (x, y) && _motion is { Angle: 0, Blur: (0, 0) };
        return Look(style, size) with { X = x, Y = y, Scale = CursorMotion.ScaleAt(_click, now), BlurX = _motion.Blur.X, BlurY = _motion.Blur.Y, Angle = _motion.Angle };
    }

    /// <summary>Whether the last frame shows it as it stays until something happens to the mouse.</summary>
    public bool Rests { get; private set; }

    /// <summary>A cursor at rest.</summary>
    public static CursorVisual Look(CursorStyle style, double size = 1)
    {
        var usual = CursorAppearance.Default;
        return new CursorVisual(0, 0, 0, style, 1, 0, 0, usual.EdgeRgb, usual.GlowRgb, usual.GlowStrength, null, Size: size);
    }

    /// <summary>The cursor was out of sight: where it went meanwhile is no motion of it.</summary>
    public void Forget() => (_motion, _click, _last) = (new(), null, null);
}
