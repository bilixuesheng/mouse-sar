using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>What the 独立光标 renderer draws for one cursor in one frame.</summary>
/// <param name="X">Hotspot position in virtual-desktop pixels (fractional while animating).</param>
/// <param name="Scale">1 normally; dips briefly when the cursor clicks.</param>
/// <param name="BlurX">Motion blur: the distance (pixels) the cursor covered in the last frame's time, X.</param>
/// <param name="BlurY">Motion blur, Y.</param>
/// <param name="Label">The device name to show beside the cursor, or null.</param>
/// <param name="Angle">Tilt in degrees around the hotspot, clockwise: the cursor leans into its motion and sways back.</param>
/// <param name="Size">光标大小 the user chose: 1 is the normal size.</param>
/// <param name="Window">The window this cursor belongs to (单独控制窗口): it is drawn on that one alone. 0: on top of everything.</param>
/// <param name="LabelSize">How big the label is: 1 is the normal size.</param>
/// <param name="LabelRgb">What the label is filled with.</param>
/// <param name="LeftOut">Its 手机端 draws it over the picture itself (<see cref="DrawOwnCursor"/>): it is on this screen, but not in a 投屏.</param>
public sealed record CursorVisual(
    int DeviceId, double X, double Y, CursorStyle Style, double Scale, double BlurX, double BlurY,
    int EdgeRgb, int GlowRgb, int GlowStrength, string? Label, double Angle = 0, double Size = 1, uint Window = 0,
    bool LeftOut = false, double LabelSize = 1, int LabelRgb = CursorLabel.DefaultFill)
{
    /// <summary>The longest motion blur there is, in pixels.</summary>
    public const double MaxBlur = 140;

    /// <summary>
    /// The longest streak a renderer should draw, in cursor sizes: 设置 on the phone previews the cursor with the same
    /// limit, so both look alike whatever the display scaling and 光标大小.
    /// </summary>
    public const double MaxBlurSizes = 1.8;
}

