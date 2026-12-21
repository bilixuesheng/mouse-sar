using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>What the 独立光标 renderer draws for one cursor in one frame.</summary>
/// <param name="X">Hotspot position in virtual-desktop pixels (fractional while animating).</param>
/// <param name="Scale">1 normally; dips briefly when the cursor clicks.</param>
/// <param name="BlurX">Motion blur: the distance (pixels) the cursor covered in the last frame's time, X.</param>
/// <param name="BlurY">Motion blur, Y.</param>
/// <param name="Label">The device name to show beside the cursor, or null.</param>
/// <param name="Angle">Tilt in degrees around the hotspot, clockwise: the cursor leans into its motion and sways back.</param>
public sealed record CursorVisual(
    int DeviceId, double X, double Y, CursorStyle Style, double Scale, double BlurX, double BlurY,
    int EdgeRgb, int GlowRgb, int GlowStrength, string? Label, double Angle = 0);

/// <summary>
/// The 独立光标 of every 手机端 in that 光标模式, and the 瞬移点击 arbiter they share (ADR 0001).
/// <list type="bullet">
/// <item>Moving one only changes where it is drawn.</item>
/// <item>A click moves the system cursor to it, presses, releases and moves the system cursor back. Only one device
/// owns the system cursor at a time: while a button is held (a drag) it follows that cursor; other devices' clicks
/// wait in a queue and run in order.</item>
/// <item>Styles: when a cursor rests, the style under it is inferred through the port; anything unknown or
/// program-specific shows as the arrow. During a 瞬移点击 the real cursor shape is read and replaces the guess.</item>
/// </list>
/// Not thread-safe: the 会话核心 calls it under its lock.
/// </summary>
internal sealed class CursorField(IDesktopPort desktop, Func<TimeSpan> clock)
{
    public static readonly TimeSpan ClickAnimation = TimeSpan.FromMilliseconds(220);
    public static readonly TimeSpan FlightDuration = TimeSpan.FromMilliseconds(300);
    public const double ClickScale = 0.78;
    private static readonly TimeSpan RestBeforeInference = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan BlurFade = TimeSpan.FromMilliseconds(70);

    /// <summary>How long the motion blur "shutter" is open: the streak covers this much of the recent travel.</summary>
    private static readonly TimeSpan Exposure = TimeSpan.FromMilliseconds(28);

    private const double MaxBlur = 140;

    /// <summary>Tilt per unit of horizontal speed (degrees per pixel/ms), and its limit.</summary>
    public const double TiltPerSpeed = 14, MaxTilt = 35;

    /// <summary>The tilt spring: natural frequency (rad/s) and damping ratio; well under 1 so it sways past upright.</summary>
    public const double SpringOmega = 14, SpringDamping = 0.36;

    private readonly Dictionary<int, Cursor> _cursors = [];
    private readonly Queue<(Cursor Cursor, Action Action)> _waiting = new();
    private Cursor? _owner;
    private (int X, int Y) _restoreTo;

    private sealed class Cursor(int deviceId, string name, double x, double y)
    {
        public int DeviceId { get; } = deviceId;
        public string Name { get; set; } = name;
        public double X { get; set; } = x;
        public double Y { get; set; } = y;
        public CursorAppearance Appearance { get; set; } = CursorAppearance.Default;
        public CursorStyle Style { get; set; } = CursorStyle.Arrow;
        public (double X, double Y)? StyleKnownAt { get; set; }
        public TimeSpan LastMove { get; set; } = TimeSpan.MinValue / 2;
        public (double X, double Y) Velocity { get; set; }
        public TimeSpan? ClickStart { get; set; }
        public (double X0, double Y0, double X1, double Y1, TimeSpan Start)? Flight { get; set; }
        public List<MouseButton> Held { get; } = [];
        public bool Gone { get; set; }
        public double Angle { get; set; }
        public double AngularVelocity { get; set; }
        public TimeSpan? LastFrame { get; set; }
    }

    public bool Has(int deviceId) => _cursors.ContainsKey(deviceId);

    /// <summary>Gives the device a cursor, starting where the system cursor is.</summary>
    public void Add(int deviceId, string name, CursorAppearance appearance)
    {
        if (_cursors.ContainsKey(deviceId)) return;
        var (x, y) = desktop.GetCursorPosition();
        _cursors[deviceId] = new Cursor(deviceId, name, x, y) { Appearance = appearance };
    }

