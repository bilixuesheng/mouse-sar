using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

public class CastTests
{
    private const string Phone = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Tablet = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Stranger = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
    private static readonly DisplayInfo Main = new(0, "显示器 1", 2560, 1440, true);
    private static readonly DisplayInfo Side = new(1, "显示器 2", 1920, 1080, false);

    private readonly RecordingCastPort _cast = new([Main, Side]);
    private readonly RecordingDesktopPort _desktop = new();
    private readonly SessionCore _session;
    private readonly List<Message> _replies = [];

    public CastTests() => _session = Session(cursorsCanBeLeftOut: true);

    private SessionCore Session(bool cursorsCanBeLeftOut) => new(_desktop, new SessionOptions
    {
        PairedDeviceStore = new InMemoryPairedDeviceStore(
            [new PairedDevice(Phone, "手机", DateTimeOffset.UnixEpoch), new PairedDevice(Tablet, "平板", DateTimeOffset.UnixEpoch)]),
        ScreenCast = _cast,
        CursorsCanBeLeftOut = cursorsCanBeLeftOut,
    });

    private DeviceConnection Connect(string fingerprint = Phone)
    {
        var device = _session.Accept(fingerprint, _replies.Add);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        _replies.Clear();
        return device;
    }

    [Fact]
    public void A_paired_device_gets_the_display_list()
    {
        Connect().Receive(new RequestDisplays());

        Assert.Equal([new DisplayList([Main, Side])], _replies);
    }

    [Fact]
    public void Starting_a_cast_routes_it_to_the_port_and_confirms_with_the_display_size()
    {
        var device = Connect();

        device.Receive(new StartCast(1, 720, 0, 60));

        Assert.Equal([new CastStarted(1, 1920, 1080)], _replies);
        Assert.Equal([$"start {device.Id} 1 720 0 60"], _cast.Log);
    }

    [Fact]
    public void Switching_display_restarts_the_cast_on_the_new_one()
    {
        var device = Connect();
        device.Receive(new StartCast(0, 0, 0, 60));

        device.Receive(new StartCast(1, 0, 8000, 30));

        Assert.Equal($"start {device.Id} 1 0 8000 30", _cast.Log[^1]);
        Assert.Equal(new CastStarted(1, 1920, 1080), _replies[^1]);
    }

    [Fact]
    public void A_cast_that_breaks_down_tells_the_phone_why()
    {
        var device = Connect();
        device.Receive(new StartCast(0, 0, 0, 60));

        _cast.Fail(device.Id, "显卡罢工");

        Assert.Equal(new CastStopped("显卡罢工"), _replies[^1]);
        Assert.Null(_session.AuthorizeVideo(Phone)); // it has to ask again
    }

    [Fact]
    public void An_unknown_display_is_refused()
    {
        Connect().Receive(new StartCast(7, 0, 0, 60));

        Assert.IsType<CastStopped>(_replies.Single());
        Assert.Empty(_cast.Log);
    }

    [Fact]
    public void An_unpaired_device_cannot_cast()
    {
        var device = Connect(Stranger);

        Assert.Throws<ProtocolException>(() => device.Receive(new StartCast(0, 0, 0, 60)));
        Assert.Throws<ProtocolException>(() => device.Receive(new RequestDisplays()));
        Assert.Empty(_cast.Log);
    }

    [Fact]
    public void Stopping_or_disconnecting_stops_the_cast()
    {
        var a = Connect();
        a.Receive(new StartCast(0, 0, 0, 60));
        a.Receive(new StopCast());
        var b = Connect();
        b.Receive(new StartCast(0, 0, 0, 60));
        b.Close();

        Assert.Equal([$"start {a.Id} 0 0 0 60", $"stop {a.Id}", $"start {b.Id} 0 0 0 60", $"stop {b.Id}"], _cast.Log);
    }

