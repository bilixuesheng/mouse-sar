using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

/// <summary>独立光标: 瞬移点击, queueing, drags, per-frame state and style inference (fake clock).</summary>
public class CursorTests
{
    private const string PhoneA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string PhoneB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private readonly RecordingDesktopPort _desktop = new();
    private readonly SessionCore _session;
    private TimeSpan _now = TimeSpan.FromSeconds(10);

    public CursorTests() => _session = new SessionCore(_desktop, new SessionOptions
    {
        PairedDeviceStore = new InMemoryPairedDeviceStore([
            new PairedDevice(PhoneA, "手机 A", DateTimeOffset.UnixEpoch),
            new PairedDevice(PhoneB, "手机 B", DateTimeOffset.UnixEpoch),
        ]),
        Clock = () => _now,
    });

    private DeviceConnection Connect(string fingerprint, bool independent = true)
    {
        var device = _session.Accept(fingerprint);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        if (independent) device.Receive(new SetCursorMode(CursorMode.Independent));
        return device;
    }

    private void Wait(int ms) => _now += TimeSpan.FromMilliseconds(ms);

    private CursorVisual Visual(DeviceConnection device) => _session.CursorFrame().Single(v => v.DeviceId == device.Id);

    [Fact]
    public void Each_independent_cursor_moves_on_its_own_without_touching_the_system_cursor()
    {
        var a = Connect(PhoneA);
        var b = Connect(PhoneB);

        a.Receive(new RelativeMove(50, 0));
        b.Receive(new RelativeMove(0, -30));

        Assert.Empty(_desktop.Actions);
        Assert.Equal((150.0, 100.0), (Visual(a).X, Visual(a).Y));
        Assert.Equal((100.0, 70.0), (Visual(b).X, Visual(b).Y));
        Assert.Equal("手机 A", Visual(a).Label);
    }

    [Fact]
    public void A_click_teleports_the_system_cursor_there_clicks_and_moves_it_back()
    {
        var a = Connect(PhoneA);
        a.Receive(new RelativeMove(400, 200));
        _desktop.SystemCursor = (900, 700); // the person at the PC moved their mouse meanwhile

        a.Receive(new ButtonDown(MouseButton.Left));
        a.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal<DesktopAction>([
            new CursorSetTo(500, 300), new ButtonPressed(MouseButton.Left),
            new CursorSetTo(500, 300), new ButtonReleased(MouseButton.Left),
            new CursorSetTo(900, 700),
        ], _desktop.Actions);
    }

    [Fact]
    public void A_drag_keeps_the_system_cursor_until_the_button_lifts()
    {
        var a = Connect(PhoneA);
        a.Receive(new ButtonDown(MouseButton.Left));
        a.Receive(new RelativeMove(30, 0));
        a.Receive(new RelativeMove(30, 10));
        a.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal<DesktopAction>([
            new CursorSetTo(100, 100), new ButtonPressed(MouseButton.Left),
            new CursorSetTo(130, 100), new CursorSetTo(160, 110),
            new CursorSetTo(160, 110), new ButtonReleased(MouseButton.Left),
            new CursorSetTo(100, 100),
        ], _desktop.Actions);
    }

    [Fact]
    public void Clicks_from_other_devices_wait_until_the_drag_ends_then_run_in_order()
    {
        var a = Connect(PhoneA);
        var b = Connect(PhoneB);
        b.Receive(new RelativeMove(500, 0));
        a.Receive(new ButtonDown(MouseButton.Left));

        b.Receive(new ButtonDown(MouseButton.Right));
        b.Receive(new ButtonUp(MouseButton.Right));
        var whileDragging = _desktop.Actions.Count;
        a.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal(2, whileDragging); // only A's teleport and press so far
        Assert.Equal<DesktopAction>([
            new CursorSetTo(100, 100), new ButtonPressed(MouseButton.Left),
            new CursorSetTo(100, 100), new ButtonReleased(MouseButton.Left), new CursorSetTo(100, 100),
            new CursorSetTo(600, 100), new ButtonPressed(MouseButton.Right),
            new CursorSetTo(600, 100), new ButtonReleased(MouseButton.Right), new CursorSetTo(100, 100),
        ], _desktop.Actions);
    }

