using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

/// <summary>单独控制窗口: one window's 投屏, with all input going to that window alone.</summary>
public class WindowControlTests
{
    private const string Phone = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const uint Notes = 7, Hidden = 8;

    private readonly RecordingDesktopPort _desktop = new();
    private readonly RecordingWindows _windows = new();
    private readonly RecordingCast _cast = new();
    private readonly SessionCore _session;
    private readonly List<Message> _replies = [];
    private TimeSpan _now = TimeSpan.FromSeconds(10);

    public WindowControlTests() => _session = new SessionCore(_desktop, new SessionOptions
    {
        PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(Phone, "手机", DateTimeOffset.UnixEpoch)]),
        ScreenCast = _cast,
        Windows = _windows,
        Clock = () => _now,
    });

    private DeviceConnection Connect()
    {
        var device = _session.Accept(Phone, _replies.Add);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        _replies.Clear();
        return device;
    }

    /// <summary>A phone that controls the 800×600 window at 1000,200 (the system cursor is elsewhere).</summary>
    private DeviceConnection Control(uint window = Notes, bool independent = false)
    {
        var device = Connect();
        if (independent) device.Receive(new SetCursorMode(CursorMode.Independent));
        device.Receive(new StartWindowCast(window, 720, 0, 30));
        _windows.Log.Clear();
        return device;
    }

    private static TouchFrame Finger(TouchPhase phase, int x, int y, int id = 0) => new(0, [new TouchContact(id, phase, x, y)]);

    [Fact]
    public void The_phone_gets_the_list_of_windows()
    {
        Connect().Receive(new RequestWindows());

        Assert.Equal([new WindowList(_windows.Open)], _replies);
    }

    [Fact]
    public void Controlling_a_window_casts_that_window()
    {
        var device = Connect();

        device.Receive(new StartWindowCast(Notes, 720, 0, 30));

        Assert.Equal([new WindowCastStarted(Notes, 800, 600, "笔记")], _replies);
        Assert.Equal((device.Id, new WindowTarget(Notes, "笔记", 800, 600), new CastSettings(720, 0, 30)), _cast.Started.Single());
        Assert.Equal(device.Id, _session.AuthorizeVideo(Phone));
        Assert.Equal([new WindowControl(device.Id, "手机", Notes, "笔记")], _session.ControlledWindows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In_either_mode_the_window_has_an_independent_cursor_and_the_desktop_is_left_alone(bool independent)
    {
        var device = Control(independent: independent);

        device.Receive(new RelativeMove(10, 20));
        device.Receive(new ButtonDown(MouseButton.Left));
        device.Receive(new ButtonUp(MouseButton.Left));
        device.Receive(new Scroll(0, 120));
        device.Receive(new Zoom(-120));
        device.Receive(new TextInput("你好"));
        device.Receive(new KeyDown(0x0D));
        device.Receive(new KeyUp(0x0D));

        Assert.Empty(_desktop.Actions);
        Assert.Equal([
            "move 1410 520", "press Left 1410 520", "release Left 1410 520", "wheel 0 120 1410 520", "zoom -120 1410 520",
            "type 你好", "key 13", "keyup 13",
        ], _windows.Log);
        var cursor = _session.CursorFrame().Single();
        Assert.Equal((1410.0, 520.0, Notes), (cursor.X, cursor.Y, cursor.Window));
    }

    [Fact]
    public void A_phone_that_draws_its_own_cursor_does_so_on_a_window_too()
    {
        var device = Control();
        device.Receive(new DrawOwnCursor(true));
        device.Receive(new RelativeMove(10, 20));

        _session.ReportCursors();

        var cursor = _session.CursorFrame().Single();
        var place = _windows.Place;
        Assert.True(cursor.LeftOut); // of the picture; on the window and its preview it is still there
        Assert.Equal(new OwnCursor((int)cursor.X - place.Left, (int)cursor.Y - place.Top, place.Width, place.Height, 1, 0), _replies[^1]);
    }

    [Fact]
    public void The_cursor_stays_on_the_window_and_goes_along_when_it_moves()
    {
        var device = Control();
        device.Receive(new FollowCursor(true));
        device.Receive(new RelativeMove(5000, 0));
        _session.ReportCursors();
        Assert.Equal(new CursorPosition(65535, 32822), _replies[^1]);

        _windows.Place = _windows.Place with { Left = 100, Top = 0 };
        _session.ReportCursors();

        var cursor = _session.CursorFrame().Single();
        Assert.Equal((899.0, 300.0), (cursor.X, cursor.Y));
        Assert.Equal(new CursorPosition(65535, 32822), _replies[^1]); // still the same spot of the picture
    }

    [Fact]
    public void Leaving_takeover_mode_or_the_window_brings_back_the_usual_cursor()
    {
        var device = Control();
        device.Receive(new StopCast());
        Assert.Empty(_session.CursorFrame()); // 接管光标: none of its own
        Assert.Empty(_session.ControlledWindows);
        device.Receive(new RelativeMove(1, 2));
        Assert.Equal([new CursorMovedBy(1, 2)], _desktop.Actions);

        device.Receive(new StartWindowCast(Notes, 0, 0, 30));
        device.Receive(new SetCursorMode(CursorMode.Independent));
        device.Receive(new StartCast(0, 0, 0, 30)); // the whole display instead

        Assert.Equal(0u, _session.CursorFrame().Single().Window);
        device.Receive(new RelativeMove(-5000, 0));
        _now += TimeSpan.FromSeconds(1);
        Assert.Equal(0, _session.CursorFrame().Single().X, 0.5);
    }

    [Fact]
    public void Whatever_is_held_is_let_go_when_the_control_ends()
    {
        var device = Control();
        device.Receive(new KeyDown(0x11));
        device.Receive(new ButtonDown(MouseButton.Left));
        _windows.Log.Clear();

        device.Close();

        Assert.Equal(["keyup 17", "release Left 1400 500"], _windows.Log);
        Assert.Empty(_desktop.Actions);
    }

    [Fact]
    public void A_key_pressed_before_the_control_began_is_let_go_on_the_desktop()
    {
        var device = Connect();
        device.Receive(new KeyDown(0x11));
        device.Receive(new StartWindowCast(Notes, 0, 0, 30));

        device.Receive(new KeyUp(0x11));

        Assert.Equal([new KeyPressed(0x11), new KeyReleased(0x11)], _desktop.Actions);
        Assert.Empty(_windows.Log);
    }

    [Fact]
    public void A_minimized_window_is_brought_back_behind_the_others()
    {
        _windows.Place = new WindowPlace(-32000, -32000, 160, 28, Minimized: true);
        var device = Connect();

        device.Receive(new StartWindowCast(Hidden, 0, 0, 30));

        Assert.Equal([$"restore {Hidden}"], _windows.Log);
        Assert.Equal(new WindowCastStarted(Hidden, 640, 480, "藏着"), _replies[^1]);
        _session.ReportCursors(); // it takes a moment: nothing to tell yet
        Assert.IsType<WindowCastStarted>(_replies[^1]);
        _windows.Place = new WindowPlace(0, 0, 640, 480, Minimized: false);
        _session.ReportCursors();
        var cursor = _session.CursorFrame().Single();
        Assert.True(_windows.Place.Contains(cursor.X, cursor.Y));
    }

    [Fact]
    public void The_phone_hears_when_the_window_is_minimized_comes_back_or_closes()
    {
        var device = Control();
        _now += TimeSpan.FromSeconds(5);

        _windows.Place = _windows.Place with { Minimized = true };
        _session.ReportCursors();
        _session.ReportCursors();
        _windows.Place = _windows.Place with { Minimized = false };
        _session.ReportCursors();
        _windows.Closed = true;
        _session.ReportCursors();
        _session.ReportCursors();

        Assert.Equal([
            new WindowState(WindowCondition.Minimized), new WindowState(WindowCondition.Normal), new CastStopped("这个窗口已经关闭了"),
        ], _replies.Skip(1));
        Assert.Equal([device.Id], _cast.Stopped);
        Assert.Empty(_session.ControlledWindows);
    }

    [Fact]
    public void Starting_again_with_other_settings_leaves_the_cursor_where_it_is()
    {
        var device = Control();
        device.Receive(new RelativeMove(30, 0));

        device.Receive(new StartWindowCast(Notes, 1080, 0, 60));

        Assert.Equal(1430, _session.CursorFrame().Single().X);
        Assert.Equal(2, _cast.Started.Count);
        Assert.Empty(_cast.Stopped);
    }

    [Fact]
    public void A_program_that_ignores_background_input_can_be_put_in_front_and_gets_the_real_mouse()
    {
        var device = Control();

        _windows.Ignore(Notes);
        _session.ReportCursors();
        Assert.Equal(new WindowState(WindowCondition.IgnoresInput), _replies[^1]);
        device.Receive(new SetWindowInFront(true));
        _session.ReportCursors();
        Assert.Equal(new WindowState(WindowCondition.Normal), _replies[^1]);
        device.Receive(new ButtonDown(MouseButton.Left));
        device.Receive(new ButtonUp(MouseButton.Left));
        device.Receive(new TextInput("x"));

        Assert.Equal([
            new CursorSetTo(1400, 500), new ButtonPressed(MouseButton.Left), new CursorSetTo(1400, 500), new ButtonReleased(MouseButton.Left),
            new CursorSetTo(100, 100), new TextTyped("x"),
        ], _desktop.Actions);
        Assert.Equal(["front", "front", "front"], _windows.Log); // and again before every input, in case someone clicked elsewhere
    }

    [Fact]
    public void The_person_at_the_PC_can_end_it()
    {
        var device = Control();
        var changes = 0;
        _session.ControlledWindowsChanged += () => changes++;

        _session.StopControllingWindow(device.Id);

        Assert.IsType<CastStopped>(_replies[^1]);
        Assert.Equal(1, changes);
        Assert.Equal([device.Id], _cast.Stopped);
    }

    [Fact]
    public void Only_windows_from_the_list_can_be_controlled()
    {
        Connect().Receive(new StartWindowCast(99, 0, 0, 30));

        Assert.IsType<CastStopped>(_replies.Single());
        Assert.Empty(_cast.Started);
    }

    [Fact]
    public void A_tap_clicks_and_holding_still_clicks_the_right_button()
    {
        var device = Control();

        device.Receive(Finger(TouchPhase.Down, 0, 0));
        _now += TimeSpan.FromMilliseconds(100);
        device.Receive(Finger(TouchPhase.Up, 100, 100)); // a little unsteady
        device.Receive(Finger(TouchPhase.Down, 65535, 65535));
        _now += TimeSpan.FromMilliseconds(600);
        device.Receive(Finger(TouchPhase.Up, 65535, 65535));

        Assert.Equal([
            "move 1000 200", "press Left 1000 200", "release Left 1000 200",
            "move 1799 799", "press Right 1799 799", "release Right 1799 799",
        ], _windows.Log);
        Assert.Empty(_desktop.Actions);
    }

    [Fact]
    public void A_drag_scrolls_and_two_fingers_do_nothing()
    {
        var device = Control();

        device.Receive(Finger(TouchPhase.Down, 32768, 32768));
        device.Receive(Finger(TouchPhase.Move, 32768, 32768 + 12000)); // 110 pixels down: the contents follow
        device.Receive(Finger(TouchPhase.Up, 32768, 32768 + 12000));
        Assert.Equal(["wheel 0 120 1400 500"], _windows.Log);

        _windows.Log.Clear();
        device.Receive(Finger(TouchPhase.Down, 0, 0));
        device.Receive(Finger(TouchPhase.Down, 65535, 0, id: 1));
        device.Receive(Finger(TouchPhase.Move, 0, 65535));
        device.Receive(Finger(TouchPhase.Up, 0, 65535));
        device.Receive(Finger(TouchPhase.Up, 65535, 0, id: 1));
        Assert.Empty(_windows.Log);
    }

    [Fact]
    public void The_cursor_goes_with_a_finger_that_scrolls()
    {
        var device = Control();
        CursorVisual CursorAtRest()
        {
            _session.CursorFrame();
            _now += TimeSpan.FromSeconds(1);
            return _session.CursorFrame().Single();
        }

        device.Receive(Finger(TouchPhase.Down, 32768, 32768));
        Assert.Equal((1400, 500), (CursorAtRest().X, CursorAtRest().Y));
        device.Receive(Finger(TouchPhase.Move, 32768, 32768 + 500)); // not a drag yet: the click will be where it landed
        Assert.Equal((1400, 500), (CursorAtRest().X, CursorAtRest().Y));

        device.Receive(Finger(TouchPhase.Move, 32768 + 8192, 32768 + 12000));
        Assert.Equal((1499, 609), (CursorAtRest().X, CursorAtRest().Y));
        device.Receive(Finger(TouchPhase.Up, 32768 + 8192, 32768 - 12000));
        Assert.Equal((1499, 390), (CursorAtRest().X, CursorAtRest().Y));
    }

    /// <summary>后台点击: an 独立光标 on the whole desktop that leaves the system cursor alone where it can.</summary>
    [Fact]
    public void An_independent_cursor_can_click_what_is_under_it_in_the_background()
    {
        _session.BackgroundClicks = true;
        _windows.TakesInput = (x, _) => x < 960 ? Notes : null; // the left half of the screen
        var device = Connect();
        device.Receive(new SetCursorMode(CursorMode.Independent));
        var (x, y) = ((int)_session.CursorFrame().Single().X, (int)_session.CursorFrame().Single().Y);
        device.Receive(new RelativeMove(500 - x, 300 - y));
        Assert.Empty(_windows.Log); // only pointing

        device.Receive(new ButtonDown(MouseButton.Left));
        device.Receive(new RelativeMove(1000, 0)); // dragging beyond the window still is its business
        device.Receive(new ButtonUp(MouseButton.Left));
        device.Receive(new TextInput("字"));
        Assert.Equal(["press Left 500 300", "move 1500 300", "release Left 1500 300", "type 字"], _windows.Log);
        Assert.Empty(_desktop.Actions);

        _windows.Front = Notes; // someone put it in front: real typing arrives there, and is better
        device.Receive(new TextInput("真"));
        Assert.Equal([new TextTyped("真")], _desktop.Actions);
        _desktop.Actions.Clear();

        device.Receive(new ButtonDown(MouseButton.Left)); // at 1500: only real input works there
        device.Receive(new ButtonUp(MouseButton.Left));
        Assert.Contains(new ButtonPressed(MouseButton.Left), _desktop.Actions);
        Assert.Equal(4, _windows.Log.Count);
    }

    private sealed class RecordingWindows : IWindowPort
    {
        public List<string> Log { get; } = [];
        public WindowPlace Place { get; set; } = new(1000, 200, 800, 600, Minimized: false);
        public bool Closed { get; set; }

        public IReadOnlyList<WindowInfo> Open { get; } =
            [new WindowInfo(Notes, "笔记", "记事本", 800, 600, false), new WindowInfo(Hidden, "藏着", "x", 640, 480, true)];

        public IReadOnlyList<WindowInfo> GetWindows() => Open;
        public WindowPlace? Locate(uint window) => Closed ? null : Place;
        public void Restore(uint window) => Log.Add($"restore {window}");
        public void BringToFront(uint window) => Log.Add("front");
        public uint? Front { get; set; }
        public Func<int, int, uint?> TakesInput { get; set; } = (_, _) => null;
        public bool IsInFront(uint window) => Front == window;
        public uint? TakesInputAt(int x, int y) => TakesInput(x, y);
        public void MoveTo(uint window, int x, int y) => Log.Add($"move {x} {y}");
        public void Press(uint window, MouseButton button, int x, int y) => Log.Add($"press {button} {x} {y}");
        public void Release(uint window, MouseButton button, int x, int y) => Log.Add($"release {button} {x} {y}");
        public void ScrollWheel(uint window, int dx, int dy, int x, int y) => Log.Add($"wheel {dx} {dy} {x} {y}");
        public void CtrlScrollWheel(uint window, int delta, int x, int y) => Log.Add($"zoom {delta} {x} {y}");
        public void TypeText(uint window, string text) => Log.Add($"type {text}");
        public void PressKey(uint window, int key) => Log.Add($"key {key}");
        public void ReleaseKey(uint window, int key) => Log.Add($"keyup {key}");
        public CursorStyle InferCursorStyle(uint window, int x, int y) => CursorStyle.IBeam;
        public event Action<uint>? InputIgnored;
        public void Ignore(uint window) => InputIgnored?.Invoke(window);
    }

    private sealed class RecordingCast : IScreenCastPort
    {
        public List<(int Device, CastTarget Target, CastSettings Settings)> Started { get; } = [];
        public List<int> Stopped { get; } = [];
        public IReadOnlyList<CastDisplay> GetDisplays() => [new(new DisplayInfo(0, "显示器", 1920, 1080, true), 0, 0)];
        public void StartCast(int deviceId, CastTarget target, CastSettings settings) => Started.Add((deviceId, target, settings));
        public void StopCast(int deviceId) => Stopped.Add(deviceId);
        public void ShowSystemCursor(int deviceId, bool shown) => CursorShown.Add(shown);
        public List<bool> CursorShown { get; } = [];
        public void ServeVideo(int deviceId, Stream stream) { }
        public event Action<int, string>? CastFailed { add { } remove { } }
    }
}