    [Fact]
    public void Only_a_casting_paired_device_may_open_a_video_connection()
    {
        Assert.Null(_session.AuthorizeVideo(Phone)); // not connected
        var device = Connect();
        Assert.Null(_session.AuthorizeVideo(Phone)); // connected, not casting
        device.Receive(new StartCast(0, 0, 0, 60));

        Assert.Equal(device.Id, _session.AuthorizeVideo(Phone));
        Assert.Null(_session.AuthorizeVideo(Stranger));
        Assert.Null(_session.AuthorizeVideo(null));
    }

    [Fact]
    public void Without_a_cast_port_casting_is_refused_politely()
    {
        var session = new SessionCore(new RecordingDesktopPort(), new SessionOptions
        {
            PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(Phone, "手机", DateTimeOffset.UnixEpoch)]),
        });
        var replies = new List<Message>();
        var device = session.Accept(Phone, replies.Add);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));

        device.Receive(new StartCast(0, 0, 0, 60));

        Assert.IsType<CastStopped>(replies[^1]);
    }

    [Fact]
    public void A_phone_that_follows_its_cursor_hears_where_it_is_on_the_cast_display()
    {
        var device = Connect();
        device.Receive(new StartCast(1, 0, 0, 60)); // starts at x = 2560, 1920x1080
        _desktop.SystemCursor = (2560 + 1919, 540);
        _session.ReportCursors(); // did not ask
        device.Receive(new FollowCursor(true));
        _replies.Clear();

        _session.ReportCursors();
        _session.ReportCursors(); // has not moved
        _desktop.SystemCursor = (100, 0); // on the other display
        _session.ReportCursors();
        device.Receive(new FollowCursor(false));
        _desktop.SystemCursor = (3000, 0);
        _session.ReportCursors();

        Assert.Equal([new CursorPosition(65535, 32798), new CursorPosition(0, 0)], _replies);
    }

    [Fact]
    public void With_an_independent_cursor_that_is_the_one_the_picture_follows()
    {
        var device = Connect();
        device.Receive(new StartCast(0, 0, 0, 60));
        device.Receive(new SetCursorMode(CursorMode.Independent)); // starts at the system cursor: 100, 100
        device.Receive(new FollowCursor(true));
        _replies.Clear();

        device.Receive(new RelativeMove(-100, -100));
        _desktop.SystemCursor = (900, 900);
        _session.ReportCursors();

        Assert.Equal([new CursorPosition(0, 0)], _replies);
    }

    [Fact]
    public void A_phone_that_draws_its_own_cursor_hears_where_it_is_and_after_how_many_moves()
    {
        var device = Connect();
        device.Receive(new SetCursorMode(CursorMode.Independent)); // starts at the system cursor: 100, 100
        device.Receive(new RelativeMove(1, 0));
        device.Receive(new StartCast(0, 0, 0, 60));
        Assert.False(_session.CursorFrame().Single().LeftOut);
        _replies.Clear();

        device.Receive(new DrawOwnCursor(true));
        _session.ReportCursors();
        _session.ReportCursors(); // nothing new
        device.Receive(new RelativeMove(20, -5));
        device.Receive(new RelativeMove(-9000, 0)); // no further than the edge
        _session.ReportCursors();

        Assert.Equal([new OwnCursor(101, 100, 2560, 1440, 1, 0), new OwnCursor(0, 95, 2560, 1440, 3, 0)], _replies);
        Assert.True(_session.CursorFrame().Single().LeftOut);
        device.Receive(new StopCast());
        Assert.False(_session.CursorFrame().Single().LeftOut);
    }

    [Fact]
    public void Its_cursor_is_in_the_picture_after_all_while_another_phone_watches_too()
    {
        var device = Connect();
        device.Receive(new SetCursorMode(CursorMode.Independent));
        device.Receive(new StartCast(0, 0, 0, 60));
        device.Receive(new DrawOwnCursor(true));
        _session.ReportCursors();
        var tablet = _session.Accept(Tablet, _ => { });
        tablet.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        _replies.Clear();

        tablet.Receive(new StartCast(0, 0, 0, 60));
        _session.ReportCursors();
        Assert.False(_session.CursorFrame().Single().LeftOut);
        tablet.Close();
        _session.ReportCursors();

        Assert.Equal([new OwnCursor(0, 0, 2560, 1440, 0, OwnCursor.NothingToDraw), new OwnCursor(100, 100, 2560, 1440, 0, 0)], _replies);
    }

    [Theory]
    [InlineData(CursorMode.Takeover, true, 0)] // the system's cursor belongs in the picture
    [InlineData(CursorMode.Independent, true, 1)] // on the other display
    [InlineData(CursorMode.Independent, false, 0)] // this Windows cannot keep it out of the picture
    public void There_is_nothing_to_draw_when_its_cursor_is_elsewhere_or_in_the_picture(CursorMode mode, bool canBeLeftOut, int display)
    {
        var session = Session(canBeLeftOut);
        var device = session.Accept(Phone, _replies.Add);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        device.Receive(new SetCursorMode(mode));
        device.Receive(new StartCast(display, 0, 0, 60));
        device.Receive(new DrawOwnCursor(true));

        session.ReportCursors();

        Assert.Equal(OwnCursor.NothingToDraw, Assert.IsType<OwnCursor>(_replies[^1]).Style);
    }

    private static SystemCursorPicture Picture(uint color) => new([color, 0, color, color], 2, 2, 1, 0, 100);

    [Fact]
    public void In_takeover_the_phone_that_asked_to_draws_the_system_cursor_itself()
    {
        var device = Connect();
        var (arrow, hand) = (Picture(0xFFFFFFFF), Picture(0xFF000000));
        _desktop.Picture = arrow;
        _desktop.SystemCursor = (30, 40);

        device.Receive(new DrawSystemCursor(true));
        device.Receive(new StartCast(0, 0, 0, 60));
        Assert.Equal($"cursor left out {device.Id}", _cast.Log[^1]);
        _replies.Clear();
        _session.ReportCursors();
        _session.ReportCursors(); // nothing new
        device.Receive(new RelativeMove(5, 0));
        _desktop.SystemCursor = (33, 40); // Windows makes its own of it
        _desktop.Picture = hand;
        _session.ReportCursors();
        _desktop.Picture = arrow; // which it still has
        _session.ReportCursors();
        _desktop.Picture = null; // hidden by a program
        _session.ReportCursors();

        Assert.Equal(
        [
            arrow.As(1), new SystemCursorAt(30, 40, 2560, 1440, 0, 1), hand.As(2), new SystemCursorAt(33, 40, 2560, 1440, 1, 2),
            new SystemCursorAt(33, 40, 2560, 1440, 1, 1), new SystemCursorAt(0, 0, 2560, 1440, 0, 0),
        ], _replies);
    }

    [Fact]
    public void With_an_independent_cursor_the_system_one_stays_in_the_picture()
    {
        var device = Connect();
        _desktop.Picture = Picture(0xFFFFFFFF);
        device.Receive(new SetCursorMode(CursorMode.Independent));
        device.Receive(new DrawSystemCursor(true));
        device.Receive(new StartCast(0, 0, 0, 60));
        _session.ReportCursors();
        Assert.Equal(0, Assert.IsType<SystemCursorAt>(_replies[^1]).Shape);

        device.Receive(new SetCursorMode(CursorMode.Takeover));
        _session.ReportCursors();
        Assert.Equal(1, Assert.IsType<SystemCursorAt>(_replies[^1]).Shape);
        device.Receive(new SetCursorMode(CursorMode.Independent));
        device.Receive(new SetCursorMode(CursorMode.Takeover));
        device.Receive(new StopCast());

        Assert.Equal(["start", "cursor left out", "cursor shown", "cursor left out", "stop", "cursor shown"],
            _cast.Log.Select(l => l[..l.IndexOf($" {device.Id}")]));
    }

    [Fact]
    public void Nobody_asks_what_the_system_cursor_looks_like_unless_a_phone_draws_it()
    {
        var device = Connect();
        _desktop.Picture = Picture(0xFFFFFFFF);
        device.Receive(new StartCast(0, 0, 0, 60));
        _replies.Clear();

        _session.ReportCursors();

        Assert.Empty(_replies);
        Assert.DoesNotContain(_cast.Log, l => l.StartsWith("cursor"));
    }

    [Fact]
    public void The_phone_forgets_old_looks_and_gets_them_again()
    {
        var device = Connect();
        var pictures = Enumerable.Range(0, SystemCursorShape.Kept + 1).Select(i => Picture(0xFF000000u + (uint)i)).ToList();
        device.Receive(new DrawSystemCursor(true));
        device.Receive(new StartCast(0, 0, 0, 60));

        foreach (var picture in pictures) Show(picture);
        _replies.Clear();
        Show(pictures[^2]);
        Show(pictures[0]);

        Assert.Equal([SystemCursorShape.Kept, SystemCursorShape.Kept + 2], _replies.OfType<SystemCursorAt>().Select(c => c.Shape));
        Assert.Equal([pictures[0].As(SystemCursorShape.Kept + 2)], _replies.OfType<SystemCursorShape>());

        void Show(SystemCursorPicture picture)
        {
            _desktop.Picture = picture;
            _session.ReportCursors();
        }
    }

    [Fact]
    public void Each_cast_begins_with_the_look_since_the_phone_may_have_forgotten_it()
    {
        var device = Connect();
        _desktop.Picture = Picture(0xFF102030);
        device.Receive(new DrawSystemCursor(true));
        device.Receive(new StartCast(0, 0, 0, 60));
        _session.ReportCursors();
        device.Receive(new StopCast());
        _replies.Clear();

        device.Receive(new DrawSystemCursor(true));
        device.Receive(new StartCast(0, 0, 0, 60));
        _session.ReportCursors();

        Assert.Equal([_desktop.Picture.As(2)], _replies.OfType<SystemCursorShape>());
        Assert.Equal([2], _replies.OfType<SystemCursorAt>().Select(c => c.Shape));
    }

    [Fact]
    public void A_look_that_does_not_fit_in_a_message_becomes_coarser_but_stays_as_big()
    {
        var random = new Random(1);
        var photo = new SystemCursorPicture([.. Enumerable.Range(0, 256 * 200).Select(_ => (uint)random.NextInt64(uint.MaxValue))], 256, 200, 100, 199, 150);

        var shape = photo.As(7);

        Assert.True(shape.Packed.Length <= SystemCursorShape.MaxPacked);
        Assert.Equal((128, 100, 50, 99, 300), (shape.Width, shape.Height, shape.HotX, shape.HotY, shape.Percent));
        ProtocolCodec.Encode(shape);
    }

    [Fact]
    public void A_ping_is_answered_with_its_number()
    {
        Connect().Receive(new Ping(200));

        Assert.Equal([new Pong(200)], _replies);
    }

    private static TouchContact C(int id, TouchPhase phase, int x, int y) => new(id, phase, x, y);

    [Fact]
    public void Touches_map_from_display_fractions_to_desktop_pixels_of_that_display()
    {
        var device = Connect();

        device.Receive(new TouchFrame(1, [C(0, TouchPhase.Down, 0, 0)]));
        device.Receive(new TouchFrame(1, [C(0, TouchPhase.Move, 65535, 32768)]));
        device.Receive(new TouchFrame(1, [C(0, TouchPhase.Up, 65535, 65535)]));

        // The side display starts at x = 2560 and is 1920x1080.
        Assert.Equal<DesktopAction>([
            new TouchInjected([new TouchPoint(0, TouchPhase.Down, 2560, 0)]),
            new TouchInjected([new TouchPoint(0, TouchPhase.Move, 2560 + 1919, 540)]),
            new TouchInjected([new TouchPoint(0, TouchPhase.Up, 2560 + 1919, 1079)]),
        ], _desktop.Actions);
    }

    [Fact]
    public void Every_frame_carries_all_fingers_that_are_down()
    {
        var device = Connect();
        device.Receive(new TouchFrame(0, [C(3, TouchPhase.Down, 0, 0)]));

        device.Receive(new TouchFrame(0, [C(3, TouchPhase.Move, 0, 0), C(5, TouchPhase.Down, 65535, 65535)]));
        device.Receive(new TouchFrame(0, [C(5, TouchPhase.Move, 32768, 32768)]));

        Assert.Equal(new TouchInjected([new TouchPoint(0, TouchPhase.Move, 0, 0), new TouchPoint(1, TouchPhase.Down, 2559, 1439)]), _desktop.Actions[1]);
        Assert.Equal(new TouchInjected([new TouchPoint(1, TouchPhase.Move, 1280, 720), new TouchPoint(0, TouchPhase.Move, 0, 0)]), _desktop.Actions[2]);
    }

    [Fact]
    public void Two_phones_touching_get_different_pointer_ids()
    {
        var a = Connect();
        var b = Connect();
        a.Receive(new TouchFrame(0, [C(0, TouchPhase.Down, 0, 0)]));

        b.Receive(new TouchFrame(0, [C(0, TouchPhase.Down, 65535, 0)]));

        Assert.Equal(new TouchInjected([new TouchPoint(1, TouchPhase.Down, 2559, 0), new TouchPoint(0, TouchPhase.Move, 0, 0)]), _desktop.Actions[^1]);
    }

    [Fact]
    public void A_phone_that_leaves_lifts_its_fingers()
    {
        var device = Connect();
        device.Receive(new TouchFrame(0, [C(0, TouchPhase.Down, 0, 0)]));

        device.Close();

        Assert.Equal(new TouchInjected([new TouchPoint(0, TouchPhase.Up, 0, 0)]), _desktop.Actions[^1]);
    }

    [Fact]
    public void Moves_and_lifts_of_fingers_never_seen_landing_are_ignored()
    {
        var device = Connect();

        device.Receive(new TouchFrame(0, [C(0, TouchPhase.Move, 0, 0), C(1, TouchPhase.Up, 0, 0)]));
        device.Receive(new TouchFrame(9, [C(0, TouchPhase.Down, 0, 0)])); // no such display

        Assert.Empty(_desktop.Actions);
    }

    [Fact]
    public void An_unpaired_device_cannot_touch()
    {
        Assert.Throws<ProtocolException>(() => Connect(Stranger).Receive(new TouchFrame(0, [C(0, TouchPhase.Down, 0, 0)])));
        Assert.Empty(_desktop.Actions);
    }

    [Theory]
    [InlineData(2560, 1440, 0, 2560, 1440)]
    [InlineData(2560, 1440, 720, 1280, 720)]
    [InlineData(1920, 1080, 1440, 1920, 1080)]
    [InlineData(1366, 768, 540, 960, 540)]
    [InlineData(3440, 1440, 1080, 2580, 1080)]
    [InlineData(1281, 721, 0, 1280, 720)]
    public void Output_size_scales_down_keeping_aspect_with_even_sides(int w, int h, int max, int ew, int eh)
    {
        Assert.Equal((ew, eh), CastSizing.OutputSize(w, h, max));
    }

    public static TheoryData<string, string> VideoSamples()
    {
        var data = new TheoryData<string, string>();
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "video-samples.txt")))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var parts = line.Split('|');
            data.Add(parts[0].Trim(), parts[1].Trim());
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(VideoSamples))]
    public void Video_packets_match_the_samples_both_ways(string sample, string hex)
    {
        var tokens = sample.Split(' ');
        var f = tokens.Skip(1).Select(t => t.Split('=')).ToDictionary(kv => kv[0], kv => kv[1]);
        VideoPacket packet = tokens[0] == "VideoFormat"
            ? new VideoFormat(int.Parse(f["width"]), int.Parse(f["height"]))
            : new VideoFrame(bool.Parse(f["keyframe"]), long.Parse(f["pts"]), Convert.FromHexString(f["data"]));
        var bytes = Convert.FromHexString(hex.Replace(" ", ""));

        Assert.Equal(bytes, VideoPackets.Encode(packet));
        Assert.Equal(packet, VideoPackets.Read(new MemoryStream(bytes)));
    }

    private sealed class RecordingCastPort(IReadOnlyList<DisplayInfo> displays) : IScreenCastPort
    {
        public List<string> Log { get; } = [];
        public IReadOnlyList<CastDisplay> GetDisplays() =>
            [.. displays.Select((d, i) => new CastDisplay(d, i == 0 ? 0 : 2560, 0))];
        public void StartCast(int deviceId, CastTarget target, CastSettings s) =>
            Log.Add($"start {deviceId} {((DisplayTarget)target).Display.Id} {s.MaxHeight} {s.BitrateKbps} {s.Fps}");
        public void StopCast(int deviceId) => Log.Add($"stop {deviceId}");
        public void ShowSystemCursor(int deviceId, bool shown) => Log.Add($"cursor {(shown ? "shown" : "left out")} {deviceId}");
        public void ServeVideo(int deviceId, Stream stream) { }
        public event Action<int, string>? CastFailed;
        public void Fail(int deviceId, string reason) => CastFailed?.Invoke(deviceId, reason);
    }
}