/// <summary>
/// The 独立光标 of every 手机端 in that 光标模式, and the 瞬移点击 arbiter they share (ADR 0001).
/// <list type="bullet">
/// <item>Moving one only changes where it is drawn. What is drawn follows the real position on a short spring, and at the
/// pace the finger had (<see cref="MoveTimes"/>), so moves that arrive unevenly over Wi-Fi still look like one even motion;
/// clicks always use the real position.</item>
/// <item>A click moves the system cursor to it, presses, releases and moves the system cursor back. Only one device
/// owns the system cursor at a time: while a button is held (a drag) it follows that cursor; other devices' clicks
/// wait in a queue and run in order.</item>
/// <item>触屏输入 takes the system cursor along as well: Windows clicks and drags with it for programs that only know a
/// mouse, a moment after the touch. Once the last finger is up it goes back to where the person at the PC left it.</item>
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

    /// <summary>
    /// How long the motion blur "shutter" is open: the streak covers this much of the recent travel. The renderer also
    /// limits it to a little over the cursor's own size (<see cref="CursorVisual.MaxBlurSizes"/>).
    /// </summary>
    public static readonly TimeSpan Exposure = TimeSpan.FromMilliseconds(14);

    /// <summary>
    /// The spring (per ms, critically damped, so it never overshoots) that the drawn cursor follows the real one on. It
    /// trails by about 15 ms; a stiffer one lets the unevenness of Wi-Fi through. Of moves that say when they were made
    /// little of that is left, and by as much as those wait for each other it trails less.
    /// </summary>
    private const double FollowOmega = 0.1, TimedFollowOmega = 0.15;

    /// <summary>
    /// Between two moves the cursor carries on at the speed of the last <see cref="Recent"/>, for at most
    /// <see cref="Bridge"/>. Without it the spring would chase a staircase, and need to be softer to look as even.
    /// </summary>
    private static readonly TimeSpan Recent = TimeSpan.FromMilliseconds(24), Bridge = TimeSpan.FromMilliseconds(12);

    /// <summary>Moves further apart than this are not one motion: the finger had stopped.</summary>
    private static readonly TimeSpan OneMotion = TimeSpan.FromMilliseconds(50);

    /// <summary>Tilt per unit of horizontal speed (degrees per pixel/ms), and its limit.</summary>
    public const double TiltPerSpeed = 14, MaxTilt = 35;

    /// <summary>The tilt spring: natural frequency (rad/s) and damping ratio; well under 1 so it sways past upright.</summary>
    public const double SpringOmega = 14, SpringDamping = 0.36;

    /// <summary>
    /// After the last finger is up, how long the system cursor still stays (a program that takes the touch as a click may
    /// ask where the mouse is), and until when a program that is slow to take the touch may move it.
    /// </summary>
    private static readonly TimeSpan TouchTaken = TimeSpan.FromMilliseconds(100), TouchOver = TimeSpan.FromSeconds(1);

    /// <summary>How far (pixels) from the finger Windows may put the system cursor: it aims at the control under the finger.</summary>
    private const int TouchAim = 40;

    private readonly Dictionary<int, Cursor> _cursors = [];
    private readonly Queue<(Cursor Cursor, Action Action)> _waiting = new();
    private Cursor? _owner;
    private (int X, int Y) _restoreTo;

    /// <summary>Where the system cursor was before 触屏输入; null when no touch has it, or may still get it.</summary>
    private (int X, int Y)? _beforeTouch;
    private readonly HashSet<int> _fingers = [];
    private readonly Queue<(int X, int Y)> _touched = [];
    private TimeSpan _lifted;
    private bool _shownAgain;

    private sealed class Cursor(int deviceId, string name, double x, double y)
    {
        public int DeviceId { get; } = deviceId;
        public string Name { get; set; } = name;
        public double X { get; set; } = x;
        public double Y { get; set; } = y;
        public CursorAppearance Appearance { get; set; } = CursorAppearance.Default;

        /// <summary>What the phone chose for the label; without, it is as big as the cursor.</summary>
        public CursorLabel? Label { get; set; }
        public CursorStyle Style { get; set; } = CursorStyle.Arrow;
        public (double X, double Y)? StyleKnownAt { get; set; }
        public TimeSpan LastMove { get; set; } = TimeSpan.MinValue / 2;

        /// <summary>Where the cursor is drawn, and how fast it moved there since the frame before (pixels/ms).</summary>
        public (double X, double Y) Drawn { get; set; } = (x, y);
        public (double X, double Y) Speed { get; set; }

        /// <summary>The follow spring's own velocity (pixels/ms).</summary>
        public (double X, double Y) Pull { get; set; }

        /// <summary>When the moves of its 手机端 should be seen; null while that does not say when it made them.</summary>
        public MoveTimes? Times { get; set; }

        /// <summary>Moves that are in the position already, but should be seen only at a time to come; oldest first.</summary>
        public Queue<(TimeSpan At, double X, double Y)> Coming { get; } = [];

        /// <summary>When the last one of them should be seen, and when the last of <see cref="Moves"/> should have been.</summary>
        public TimeSpan LastComing { get; set; } = TimeSpan.MinValue / 2;
        public TimeSpan LastSeen { get; set; } = TimeSpan.MinValue / 2;

        /// <summary>How far it moved, and when that should have been seen, over the last <see cref="Recent"/>; oldest first.</summary>
        public Queue<(TimeSpan At, double X, double Y)> Moves { get; } = [];
        public TimeSpan? ClickStart { get; set; }
        public (double X0, double Y0, double X1, double Y1, TimeSpan Start)? Flight { get; set; }
        public List<MouseButton> Held { get; } = [];
        public bool Gone { get; set; }

        /// <summary>单独控制窗口: the window it stays on, and where that is.</summary>
        public (uint Id, WindowPlace Place)? Window { get; set; }
        public double Angle { get; set; }
        public double AngularVelocity { get; set; }
        public TimeSpan? LastFrame { get; set; }
    }

    public bool Has(int deviceId) => _cursors.ContainsKey(deviceId);

    /// <summary>Where the device's cursor really is (not where it is drawn mid-animation); null when it has none.</summary>
    public (double X, double Y)? Position(int deviceId) => _cursors.TryGetValue(deviceId, out var cursor) ? (cursor.X, cursor.Y) : null;

    public CursorStyle Style(int deviceId) => _cursors.TryGetValue(deviceId, out var cursor) ? cursor.Style : CursorStyle.Arrow;

    /// <summary>Gives the device a cursor, starting where the system cursor is.</summary>
    public void Add(int deviceId, string name, CursorAppearance appearance, CursorLabel? label)
    {
        if (_cursors.ContainsKey(deviceId)) return;
        var (x, y) = MousePosition();
        _cursors[deviceId] = new Cursor(deviceId, name, x, y) { Appearance = appearance, Label = label };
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

    public void SetLabel(int deviceId, CursorLabel label)
    {
        if (_cursors.TryGetValue(deviceId, out var cursor)) cursor.Label = label;
    }

    /// <param name="madeAt">When the finger did, by the 手机端's clock, if it said so.</param>
    public void MoveBy(int deviceId, int dx, int dy, uint? madeAt = null)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor)) return;
        var (left, top, width, height) = cursor.Window is { Place: var on } ? (on.Left, on.Top, on.Width, on.Height) : desktop.VirtualScreen();
        var x = Math.Clamp(cursor.X + dx, left, left + width - 1);
        var y = Math.Clamp(cursor.Y + dy, top, top + height - 1);
        cursor.LastMove = clock();
        cursor.Times = madeAt is null ? null : cursor.Times ?? new MoveTimes();
        var due = madeAt is { } made ? cursor.Times!.Due(made, cursor.LastMove) : cursor.LastMove;
        cursor.LastComing = due > cursor.LastComing ? due : cursor.LastComing;
        cursor.Coming.Enqueue((cursor.LastComing, x - cursor.X, y - cursor.Y)); // at an edge, less than the finger moved
        (cursor.X, cursor.Y) = (x, y);
        cursor.Flight = null;
        if (_owner == cursor) desktop.SetCursorPosition(Round(x), Round(y));
    }

    /// <summary>
    /// 单独控制窗口: keeps the device's cursor on a window, which may move: the cursor goes along with it. One that is
    /// elsewhere appears in the window's middle.
    /// </summary>
    public void KeepOn(int deviceId, uint window, WindowPlace place)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor) || cursor.Window == (window, place)) return;
        if (cursor.Window is { } before && before.Id == window)
        {
            var (dx, dy) = (place.Left - before.Place.Left, place.Top - before.Place.Top);
            var x = Math.Clamp(cursor.X + dx, place.Left, place.Left + Math.Max(0, place.Width - 1));
            var y = Math.Clamp(cursor.Y + dy, place.Top, place.Top + Math.Max(0, place.Height - 1));
            (cursor.X, cursor.Y) = (x, y);
            cursor.Drawn = (cursor.Drawn.X + dx, cursor.Drawn.Y + dy);
        }
        else if (!place.Contains(cursor.X, cursor.Y))
        {
            (cursor.X, cursor.Y) = (place.Left + place.Width / 2, place.Top + place.Height / 2);
            (cursor.Drawn, cursor.Pull, cursor.Flight) = ((cursor.X, cursor.Y), (0, 0), null);
            cursor.Coming.Clear();
        }
        cursor.Window = (window, place);
    }

    /// <summary>The device's cursor may go anywhere again.</summary>
    public void LetGo(int deviceId)
    {
        if (_cursors.TryGetValue(deviceId, out var cursor)) cursor.Window = null;
    }

    /// <summary>Shows a click that something else carries out.</summary>
    public void ShowClick(int deviceId)
    {
        if (_cursors.TryGetValue(deviceId, out var cursor)) cursor.ClickStart = clock();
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
        var (fromX, fromY) = cursor.LastFrame is null ? (cursor.X, cursor.Y) : cursor.Drawn;
        cursor.Flight = (fromX, fromY, x, y, clock());
        cursor.ClickStart = clock() + FlightDuration;
        (cursor.X, cursor.Y) = (x, y);
        cursor.Coming.Clear();
    }

    /// <summary>触屏输入: the finger the cursor flew to has moved. Mid-flight the cursor heads for the new spot instead.</summary>
    public void FollowTo(int deviceId, int x, int y)
    {
        if (!_cursors.TryGetValue(deviceId, out var cursor) || (cursor.X, cursor.Y) == (x, y)) return;
        (cursor.X, cursor.Y) = (x, y);
        (cursor.LastMove, cursor.Times) = (clock(), null);
        if (cursor.Flight is { } f) cursor.Flight = f with { X1 = x, Y1 = y };
    }

    /// <summary>触屏输入 of a device with a cursor, before it is injected: remembers where the system cursor was.</summary>
    /// <param name="pointer">The finger; unique among all devices.</param>
    public void Touching(int pointer, int x, int y)
    {
        if (_fingers.Add(pointer)) _beforeTouch = _owner is null ? MousePosition() : _restoreTo;
        _touched.Enqueue((x, y));
        if (_touched.Count > 256) _touched.Dequeue();
    }

    public void Lifted(int pointer)
    {
        if (_fingers.Remove(pointer)) (_lifted, _shownAgain) = (clock(), false);
    }

    /// <summary>
    /// Puts the system cursor back after 触屏输入, and shows it again. Call about 30 times a second: programs take a touch when they get to it.
    /// If somebody has moved the mouse since, it stays there.
    /// </summary>
    /// <param name="now">Nobody will call this again: no waiting for programs.</param>
    public void BringMouseBack(bool now = false)
    {
        if (_beforeTouch is not { } before || _fingers.Count > 0) return;
        var since = clock() - _lifted;
        if (since < TouchTaken && !now) return;
        var to = _owner is { } owner ? (Round(owner.X), Round(owner.Y)) : before;
        var at = desktop.GetCursorPosition();
        var taken = IsTouched(at);
        if (at != to && taken)
        {
            desktop.SetCursorPosition(to.Item1, to.Item2);
            _shownAgain = false;
        }
        if (!_shownAgain && (at == to || taken) && _owner is null)
        {
            // Windows hides the mouse because of the touch, until it moves for real.
            desktop.MoveCursorBy(1, 0);
            desktop.MoveCursorBy(-1, 0);
            _shownAgain = true;
        }
        if (since < TouchOver && (at == to || taken) && !now) return;
        _beforeTouch = null;
        _touched.Clear();
    }

    /// <summary>Where the person at the PC left the system cursor, also while a touch has it.</summary>
    private (int X, int Y) MousePosition()
    {
        var at = desktop.GetCursorPosition();
        return _beforeTouch is { } before && IsTouched(at) ? before : at;
    }

    private bool IsTouched((int X, int Y) at) => _touched.Any(t => Math.Abs(t.X - at.X) <= TouchAim && Math.Abs(t.Y - at.Y) <= TouchAim);

    /// <summary>Cursors that came to rest somewhere new, and where: their style should be inferred there.</summary>
    public IReadOnlyList<(int DeviceId, uint Window, double X, double Y)> StylesToInfer()
    {
        var now = clock();
        return [.. _cursors.Values
            .Where(c => now - c.LastMove >= RestBeforeInference)
            .Where(c => c.Flight is not { } f || now - f.Start >= FlightDuration)
            .Where(c => c.StyleKnownAt != (c.X, c.Y))
            .Select(c => (c.DeviceId, c.Window?.Id ?? 0, c.X, c.Y))];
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
    /// What to draw now. Also advances each cursor's motion and tilt, so call it once per displayed frame (the renderer
    /// does).
    /// </summary>
    public IReadOnlyList<CursorVisual> Frame()
    {
        var now = clock();
        return [.. _cursors.Values.Select(c =>
        {
            Advance(c, now);
            var (blurX, blurY) = (c.Speed.X * Exposure.TotalMilliseconds, c.Speed.Y * Exposure.TotalMilliseconds);
            // Past the limit the streak gets no longer, but keeps its direction.
            var shorten = Math.Min(1, CursorVisual.MaxBlur / Math.Max(Math.Sqrt(blurX * blurX + blurY * blurY), 1e-9));
            var a = c.Appearance;
            return new CursorVisual(c.DeviceId, c.Drawn.X, c.Drawn.Y, c.Style, ClickScaleAt(c, now), blurX * shorten, blurY * shorten,
                a.EdgeRgb, a.GlowRgb, a.GlowStrength, a.ShowLabel ? c.Name : null, c.Angle, a.SizePercent / 100.0, c.Window?.Id ?? 0,
                LabelSize: (c.Label?.SizePercent ?? a.SizePercent) / 100.0, LabelRgb: c.Label?.FillRgb ?? CursorLabel.DefaultFill);
        })];
    }

    /// <summary>Moves the drawn cursor on to <paramref name="now"/>: along its flight, or after the real position.</summary>
    private static void Advance(Cursor c, TimeSpan now)
    {
        var ms = c.LastFrame is { } last ? (now - last).TotalMilliseconds : 0;
        var before = c.Drawn;
        if (c.Flight is { } f && now - f.Start < FlightDuration)
        {
            c.Drawn = OnFlight(f, now);
        }
        else if (c.Flight is not null || c.LastFrame is null) // landed, or never drawn before
        {
            (c.Flight, c.Drawn, c.Pull) = (null, (c.X, c.Y), (0, 0));
            c.Coming.Clear();
        }
        else
        {
            var omega = c.Times is null ? FollowOmega : TimedFollowOmega;
            var to = Seen(c, now);
            var (x, pullX) = Follow(before.X, c.Pull.X, to.X, ms, omega);
            var (y, pullY) = Follow(before.Y, c.Pull.Y, to.Y, ms, omega);
            (c.Drawn, c.Pull) = ((x, y), (pullX, pullY));
        }
        // Tilt and streak come from what was really covered since the last frame.
        if (c.LastFrame is null) c.Speed = (0, 0);
        else if (ms > 0) c.Speed = ((c.Drawn.X - before.X) / ms, (c.Drawn.Y - before.Y) / ms);
        c.LastFrame = now;
        StepTilt(c, Math.Clamp(c.Speed.X * TiltPerSpeed, -MaxTilt, MaxTilt), ms / 1000);
    }

    /// <summary>Where the finger has the cursor at the time that should be seen <paramref name="now"/>, also between two moves.</summary>
    private static (double X, double Y) Seen(Cursor c, TimeSpan now)
    {
        while (c.Coming.TryPeek(out var due) && due.At <= now)
        {
            c.Moves.Enqueue(c.Coming.Dequeue());
            c.LastSeen = due.At;
        }
        var ahead = Ahead(c, now);
        if (!c.Coming.TryPeek(out var next)) return (c.X + ahead.X, c.Y + ahead.Y);
        var share = next.At - c.LastSeen < OneMotion ? (now - c.LastSeen) / (next.At - c.LastSeen) : 0;
        var (x, y) = (c.X + next.X * share, c.Y + next.Y * share);
        foreach (var move in c.Coming) (x, y) = (x - move.X, y - move.Y);
        return (x, y);
    }

    /// <summary>
    /// How far the cursor will have got since its last move, if it goes on as it did. Nothing without at least two moves
    /// to tell a speed from, and nothing once it rests.
    /// </summary>
    private static (double X, double Y) Ahead(Cursor c, TimeSpan now)
    {
        while (c.Moves.TryPeek(out var old) && now - old.At > Recent) c.Moves.Dequeue();
        if (!c.Moves.TryPeek(out var first)) return (0, 0);
        double x = 0, y = 0;
        foreach (var move in c.Moves)
        {
            // What came with the first one was travelled before it.
            if (move.At == first.At) continue;
            x += move.X;
            y += move.Y;
        }
        var share = Math.Min(1, (now - c.LastSeen) / Bridge) * (Bridge / Recent);
        return (x * share, y * share);
    }

    /// <summary>A critically damped spring from (position, velocity) toward a target, solved exactly for any time step.</summary>
    private static (double Position, double Velocity) Follow(double position, double velocity, double target, double ms, double omega)
    {
        var offset = position - target;
        var slope = velocity + omega * offset;
        var decay = Math.Exp(-omega * ms);
        var left = (offset + slope * ms) * decay;
        var speed = (slope - omega * (offset + slope * ms)) * decay;
        // Close enough: stop, so a resting cursor needs no more drawing.
        return Math.Abs(left) < 0.1 && Math.Abs(speed) < 0.005 ? (target, 0) : (target + left, speed);
    }

    /// <summary>Moves the tilt toward <paramref name="target"/> with a damped spring (small fixed steps for stability).</summary>
    private static void StepTilt(Cursor c, double target, double seconds)
    {
        for (var left = Math.Min(seconds, 0.5); left > 0; left -= 0.004)
        {
            var dt = Math.Min(0.004, left);
            var acceleration = SpringOmega * SpringOmega * (target - c.Angle) - 2 * SpringDamping * SpringOmega * c.AngularVelocity;
            c.AngularVelocity += acceleration * dt;
            c.Angle += c.AngularVelocity * dt;
        }
        // It would go on swaying by less and less for minutes: stop, so a resting cursor needs no more drawing.
        if (target == 0 && Math.Abs(c.Angle) < 0.05 && Math.Abs(c.AngularVelocity) < 0.5) (c.Angle, c.AngularVelocity) = (0, 0);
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

    /// <summary>A point on a flight curve: ease-in-out along a gentle arc.</summary>
    private static (double X, double Y) OnFlight((double X0, double Y0, double X1, double Y1, TimeSpan Start) f, TimeSpan now)
    {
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

    /// <summary>
    /// 瞬移: remember where the system cursor is and move it to this cursor. It is hidden until it is back, or it would
    /// flash up beside the 独立光标.
    /// </summary>
    private void Take(Cursor cursor)
    {
        if (_owner != cursor)
        {
            _owner = cursor;
            _restoreTo = MousePosition();
            desktop.ShowSystemCursor(false);
        }
        desktop.SetCursorPosition(Round(cursor.X), Round(cursor.Y));
    }

    /// <summary>Moves the system cursor back and lets the next queued click run.</summary>
    private void ReleaseOwnership()
    {
        desktop.SetCursorPosition(_restoreTo.X, _restoreTo.Y);
        desktop.ShowSystemCursor(true);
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