    /// <summary>Takes the device's cursor away, finishing (releasing) anything it holds.</summary>
    public void Remove(int deviceId)
    {
        if (!_cursors.Remove(deviceId, out var cursor)) return;
        cursor.Gone = true;
        if (_owner == cursor)
        {
            foreach (var button in cursor.Held) desktop.ReleaseButton(button);
            cursor.Held.Clear();
            ReleaseOwnership();
        }
    }

    public void Rename(int deviceId, string name)
    {
        if (_cursors.TryGetValue(deviceId, out var cursor)) cursor.Name = name;
    }

    public void SetAppearance(int deviceId, CursorAppearance appearance)
    {
        if (_cursors.TryGetValue(deviceId, out var cursor)) cursor.Appearance = appearance;
    }

    public void MoveBy(int deviceId, int dx, int dy)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        var now = clock();
        var (left, top, width, height) = desktop.VirtualScreen();
        var x = Math.Clamp(cursor.X + dx, left, left + width - 1);
        var y = Math.Clamp(cursor.Y + dy, top, top + height - 1);
        var dt = Math.Max((now - cursor.LastMove).TotalMilliseconds, 8);
        cursor.Velocity = dt > 200 ? (0, 0) : ((x - cursor.X) / dt, (y - cursor.Y) / dt);
        (cursor.X, cursor.Y) = (x, y);
        cursor.LastMove = now;
        cursor.Flight = null;
        if (_owner == cursor) desktop.SetCursorPosition(Round(x), Round(y));
    }

    public void Press(int deviceId, MouseButton button)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        RunOrQueue(cursor, () =>
        {
            Take(cursor);
            desktop.PressButton(button);
            if (!cursor.Held.Contains(button)) cursor.Held.Add(button);
            cursor.ClickStart = clock();
        });
    }

    public void Release(int deviceId, MouseButton button)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        RunOrQueue(cursor, () =>
        {
            if (_owner != cursor) return; // its press never happened
            desktop.SetCursorPosition(Round(cursor.X), Round(cursor.Y));
            desktop.ReleaseButton(button);
            cursor.Held.Remove(button);
            if (cursor.Held.Count == 0)
            {
                CorrectStyle(cursor);
                ReleaseOwnership();
            }
        });
    }

    /// <summary>Wheel (or Ctrl+wheel) at the cursor: a 瞬移 there and back around it.</summary>
    public void Wheel(int deviceId, Action wheel)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        RunOrQueue(cursor, () =>
        {
            var alreadyOwner = _owner == cursor;
            Take(cursor);
            wheel();
            if (!alreadyOwner) ReleaseOwnership();
        });
    }

    /// <summary>触屏输入 landed at a point: the cursor flies there along a curve, then shows a click.</summary>
    public void FlyTo(int deviceId, int x, int y)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        var (fromX, fromY) = Position(cursor, clock());
        cursor.Flight = (fromX, fromY, x, y, clock());
        cursor.ClickStart = clock() + FlightDuration;
        (cursor.X, cursor.Y) = (x, y);
        cursor.Velocity = (0, 0);
    }

    /// <summary>Cursors that came to rest somewhere new, and where: their style should be inferred there.</summary>
    public IReadOnlyList<(int DeviceId, double X, double Y)> StylesToInfer()
    {
        var now = clock();
        return [.. _cursors.Values
            .Where(c => now - c.LastMove >= RestBeforeInference)
            .Where(c => c.Flight is not { } f || now - f.Start >= FlightDuration)
            .Where(c => c.StyleKnownAt != (c.X, c.Y))
            .Select(c => (c.DeviceId, c.X, c.Y))];
    }

    /// <summary>Applies an inferred style, unless the cursor has moved on since (then it will be asked again).</summary>
    public void ApplyInferredStyle(int deviceId, double x, double y, CursorStyle style)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor) || (cursor.X, cursor.Y) != (x, y)) return;
        if (cursor.StyleKnownAt == (x, y)) return; // a click's real cursor got there first
        cursor.Style = Shown(style);
        cursor.StyleKnownAt = (x, y);
    }

    /// <summary>
    /// What to draw now. Also advances each cursor's tilt spring, so call it once per displayed frame (the renderer
    /// does).
    /// </summary>
    public IReadOnlyList<CursorVisual> Frame()
    {
        var now = clock();
        return [.. _cursors.Values.Select(c =>
        {
            var (x, y) = Position(c, now);
            var velocity = VelocityAt(c, now);
            var blurX = Math.Clamp(velocity.X * Exposure.TotalMilliseconds, -MaxBlur, MaxBlur);
            var blurY = Math.Clamp(velocity.Y * Exposure.TotalMilliseconds, -MaxBlur, MaxBlur);
            StepTilt(c, Math.Clamp(velocity.X * TiltPerSpeed, -MaxTilt, MaxTilt), now);
            var a = c.Appearance;
            return new CursorVisual(c.DeviceId, x, y, c.Style, ClickScaleAt(c, now), blurX, blurY,
                a.EdgeRgb, a.GlowRgb, a.GlowStrength, a.ShowLabel ? c.Name : null, c.Angle);
        })];
    }

    /// <summary>Current speed (pixels/ms): from recent moves, or along the flight curve; zero at rest.</summary>
    private static (double X, double Y) VelocityAt(Cursor c, TimeSpan now)
    {
        if (c.Flight is { } f && now - f.Start < FlightDuration)
        {
            var ms = FlightDuration.TotalMilliseconds;
            return ((f.X1 - f.X0) / ms * 1.5, (f.Y1 - f.Y0) / ms * 1.5);
        }
        return now - c.LastMove < BlurFade ? c.Velocity : (0, 0);
    }

    /// <summary>Moves the tilt toward <paramref name="target"/> with a damped spring (small fixed steps for stability).</summary>
    private static void StepTilt(Cursor c, double target, TimeSpan now)
    {
        var elapsed = c.LastFrame is { } last ? Math.Min((now - last).TotalSeconds, 0.5) : 0;
        c.LastFrame = now;
        for (var left = elapsed; left > 0; left -= 0.004)
        {
            var dt = Math.Min(0.004, left);
            var acceleration = SpringOmega * SpringOmega * (target - c.Angle) - 2 * SpringDamping * SpringOmega * c.AngularVelocity;
            c.AngularVelocity += acceleration * dt;
            c.Angle += c.AngularVelocity * dt;
        }
    }

    /// <summary>
    /// The 1 → <see cref="ClickScale"/> → 1 dip after a click: a half sine over <see cref="ClickAnimation"/>.
    /// </summary>
    private static double ClickScaleAt(Cursor c, TimeSpan now)
    {
        if (c.ClickStart is not { } start || now < start || now - start >= ClickAnimation) return 1;
        var p = (now - start) / ClickAnimation;
        return 1 - (1 - ClickScale) * Math.Sin(Math.PI * p);
    }

    /// <summary>Where the cursor is drawn: on its flight curve (ease-in-out, a gentle arc) or where it is.</summary>
    private static (double X, double Y) Position(Cursor c, TimeSpan now)
    {
        if (c.Flight is not { } f || now - f.Start >= FlightDuration) return (c.X, c.Y);
        var p = Math.Max(0, (now - f.Start) / FlightDuration);
        var e = p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
        // Control point: the midpoint pushed sideways by a fifth of the distance.
        var (dx, dy) = (f.X1 - f.X0, f.Y1 - f.Y0);
        var (cx, cy) = ((f.X0 + f.X1) / 2 - dy * 0.2, (f.Y0 + f.Y1) / 2 + dx * 0.2);
        var u = 1 - e;
        return (u * u * f.X0 + 2 * u * e * cx + e * e * f.X1, u * u * f.Y0 + 2 * u * e * cy + e * e * f.Y1);
    }

    private void RunOrQueue(Cursor cursor, Action action)
    {
        if (_owner is null || _owner == cursor) action();
        else _waiting.Enqueue((cursor, action));
    }

    /// <summary>瞬移: remember where the system cursor is and move it to this cursor.</summary>
    private void Take(Cursor cursor)
    {
        if (_owner != cursor)
        {
            _owner = cursor;
            _restoreTo = desktop.GetCursorPosition();
        }
        desktop.SetCursorPosition(Round(cursor.X), Round(cursor.Y));
    }

    /// <summary>Moves the system cursor back and lets the next queued click run.</summary>
    private void ReleaseOwnership()
    {
        desktop.SetCursorPosition(_restoreTo.X, _restoreTo.Y);
        _owner = null;
        // Run waiting actions in order; once one takes the system cursor, only that device's next ones may follow.
        while (_waiting.TryPeek(out var next) && (_owner is null || _owner == next.Cursor))
        {
            _waiting.Dequeue();
            if (!next.Cursor.Gone) next.Action();
        }
    }

    /// <summary>The system cursor sat on this cursor's spot through the click: its real shape beats any guess.</summary>
    private void CorrectStyle(Cursor cursor)
    {
        cursor.Style = Shown(desktop.GetSystemCursorStyle());
        cursor.StyleKnownAt = (cursor.X, cursor.Y);
    }

    private static CursorStyle Shown(CursorStyle style) => style is CursorStyle.Unknown or CursorStyle.Custom ? CursorStyle.Arrow : style;

    private static int Round(double value) => (int)Math.Round(value);
}