    [Fact]
    public void Takeover_and_independent_devices_work_side_by_side()
    {
        var takeover = Connect(PhoneA, independent: false);
        var independent = Connect(PhoneB);

        takeover.Receive(new RelativeMove(5, 5));
        independent.Receive(new RelativeMove(40, 0));
        takeover.Receive(new ButtonDown(MouseButton.Left));
        takeover.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal<DesktopAction>([
            new CursorMovedBy(5, 5), new ButtonPressed(MouseButton.Left), new ButtonReleased(MouseButton.Left),
        ], _desktop.Actions);
        Assert.Single(_session.CursorFrame());
    }

    [Fact]
    public void Scrolling_happens_under_the_independent_cursor()
    {
        var a = Connect(PhoneA);
        a.Receive(new RelativeMove(10, 20));

        a.Receive(new Scroll(0, -120));

        Assert.Equal<DesktopAction>([new CursorSetTo(110, 120), new WheelScrolled(0, -120), new CursorSetTo(100, 100)], _desktop.Actions);
    }

    [Fact]
    public void Leaving_mid_drag_releases_the_button_and_gives_the_cursor_back()
    {
        var a = Connect(PhoneA);
        a.Receive(new ButtonDown(MouseButton.Left));

        a.Close();

        Assert.Equal<DesktopAction>([
            new CursorSetTo(100, 100), new ButtonPressed(MouseButton.Left), new ButtonReleased(MouseButton.Left), new CursorSetTo(100, 100),
        ], _desktop.Actions);
        Assert.Empty(_session.CursorFrame());
    }

    [Fact]
    public void Switching_back_to_takeover_removes_the_cursor()
    {
        var a = Connect(PhoneA);

        a.Receive(new SetCursorMode(CursorMode.Takeover));
        a.Receive(new RelativeMove(3, 4));

        Assert.Empty(_session.CursorFrame());
        Assert.Equal<DesktopAction>([new CursorMovedBy(3, 4)], _desktop.Actions);
    }

    [Fact]
    public void A_click_shrinks_the_cursor_and_springs_back()
    {
        var a = Connect(PhoneA);
        a.Receive(new ButtonDown(MouseButton.Left));

        var start = Visual(a).Scale;
        Wait(110);
        var middle = Visual(a).Scale;
        Wait(110);
        var end = Visual(a).Scale;

        Assert.Equal(1, start, 3);
        Assert.Equal(CursorFieldClickScale, middle, 3);
        Assert.Equal(1, end, 3);
    }

    private const double CursorFieldClickScale = 0.78;

    [Fact]
    public void Fast_moves_blur_and_a_resting_cursor_is_sharp()
    {
        var a = Connect(PhoneA);
        var steady = Sweep(a, dx: 32).Last(); // 2 px/ms
        a.Receive(new RelativeMove(-5000, 0)); // back to the left edge, for room
        Wait(1000);
        Visual(a);
        var fast = Sweep(a, dx: 192, frames: 9).Last(); // 12 px/ms
        Wait(150);
        Visual(a);
        Wait(16);
        var resting = Visual(a);

        Assert.InRange(steady.BlurX, 26, 28.1); // what it covers in a 14 ms exposure
        Assert.Equal(CursorVisual.MaxBlur, fast.BlurX, 1); // the streak never gets longer than this
        Assert.Equal((0, 0), (resting.BlurX, resting.BlurY));
    }

    /// <summary>Moves the device's cursor evenly for a while, one move and one drawn frame every 16 ms.</summary>
    private List<CursorVisual> Sweep(DeviceConnection device, int dx, int frames = 12)
    {
        Visual(device);
        return [.. Enumerable.Range(0, frames).Select(_ =>
        {
            Wait(16);
            device.Receive(new RelativeMove(dx, 0));
            return Visual(device);
        })];
    }