public class CastRateControllerTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static CastRateController Rate(int manualKbps = 0, int maxHeight = 0, int nativeHeight = 1080) =>
        new(manualKbps, maxHeight, nativeHeight, 60, TimeSpan.Zero);

    /// <summary>Pictures that all had to wait, 16 ms apart; the change they brought.</summary>
    private static RateDecision Slow(CastRateController rate, int throughputKbps, int from, int pictures = 3)
    {
        var decision = default(RateDecision);
        for (var i = 0; i < pictures && decision == default; i++) decision = rate.OnPicture(true, throughputKbps, Ms(from + i * 16));
        return decision;
    }

    [Fact]
    public void Nothing_changes_while_the_network_keeps_up() =>
        Assert.Equal(default, Rate().OnPicture(behind: false, throughputKbps: 9000, Ms(16)));

    [Fact]
    public void A_hiccup_does_not_cost_picture_quality()
    {
        var rate = Rate();

        Assert.Equal(default, Slow(rate, 5000, from: 100, pictures: 2));
        for (var i = 0; i < 8; i++) Assert.Equal(default, rate.OnPicture(false, 5000, Ms(200 + i * 16)));
        Assert.Equal(default, Slow(rate, 5000, from: 400, pictures: 2));
    }

    [Fact]
    public void A_slow_network_lowers_the_bitrate_to_what_gets_through()
    {
        var rate = Rate();

        Assert.Equal(6000 * 8 / 10, Slow(rate, 6000, from: 100).BitrateKbps);
        Assert.Null(Slow(rate, 5000, from: 200).BitrateKbps); // the last change has not shown yet
        Assert.Equal(5000 * 8 / 10, Slow(rate, 5000, from: 600).BitrateKbps);
    }

    [Fact]
    public void Without_knowing_what_gets_through_it_goes_down_step_by_step()
    {
        var rate = Rate();
        var start = rate.BitrateKbps;

        Assert.Equal(start * 7 / 10, Slow(rate, 0, from: 100).BitrateKbps);
        Assert.Null(Slow(rate, 0, from: 600).BitrateKbps);
        Assert.Equal(start * 7 / 10 * 7 / 10, Slow(rate, 0, from: 1200).BitrateKbps);
    }

    [Fact]
    public void A_calm_network_raises_the_bitrate_again_but_not_soon_to_what_was_too_much()
    {
        var rate = Rate();
        var tooMuch = rate.BitrateKbps;
        var lowered = Slow(rate, 8000, from: 100).BitrateKbps!.Value;

        Assert.Null(rate.OnPicture(false, 0, Ms(3000)).BitrateKbps);
        Assert.Equal(lowered * 115 / 100, rate.OnPicture(false, 0, Ms(4200)).BitrateKbps);
        for (var t = 8300; t < 29_000; t += 4100) rate.OnPicture(false, 0, Ms(t));
        Assert.Equal(tooMuch * 85 / 100, rate.BitrateKbps);
        for (var t = 32_000; t < 60_000; t += 4100) rate.OnPicture(false, 0, Ms(t));
        Assert.True(rate.BitrateKbps > tooMuch);
    }

    [Fact]
    public void It_does_not_fill_a_fast_network_for_nothing()
    {
        var rate = Rate();

        for (var t = 0; t < 200_000; t += 4100) rate.OnPicture(false, 0, Ms(t));

        Assert.Equal(CastRateController.DefaultKbps(1080, 60) * 8 / 5, rate.BitrateKbps);
    }

    [Fact]
    public void A_manual_bitrate_is_kept()
    {
        var rate = Rate(manualKbps: 5000);

        Assert.Equal(default, Slow(rate, 1000, from: 100, pictures: 20));
        Assert.Equal(default, rate.OnPicture(false, 0, Ms(9000)));
        Assert.Equal(5000, rate.BitrateKbps);
    }

    [Fact]
    public void Lasting_congestion_lowers_the_resolution_and_calm_brings_it_back()
    {
        var rate = Rate();
        int? shrunk = null;
        var t = 7000;
        for (var i = 0; i < 12 && shrunk is null; i++, t += 1100) shrunk = Slow(rate, 2000, t).MaxHeight;
        Assert.Equal(900, shrunk);
        Assert.Equal(900, rate.MaxHeight);

        int? grown = null;
        var calmSince = t;
        for (var i = 0; i < 60 && grown is null; i++, t += 4100) grown = rate.OnPicture(false, 0, Ms(t)).MaxHeight;

        Assert.Equal(1080, grown);
        Assert.True(t - calmSince > 15_000); // it shows, so not at every let-up
    }

    [Fact]
    public void Automatic_mode_never_exceeds_the_chosen_resolution()
    {
        var rate = Rate(maxHeight: 720, nativeHeight: 1440);
        for (var t = 0; t < 160_000; t += 4100) Assert.Null(rate.OnPicture(false, 0, Ms(t)).MaxHeight);
        Assert.Equal(720, rate.MaxHeight);
    }
}

