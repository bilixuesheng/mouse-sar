using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

public class CastTests
{
    private const string Phone = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Stranger = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
    private static readonly DisplayInfo Main = new(0, "显示器 1", 2560, 1440, true);
    private static readonly DisplayInfo Side = new(1, "显示器 2", 1920, 1080, false);

    private readonly RecordingCastPort _cast = new([Main, Side]);
    private readonly RecordingDesktopPort _desktop = new();
    private readonly SessionCore _session;
    private readonly List<Message> _replies = [];

    public CastTests() => _session = new SessionCore(_desktop, new SessionOptions
    {
        PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(Phone, "手机", DateTimeOffset.UnixEpoch)]),
        ScreenCast = _cast,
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
        public void ServeVideo(int deviceId, Stream stream) { }
        public event Action<int, string>? CastFailed;
        public void Fail(int deviceId, string reason) => CastFailed?.Invoke(deviceId, reason);
    }
}

public class CastRateControllerTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Frames_are_sent_while_the_network_keeps_up()
    {
        var rate = new CastRateController(0, 0, 1080, 60, TimeSpan.Zero);

        var decision = rate.OnFrame(keyframe: false, queuedFrames: 2, Ms(16));

        Assert.True(decision.Send);
        Assert.Null(decision.BitrateKbps);
    }

    [Fact]
    public void A_backed_up_network_drops_frames_until_it_drains_then_restarts_from_a_keyframe()
    {
        var rate = new CastRateController(0, 0, 1080, 60, TimeSpan.Zero);

        var congested = rate.OnFrame(false, CastRateController.CongestedQueue, Ms(100));
        var draining = rate.OnFrame(false, 3, Ms(116));
        var drained = rate.OnFrame(false, 0, Ms(133));
        var delta = rate.OnFrame(false, 0, Ms(150));
        var key = rate.OnFrame(true, 0, Ms(166));
        var after = rate.OnFrame(false, 0, Ms(183));

        Assert.False(congested.Send);
        Assert.False(draining.Send);
        Assert.True(drained.RequestKeyframe);
        Assert.False(drained.Send);
        Assert.False(delta.Send); // would reference a dropped frame
        Assert.True(key.Send);
        Assert.True(after.Send);
    }

    [Fact]
    public void Congestion_lowers_the_bitrate_at_most_once_a_second()
    {
        var rate = new CastRateController(0, 0, 1080, 60, TimeSpan.Zero);
        var start = rate.BitrateKbps;

        var first = rate.OnFrame(false, 10, Ms(100));
        var soon = rate.OnFrame(false, 10, Ms(500));
        var later = rate.OnFrame(false, 10, Ms(1200));

        Assert.Equal(start * 7 / 10, first.BitrateKbps);
        Assert.Null(soon.BitrateKbps);
        Assert.Equal(start * 7 / 10 * 7 / 10, later.BitrateKbps);
    }

    [Fact]
    public void A_calm_network_raises_the_bitrate_again()
    {
        var rate = new CastRateController(0, 0, 1080, 60, TimeSpan.Zero);
        rate.OnFrame(false, 10, Ms(100));
        var lowered = rate.BitrateKbps;
        rate.OnFrame(false, 0, Ms(200));

        var tooSoon = rate.OnFrame(true, 0, Ms(3000));
        var raised = rate.OnFrame(false, 0, Ms(4200));

        Assert.Null(tooSoon.BitrateKbps);
        Assert.Equal(lowered * 115 / 100, raised.BitrateKbps);
    }

    [Fact]
    public void A_manual_bitrate_is_kept_but_frames_are_still_dropped_when_backed_up()
    {
        var rate = new CastRateController(5000, 0, 1080, 60, TimeSpan.Zero);

        var congested = rate.OnFrame(false, 20, Ms(100));
        var calm = rate.OnFrame(false, 0, Ms(9000));

        Assert.False(congested.Send);
        Assert.Null(congested.BitrateKbps);
        Assert.Null(calm.BitrateKbps);
        Assert.Equal(5000, rate.BitrateKbps);
    }

    [Fact]
    public void Lasting_congestion_lowers_the_resolution_and_calm_brings_it_back()
    {
        var rate = new CastRateController(0, 0, 1080, 60, TimeSpan.Zero);
        int? shrunk = null;
        var t = 7000;
        for (var i = 0; i < 12 && shrunk is null; i++, t += 1100) shrunk = rate.OnFrame(false, 10, Ms(t)).MaxHeight;
        Assert.Equal(900, shrunk);
        Assert.Equal(900, rate.MaxHeight);

        rate.OnFrame(false, 0, Ms(t));
        int? grown = null;
        for (var i = 0; i < 60 && grown is null; i++, t += 4100) grown = rate.OnFrame(i % 60 == 0, 0, Ms(t)).MaxHeight;

        Assert.Equal(1080, grown);
    }

    [Fact]
    public void Automatic_mode_never_exceeds_the_chosen_resolution()
    {
        var rate = new CastRateController(0, 720, 1440, 60, TimeSpan.Zero);
        var t = 0;
        for (var i = 0; i < 40; i++, t += 4100) Assert.Null(rate.OnFrame(false, 0, Ms(t)).MaxHeight);
        Assert.Equal(720, rate.MaxHeight);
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