    [Fact]
    public void Moves_that_arrive_in_clumps_are_still_drawn_as_one_even_motion()
    {
        var a = Connect(PhoneA);
        Visual(a);
        var drawn = new List<CursorVisual>();
        for (var i = 1; i <= 30; i++) // 16 px a frame, but Wi-Fi delivers three frames' worth at a time
        {
            Wait(16);
            if (i % 3 == 0)
                for (var n = 0; n < 3; n++) a.Receive(new RelativeMove(16, 0));
            drawn.Add(Visual(a));
        }

        var steps = drawn.Zip(drawn.Skip(1), (from, to) => to.X - from.X).Skip(6).ToList();
        Assert.All(steps, step => Assert.InRange(step, 4, 32)); // undamped it would stand still twice, then jump 48
        Assert.All(drawn, v => Assert.InRange(v.BlurX, 0, 30)); // nor does the clump stretch the streak
    }

    [Fact]
    public void The_drawn_cursor_ends_up_exactly_where_the_real_one_is_without_overshooting()
    {
        var a = Connect(PhoneA);
        Visual(a);
        a.Receive(new RelativeMove(300, -40));
        var drawn = Enumerable.Range(0, 12).Select(_ => { Wait(16); return Visual(a); }).ToList();

        Assert.True(drawn.All(v => v.X <= 400 && v.Y >= 60), "never past the target");
        Assert.True(drawn.Zip(drawn.Skip(1)).All(p => p.Second.X >= p.First.X), "never backwards");
        Assert.True(drawn[4].X > 390, "nearly there after 80 ms");
        Assert.Equal((400.0, 60.0), (drawn[^1].X, drawn[^1].Y));
    }

    [Fact]
    public void The_drawn_cursor_stays_close_behind_a_steady_finger_and_moves_evenly()
    {
        var a = Connect(PhoneA);
        var random = new Random(4);
        // 2 px/ms, sampled every 4 ms; Wi-Fi takes a little longer for some than for others.
        var arrivals = new List<double>();
        for (var i = 0; i < 100; i++) arrivals.Add(Math.Max(arrivals.LastOrDefault(), i * 4 + random.NextDouble() * 5));
        var begin = _now;
        var (next, steps) = (0, new List<double>());
        var (before, behind) = (Visual(a).X, 0.0);
        for (var ms = 1.0; ms < 380; ms += 1000 / 144.0) // a fast display, which shows every unevenness
        {
            for (; next < arrivals.Count && arrivals[next] <= ms; next++)
            {
                _now = begin + TimeSpan.FromMilliseconds(arrivals[next]);
                a.Receive(new RelativeMove(8, 0));
            }
            _now = begin + TimeSpan.FromMilliseconds(ms);
            var x = Visual(a).X;
            if (ms > 100)
            {
                steps.Add(x - before);
                behind = Math.Max(behind, (100 + ms * 2 - x) / 2); // in ms of the finger's travel
            }
            before = x;
        }

        Assert.InRange(behind, 0, 17); // without bridging the gaps between moves 18, and up to 14 % off the pace
        Assert.All(steps, step => Assert.InRange(step, 2000 / 144.0 * 0.9, 2000 / 144.0 * 1.1));
    }