public class PictureFlowTests
{
    private readonly PictureFlow _flow = new();
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    public PictureFlowTests() => _flow.WillReport();

    /// <summary>Pictures that arrive as they should: sent every 16 ms, taken 10 ms later.</summary>
    private int Smooth(int pictures, int from = 0)
    {
        for (var i = 0; i < pictures; i++, from += 16)
        {
            _flow.Sent(1000, Ms(from));
            _flow.Taken(Ms(from + 10));
        }
        return from;
    }

    [Fact]
    public void Pictures_flow_while_they_arrive_on_time()
    {
        var now = Smooth(20);

        Assert.True(_flow.Ready(0, Ms(now)));
        Assert.False(_flow.WasBehind());
    }

    [Fact]
    public void When_one_is_late_no_more_are_made_until_it_has_been_taken()
    {
        var now = Smooth(20);
        _flow.Sent(1000, Ms(now));

        Assert.True(_flow.Ready(0, Ms(now + 50)));
        Assert.False(_flow.Ready(0, Ms(now + 60)));
        _flow.Taken(Ms(now + 80));

        Assert.True(_flow.Ready(0, Ms(now + 80)));
        Assert.True(_flow.WasBehind());
        Assert.False(_flow.WasBehind());
    }

    [Fact]
    public void A_way_that_became_longer_for_good_is_not_late_forever()
    {
        var now = Smooth(20);
        for (var i = 0; i < 700; i++, now += 16)
        {
            _flow.Sent(1000, Ms(now));
            if (i >= 7) _flow.Taken(Ms(now + 3)); // 115 ms on the way from now on
        }

        Assert.True(_flow.Ready(0, Ms(now)));
    }