    /// <summary>
    /// A finger at 2 px/ms, which the 手机端 looks at every 8 ms. Each look takes 3 to 15 ms to arrive, and now and then, while
    /// the air is busy with a 投屏, nothing does for 25 ms. Returns how far the drawn cursor came with each frame.
    /// </summary>
    private (List<double> Steps, DeviceConnection Device) SweepOverBusyWifi(uint? clock, int moves = 400)
    {
        var a = Connect(PhoneA);
        a.Receive(new RelativeMove(-5000, 0)); // room to move
        Wait(500);
        Visual(a);
        var random = new Random(4);
        var arrivals = new List<double>();
        for (var i = 0; i < moves; i++)
        {
            var at = i * 8 + 3 + random.NextDouble() * 12;
            if (at % 200 < 25) at += 25 - at % 200;
            arrivals.Add(Math.Max(arrivals.LastOrDefault(), at));
        }
        var (begin, next, before, steps) = (_now, 0, Visual(a).X, new List<double>());
        for (var ms = 1000 / 60.0; next < moves; ms += 1000 / 60.0)
        {
            for (; next < moves && arrivals[next] <= ms; next++)
            {
                _now = begin + TimeSpan.FromMilliseconds(arrivals[next]);
                if (clock is { } start) a.Receive(new MovedAt(unchecked(start + (uint)(next * 8))));
                a.Receive(new RelativeMove(next / 100 % 2 == 0 ? 16 : -16, 0)); // there and back again
            }
            _now = begin + TimeSpan.FromMilliseconds(ms);
            var x = Visual(a).X;
            steps.Add(Math.Abs(x - before));
            before = x;
        }
        return (steps, a);
    }

    /// <summary>The share of frames in which the cursor went at another pace than the finger, by more than a tenth.</summary>
    private static double Uneven(List<double> steps) => steps.Count(step => Math.Abs(step - 2000 / 60.0) > 200 / 60.0) / (double)steps.Count;

    [Theory]
    [InlineData(5u)]
    [InlineData(uint.MaxValue - 1000)] // the 手机端's clock starts over on the way
    public void Moves_that_say_when_they_were_made_are_drawn_at_the_pace_of_the_finger_however_they_arrive(uint clock)
    {
        var (steps, a) = SweepOverBusyWifi(clock);

        Assert.InRange(Uneven(steps), 0, 0.2); // it turns round three times
        for (var i = 0; i < 10; i++) { Wait(16); Visual(a); }
        Assert.Equal(0, Visual(a).X); // back where it began
    }

    [Fact]
    public void Moves_that_do_not_say_so_are_drawn_as_they_arrive()
    {
        Assert.InRange(Uneven(SweepOverBusyWifi(clock: null).Steps), 0.3, 1);
    }

    [Fact]
    public void Waiting_for_late_moves_holds_the_cursor_up_only_as_long_as_they_are_late()
    {
        var a = Connect(PhoneA);
        Visual(a);
        var behind = 0.0;
        for (var i = 1; i <= 40; i++) // all take the same: 2 px/ms, looked at and drawn every 8 ms
        {
            Wait(8);
            a.Receive(new MovedAt((uint)(i * 8)));
            a.Receive(new RelativeMove(16, 0));
            behind = (100 + i * 16 - Visual(a).X) / 2;
        }

        Assert.InRange(behind, 0, 14); // the spring alone
    }

    [Fact]
    public void The_cursor_does_not_run_on_when_the_finger_stops_dead()
    {
        var a = Connect(PhoneA);
        Visual(a);
        for (var i = 0; i < 25; i++) { Wait(4); a.Receive(new RelativeMove(6, 0)); if (i % 4 == 3) Visual(a); }

        var drawn = Enumerable.Range(0, 12).Select(_ => { Wait(16); return Visual(a).X; }).ToList();

        Assert.All(drawn, x => Assert.InRange(x, 0, 250 + 6));
        Assert.Equal(250, drawn[^1]);
    }

    [Fact]
    public void A_click_lands_on_the_real_position_even_while_the_drawn_cursor_is_catching_up()
    {
        var a = Connect(PhoneA);
        Visual(a);
        a.Receive(new RelativeMove(400, 200));
        Wait(8);
        Visual(a);

        a.Receive(new ButtonDown(MouseButton.Left));

        Assert.Equal<DesktopAction>([new CursorSetTo(500, 300), new ButtonPressed(MouseButton.Left)], _desktop.Actions);
    }

    [Fact]
    public void The_cursor_leans_into_horizontal_motion_and_sways_back_upright_when_it_stops()
    {
        var a = Connect(PhoneA);
        Visual(a);
        var angles = new List<double>();
        for (var i = 0; i < 10; i++) // moving right at 2 px/ms for 160 ms
        {
            Wait(16);
            a.Receive(new RelativeMove(32, 0));
            angles.Add(Visual(a).Angle);
        }
        var leaning = angles[^1];
        var afterStop = new List<double>();
        for (var i = 0; i < 60; i++) // then still for a second
        {
            Wait(16);
            afterStop.Add(Visual(a).Angle);
        }

        Assert.InRange(leaning, 15, CursorTiltMax); // leaning clockwise, well into the motion
        Assert.True(angles.Zip(angles.Skip(1)).Take(4).All(p => p.Second >= p.First), "builds up smoothly");
        Assert.True(afterStop.Min() < -3, "sways back past upright");
        Assert.InRange(afterStop[^1], -0.3, 0.3); // and settles
    }

    [Fact]
    public void Moving_left_leans_the_other_way()
    {
        var a = Connect(PhoneA);
        a.Receive(new RelativeMove(500, 0)); // room to move left
        Wait(500);
        Visual(a);
        for (var i = 0; i < 8; i++)
        {
            Wait(16);
            a.Receive(new RelativeMove(-40, 0));
        }

        Assert.True(Visual(a).Angle < -6);
    }

    [Fact]
    public void A_cursor_that_stopped_soon_needs_no_more_drawing()
    {
        var a = Connect(PhoneA);
        Sweep(a, dx: 60);
        for (var ms = 0; ms < 2000; ms += 16)
        {
            Wait(16);
            Visual(a);
        }

        var resting = Visual(a);
        Wait(16);

        Assert.Equal(resting, Visual(a));
        Assert.Equal(0, resting.Angle);
    }

    [Fact]
    public void Only_what_a_device_with_a_cursor_sends_wakes_the_drawing()
    {
        var a = Connect(PhoneA);
        var woken = 0;
        _session.CursorsStirred += () => woken++;

        a.Receive(new Heartbeat());
        a.Receive(new Ping(1));
        Assert.Equal(0, woken);

        a.Receive(new RelativeMove(3, 0));
        Assert.Equal(1, woken);

        a.Receive(new SetCursorMode(CursorMode.Takeover));
        a.Receive(new RelativeMove(3, 0));
        Assert.Equal(1, woken);
    }

    private const double CursorTiltMax = 35;