    [Fact]
    public void Only_a_few_pictures_wait_for_a_phone_that_is_still_setting_up_its_decoder()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.True(_flow.Ready(0, Ms(i * 16)));
            _flow.Sent(1000, Ms(i * 16));
        }

        Assert.False(_flow.Ready(0, Ms(48)));
        Assert.False(_flow.WasBehind()); // that says nothing about the network
    }

    [Fact]
    public void A_connection_that_takes_nothing_still_gets_a_picture_now_and_then()
    {
        var now = Smooth(20);
        _flow.Sent(1000, Ms(now));

        Assert.False(_flow.Ready(0, Ms(now + 900)));
        Assert.True(_flow.Ready(0, Ms(now + 1100)));
        _flow.Sent(1000, Ms(now + 1100));
        Assert.False(_flow.Ready(0, Ms(now + 1200)));
    }

    [Fact]
    public void What_gets_through_is_measured_over_the_last_moments()
    {
        _flow.Sent(30_000, Ms(0));
        _flow.Sent(30_000, Ms(0));
        _flow.Taken(Ms(100));
        _flow.Taken(Ms(200));

        Assert.Equal(60_000 * 8 / 300, _flow.ThroughputKbps(Ms(300)));
        Assert.Equal(0, _flow.ThroughputKbps(Ms(600)));
    }

    [Fact]
    public void For_an_older_phone_only_what_waits_here_counts()
    {
        var flow = new PictureFlow();
        for (var i = 0; i < 100; i++) flow.Sent(1000, Ms(i * 16));

        Assert.True(flow.Ready(1, Ms(5000)));
        Assert.False(flow.WasBehind());
        Assert.False(flow.Ready(2, Ms(5000)));
        Assert.True(flow.WasBehind());
    }
}

public class H264ParameterSetsTests
{
    private static readonly byte[] Sps = [0x67, 0x64, 0x00, 0x28];
    private static readonly byte[] Pps = [0x68, 0xEE, 0x3C];
    private static readonly byte[] Idr = [0x65, 0x88, 0x84];
    private static readonly byte[] Delta = [0x41, 0x9A, 0x02];

    private static byte[] Au(params byte[][] nals) => [.. nals.SelectMany(n => (byte[])[0, 0, 0, 1, .. n])];

    [Fact]
    public void A_keyframe_without_parameter_sets_gets_the_last_ones_in_front()
    {
        var sets = new H264ParameterSets();
        sets.Prepare(Au(Sps, Pps, Idr));

        var (data, keyframe) = sets.Prepare(Au(Idr));

        Assert.True(keyframe);
        Assert.Equal(Au(Sps, Pps, Idr), data);
    }

    [Fact]
    public void Delta_frames_pass_through_unchanged_and_are_not_keyframes()
    {
        var sets = new H264ParameterSets();
        sets.Prepare(Au(Sps, Pps, Idr));
        var delta = Au(Delta);

        var (data, keyframe) = sets.Prepare(delta);

        Assert.False(keyframe);
        Assert.Same(delta, data);
    }

    [Fact]
    public void Parameter_sets_can_come_from_the_media_type_instead()
    {
        var sets = new H264ParameterSets();
        sets.Learn([0, 0, 1, .. Sps, 0, 0, 1, .. Pps]);

        Assert.Equal(Au(Sps, Pps, Idr), sets.Prepare(Au(Idr)).Data);
    }

    [Fact]
    public void Keyframes_are_found_by_their_idr_slice_whatever_flag_the_encoder_set()
    {
        Assert.True(new H264ParameterSets().Prepare([0, 0, 1, .. Idr]).Keyframe);
        Assert.False(new H264ParameterSets().Prepare(Au(Sps, Pps)).Keyframe);
    }
}