    /// <summary>A session that can cast, with one phone in 独立光标 mode: touches need a display to land on.</summary>
    private (SessionCore Session, DeviceConnection Device) ConnectForTouch()
    {
        var session = new SessionCore(_desktop, new SessionOptions
        {
            PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(PhoneA, "手机 A", DateTimeOffset.UnixEpoch)]),
            Clock = () => _now,
            ScreenCast = new RecordingCast(),
        });
        var device = session.Accept(PhoneA);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        device.Receive(new SetCursorMode(CursorMode.Independent));
        _desktop.Actions.Clear();
        return (session, device);
    }

    [Fact]
    public void Dragging_a_finger_takes_the_cursor_along()
    {
        var (session, device) = ConnectForTouch();
        session.CursorFrame();
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 0, 0)]));
        Wait(400);
        session.CursorFrame();
        Wait(10);
        session.CursorFrame();

        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Move, 65535, 65535)]));
        for (var i = 0; i < 60; i++) { Wait(10); session.CursorFrame(); }

        var v = session.CursorFrame().Single();
        Assert.Equal((1919.0, 1079.0), (v.X, v.Y));
    }

    [Fact]
    public void A_finger_that_moves_on_while_the_cursor_still_flies_is_met_where_it_is()
    {
        var (session, device) = ConnectForTouch();
        session.CursorFrame();
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 0, 0)]));
        Wait(100);
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Move, 65535, 0)]));
        Wait(200);

        var v = session.CursorFrame().Single();
        Assert.Equal((1919.0, 0.0), (v.X, v.Y));
    }

    [Fact]
    public void With_several_fingers_down_the_cursor_stays_with_the_one_that_landed_last()
    {
        var (session, device) = ConnectForTouch();
        session.CursorFrame();
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 0, 0)]));
        device.Receive(new TouchFrame(0, [new TouchContact(1, TouchPhase.Down, 65535, 65535)]));
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Move, 32768, 0), new TouchContact(1, TouchPhase.Move, 65535, 0)]));
        Wait(300);

        var v = session.CursorFrame().Single();
        Assert.Equal((1919.0, 0.0), (v.X, v.Y));
    }

    /// <summary>A touch from a phone with an 独立光标. Windows takes the system cursor along, as it does for programs that only know a mouse.</summary>
    private void Tap(DeviceConnection device, int x, int y)
    {
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, x, y)]));
        _desktop.SystemCursor = (x == 0 ? 0 : 1919, y == 0 ? 0 : 1079);
        Wait(50);
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Up, x, y)]));
    }

    [Fact]
    public void After_a_touch_the_system_cursor_is_back_where_it_was()
    {
        var (session, device) = ConnectForTouch();

        Tap(device, 65535, 65535);
        Wait(200);
        session.ReportCursors();
        session.ReportCursors();

        Assert.Equal((100, 100), _desktop.SystemCursor);
        // Moved a little there and back, once: Windows keeps a mouse hidden after a touch until it moves.
        Assert.Equal([new CursorSetTo(100, 100), new CursorMovedBy(1, 0), new CursorMovedBy(-1, 0)], _desktop.Actions.Where(a => a is not TouchInjected));
    }

    [Fact]
    public void A_program_that_is_slow_to_take_a_touch_does_not_keep_the_system_cursor()
    {
        var (session, device) = ConnectForTouch();
        Tap(device, 65535, 65535);
        Wait(200);
        session.ReportCursors();

        _desktop.SystemCursor = (1915, 1075); // near the finger: Windows aims at the control under it
        Wait(500);
        session.ReportCursors();

        Assert.Equal((100, 100), _desktop.SystemCursor);
    }

    [Fact]
    public void Several_quick_touches_bring_the_system_cursor_back_to_where_it_was_before_the_first()
    {
        var (session, device) = ConnectForTouch();
        Tap(device, 65535, 65535);
        Wait(50);
        session.ReportCursors();
        Tap(device, 0, 65535);
        Wait(200);
        session.ReportCursors();

        Assert.Equal((100, 100), _desktop.SystemCursor);
    }

    [Fact]
    public void The_system_cursor_stays_with_a_finger_that_is_still_down()
    {
        var (session, device) = ConnectForTouch();
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 65535, 0)]));
        _desktop.SystemCursor = (1919, 0);
        Wait(2000);
        session.ReportCursors();

        Assert.Equal((1919, 0), _desktop.SystemCursor); // a program may be dragging something with it
    }

    [Fact]
    public void A_mouse_that_somebody_moves_after_a_touch_is_left_alone()
    {
        var (session, device) = ConnectForTouch();
        Tap(device, 65535, 65535);
        _desktop.SystemCursor = (700, 500);
        Wait(200);
        session.ReportCursors();
        Wait(300);
        session.ReportCursors();

        Assert.Equal((700, 500), _desktop.SystemCursor);
    }

    [Fact]
    public void A_click_right_after_a_touch_also_brings_the_system_cursor_back()
    {
        var (session, device) = ConnectForTouch();
        Tap(device, 65535, 65535);

        device.Receive(new ButtonDown(MouseButton.Left));
        device.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal((100, 100), _desktop.SystemCursor);
        Wait(200);
        session.ReportCursors();
        Assert.Equal((100, 100), _desktop.SystemCursor);
    }

    [Fact]
    public void A_phone_that_vanishes_mid_touch_gives_the_system_cursor_back()
    {
        var (session, device) = ConnectForTouch();
        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 65535, 0)]));
        _desktop.SystemCursor = (1919, 0);

        device.Close();

        Assert.Equal((100, 100), _desktop.SystemCursor);
    }

    [Fact]
    public void In_接管模式_a_touch_takes_the_system_cursor_along()
    {
        var (session, device) = ConnectForTouch();
        device.Receive(new SetCursorMode(CursorMode.Takeover));
        Tap(device, 65535, 65535);
        Wait(200);
        session.ReportCursors();

        Assert.Equal((1919, 1079), _desktop.SystemCursor);
    }

    [Fact]
    public void The_system_cursor_is_hidden_while_it_is_away_for_a_click()
    {
        var a = Connect(PhoneA);
        a.Receive(new RelativeMove(500, 300));
        _desktop.CursorVisibility.Clear();

        a.Receive(new ButtonDown(MouseButton.Left));
        var whileDown = _desktop.SystemCursorVisible;
        a.Receive(new ButtonUp(MouseButton.Left));

        Assert.False(whileDown);
        // Hidden before it leaves and shown only once it is back.
        Assert.Equal([(false, 100, 100), (true, 100, 100)], _desktop.CursorVisibility);
    }

    [Fact]
    public void A_phone_that_vanishes_mid_drag_gives_the_system_cursor_back()
    {
        var a = Connect(PhoneA);
        a.Receive(new ButtonDown(MouseButton.Left));

        a.Close();

        Assert.True(_desktop.SystemCursorVisible);
    }

    [Fact]
    public void A_touch_lands_at_once_while_the_cursor_flies_there_along_a_curve_then_clicks()
    {
        var (session, device) = ConnectForTouch();

        device.Receive(new TouchFrame(0, [new TouchContact(0, TouchPhase.Down, 65535, 0)]));
        var touchedAt = _desktop.Actions.Single();
        var at0 = session.CursorFrame().Single();
        Wait(150);
        var halfway = session.CursorFrame().Single();
        Wait(150);
        var arrived = session.CursorFrame().Single();
        Wait(110);
        var clicking = session.CursorFrame().Single();

        Assert.Equal(new TouchInjected([new TouchPoint(0, TouchPhase.Down, 1919, 0)]), touchedAt);
        Assert.Equal((100.0, 100.0), (at0.X, at0.Y));
        Assert.Equal(1, at0.Scale);
        // Halfway in time is halfway along the eased path: the quadratic curve through a control point pushed
        // sideways by a fifth of the distance, so well off the straight line (which would give y = 50).
        Assert.Equal(1019.5, halfway.X, 1);
        Assert.Equal(231.9, halfway.Y, 1);
        Assert.Equal((1919.0, 0.0), (arrived.X, arrived.Y));
        Assert.Equal(1, arrived.Scale, 3);
        Assert.Equal(CursorFieldClickScale, clicking.Scale, 3);
    }

    [Fact]
    public void A_resting_cursor_takes_the_inferred_style_and_falls_back_to_the_arrow()
    {
        var a = Connect(PhoneA);
        _desktop.StyleAt = (x, _) => x < 200 ? CursorStyle.IBeam : CursorStyle.Custom;

        a.Receive(new RelativeMove(10, 0));
        _session.InferCursorStyles(); // still moving: not yet
        var moving = Visual(a).Style;
        Wait(100);
        _session.InferCursorStyles();
        var resting = Visual(a).Style;
        a.Receive(new RelativeMove(300, 0));
        Wait(100);
        _session.InferCursorStyles();
        var custom = Visual(a).Style;

        Assert.Equal(CursorStyle.Arrow, moving);
        Assert.Equal(CursorStyle.IBeam, resting);
        Assert.Equal(CursorStyle.Arrow, custom);
        Assert.Equal([(110, 100), (410, 100)], _desktop.Inferred);
    }

    [Fact]
    public void An_unknown_spot_shows_the_arrow()
    {
        var a = Connect(PhoneA);
        _desktop.StyleAt = (_, _) => CursorStyle.Unknown;
        Wait(100);

        _session.InferCursorStyles();

        Assert.Equal(CursorStyle.Arrow, Visual(a).Style);
    }

    [Fact]
    public void The_real_cursor_seen_during_a_click_corrects_the_guess()
    {
        var a = Connect(PhoneA);
        _desktop.StyleAt = (_, _) => CursorStyle.IBeam;
        Wait(100);
        _session.InferCursorStyles();
        _desktop.SystemCursorStyle = CursorStyle.Hand;

        a.Receive(new ButtonDown(MouseButton.Left));
        a.Receive(new ButtonUp(MouseButton.Left));
        Wait(100);
        _session.InferCursorStyles(); // same spot: the correction stays

        Assert.Equal(CursorStyle.Hand, Visual(a).Style);
        Assert.Single(_desktop.Inferred);
    }

    [Fact]
    public void Renaming_the_phone_relabels_its_cursor()
    {
        var a = Connect(PhoneA);

        a.Receive(new SetDeviceName("Pixel 9"));

        Assert.Equal("Pixel 9", Visual(a).Label);
    }

    [Fact]
    public void Appearance_follows_the_device_and_the_label_can_be_hidden()
    {
        var a = Connect(PhoneA);

        a.Receive(new CursorAppearance(0xFF0000, 0x00FF00, 30, ShowLabel: false));

        var v = Visual(a);
        Assert.Equal((0xFF0000, 0x00FF00, 30), (v.EdgeRgb, v.GlowRgb, v.GlowStrength));
        Assert.Null(v.Label);
        Assert.Equal(1, v.Size);
    }

    [Fact]
    public void The_phone_chooses_the_size_of_its_cursor()
    {
        var a = Connect(PhoneA);

        a.Receive(CursorAppearance.Default with { SizePercent = 180 });

        Assert.Equal(1.8, Visual(a).Size, 3);
    }

    [Fact]
    public void The_label_goes_with_the_size_of_the_cursor_unless_the_phone_says_otherwise()
    {
        var a = Connect(PhoneA);

        a.Receive(CursorAppearance.Default with { SizePercent = 180 }); // as an older phone does, too
        Assert.Equal(1.8, Visual(a).LabelSize, 3);

        a.Receive(new CursorLabel(70, 0xABCDEF));
        a.Receive(CursorAppearance.Default with { SizePercent = 200 });
        Assert.Equal((0.7, 0xABCDEF), (Visual(a).LabelSize, Visual(a).LabelRgb));
    }

    [Fact]
    public void The_label_chosen_before_switching_mode_is_kept()
    {
        var a = Connect(PhoneA, independent: false);
        a.Receive(new CursorLabel(300, 0x112233));

        a.Receive(new SetCursorMode(CursorMode.Independent));

        Assert.Equal((3, 0x112233), (Visual(a).LabelSize, Visual(a).LabelRgb));
    }

    [Fact]
    public void Appearance_sent_before_switching_mode_is_kept()
    {
        var a = Connect(PhoneA, independent: false);
        a.Receive(new CursorAppearance(0x112233, 0x445566, 90, ShowLabel: true));

        a.Receive(new SetCursorMode(CursorMode.Independent));

        Assert.Equal(0x112233, Visual(a).EdgeRgb);
    }

    [Fact]
    public void A_new_independent_cursor_shows_the_codex_look()
    {
        var v = Visual(Connect(PhoneA));

        Assert.Equal((0xFFFFFF, 0x1C94FF), (v.EdgeRgb, v.GlowRgb));
        Assert.Equal(CursorStyle.Arrow, v.Style);
    }

    private sealed class RecordingCast : Cast.IScreenCastPort
    {
        public IReadOnlyList<Cast.CastDisplay> GetDisplays() => [new(new DisplayInfo(0, "显示器", 1920, 1080, true), 0, 0)];
        public void StartCast(int deviceId, Cast.CastTarget target, Cast.CastSettings settings) { }
        public void StopCast(int deviceId) { }
        public void ShowSystemCursor(int deviceId, bool shown) { }
        public void ServeVideo(int deviceId, Stream stream) { }
        public event Action<int, string>? CastFailed { add { } remove { } }
    }
}
