using System.IO.Pipes;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Tests;

/// <summary>投屏 over a real (in-memory) connection, with casters that behave like the graphics drivers out there.</summary>
public sealed class VideoSenderTests : IDisposable
{
    private static readonly CastTarget Screen = new DisplayTarget(new DisplayInfo(0, "显示器 1", 2560, 1440, true));
    private static readonly byte[] Keyframe = [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3];
    private static readonly byte[] BareKeyframe = [0, 0, 0, 1, 0x65, 3];
    private static readonly byte[] Delta = [0, 0, 0, 1, 0x41, 4];

    private readonly AnonymousPipeServerStream _phone = new(PipeDirection.In);
    private readonly AnonymousPipeClientStream _pc;
    private readonly FakeSource _source = new();
    private VideoSender? _sender;

    public VideoSenderTests() => _pc = new AnonymousPipeClientStream(PipeDirection.Out, _phone.ClientSafePipeHandle);

    public void Dispose()
    {
        _sender?.Dispose();
        _phone.Dispose();
    }

    private VideoSender Start(int maxHeight = 0, int patienceMs = 10_000)
    {
        _sender = new VideoSender(_pc, _source, Screen, new CastSettings(maxHeight, 0, 60), patience: TimeSpan.FromMilliseconds(patienceMs));
        _sender.Start();
        return _sender;
    }

    private VideoPacket? Next() => VideoPackets.Read(_phone);

    [Fact]
    public void Sends_the_size_and_then_the_pictures()
    {
        _source.OnStart = caster => { caster.Output(Keyframe, false, 0); caster.Output(Delta, false, 16_000); };

        Start(maxHeight: 720);

        Assert.Equal(new VideoFormat(1280, 720), Next());
        Assert.Equal(new VideoFrame(true, 0, Keyframe), Next());
        Assert.Equal(new VideoFrame(false, 16_000, Delta), Next());
        Assert.False(_source.Specs.Single().Compatible);
    }

    [Fact]
    public void A_driver_that_fails_to_start_makes_it_go_the_compatible_way()
    {
        _source.OnCreate = spec => { if (!spec.Compatible) throw new InvalidOperationException("no encoder"); };
        _source.OnStart = caster => caster.Output(Keyframe, false, 0);
        var fellBack = 0;
        _sender = new VideoSender(_pc, _source, Screen, new CastSettings(0, 0, 60));
        _sender.FellBack += () => fellBack++;

        _sender.Start();

        Next(); // the size announced for the first try
        Assert.Equal(new VideoFormat(1920, 1080), Next()); // done on the CPU, so not at full size
        Assert.Equal(new VideoFrame(true, 0, Keyframe), Next());
        Assert.Equal((true, 30), (_source.Specs[^1].Compatible, _source.Specs[^1].Fps));
        Assert.Equal(1, fellBack);
    }

    [Fact]
    public void A_running_cast_starts_again_when_the_system_cursor_goes_in_or_out_of_its_picture()
    {
        var sender = Start();
        Assert.True(_source.Specs.Single().SystemCursor);

        sender.ShowSystemCursor(false);
        Assert.True(SpinWait.SpinUntil(() => Started() == 2, 5000));
        sender.ShowSystemCursor(false); // it is out already
        sender.ShowSystemCursor(true);
        Assert.True(SpinWait.SpinUntil(() => Started() == 3, 5000));
        sender.Retarget(new WindowTarget(1, "记事本", 800, 600), new CastSettings(0, 0, 60));
        sender.ShowSystemCursor(false); // a window has none anyway
        sender.Retarget(Screen, new CastSettings(0, 0, 60));

        lock (_source.Casters) Assert.Equal([true, false, true, true, false], _source.Specs.Select(s => s.SystemCursor));

        int Started() { lock (_source.Casters) return _source.Casters.Count; }
    }

    [Fact]
    public void Told_before_it_starts_it_starts_only_once()
    {
        _sender = new VideoSender(_pc, _source, Screen, new CastSettings(0, 0, 60));
        _sender.ShowSystemCursor(false);
        _sender.Start();
        Thread.Sleep(100);

        lock (_source.Casters) Assert.False(_source.Specs.Single().SystemCursor);
    }

    [Fact]
    public void A_driver_that_breaks_while_running_makes_it_go_the_compatible_way()
    {
        _source.OnStart = caster =>
        {
            if (caster.Spec.Compatible) caster.Output(Keyframe, false, 0);
            else caster.Break(new InvalidOperationException("E_UNEXPECTED"));
        };

        Start();

        Next();
        Next();
        Assert.Equal(new VideoFrame(true, 0, Keyframe), Next());
        Assert.True(_source.Casters[0].Disposed);
    }

    [Fact]
    public void A_driver_that_never_delivers_makes_it_go_the_compatible_way()
    {
        _source.OnStart = caster => { if (caster.Spec.Compatible) caster.Output(Keyframe, false, 0); };

        Start(patienceMs: 200);

        Next();
        Next();
        Assert.Equal(new VideoFrame(true, 0, Keyframe), Next());
    }

    [Fact]
    public void When_nothing_works_it_ends_with_a_reason()
    {
        _source.OnCreate = _ => throw new InvalidOperationException("什么都不行");
        var reasons = new List<string>();
        _sender = new VideoSender(_pc, _source, Screen, new CastSettings(0, 0, 60));
        _sender.Failed += reasons.Add;

        _sender.Start();

        Assert.Contains("什么都不行", reasons.Single());
        Assert.True(_sender.Ended);
        Next();
        Next();
        Assert.Null(Next()); // the connection is closed
    }

    [Fact]
    public void Nothing_undecodable_is_sent_before_the_first_complete_keyframe()
    {
        _source.OnStart = caster =>
        {
            caster.Output(Delta, false, 0);
            caster.Output(BareKeyframe, true, 1); // no SPS/PPS anywhere yet
            caster.Header = Keyframe[..12];
            caster.Output(BareKeyframe, true, 2);
        };

        Start();

        Next();
        Assert.Equal(new VideoFrame(true, 2, Keyframe), Next());
        Assert.True(_source.Casters[0].KeyframesRequested >= 2);
    }

    [Fact]
    public void A_window_that_changes_size_gets_a_picture_of_its_new_shape()
    {
        _source.OnStart = caster => caster.Output(Keyframe, false, 0);
        Start(maxHeight: 720);
        Next();
        Next();

        _source.Casters[0].Resize(800, 600);

        Assert.Equal(new VideoFormat(800, 600), Next());
        Assert.Equal(new VideoFrame(true, 0, Keyframe), Next());
        Assert.True(_source.Casters[0].Disposed);
        Assert.False(_source.Specs[^1].Compatible);
    }

    [Fact]
    public void No_new_picture_is_made_while_the_phone_has_not_taken_the_earlier_ones()
    {
        _source.OnStart = caster => caster.Output(Keyframe, false, 0);
        var sender = Start();
        sender.WillReport();
        var caster = _source.Casters[0];
        caster.Output(Delta, false, 1);
        Assert.True(caster.Ready());
        caster.Output(Delta, false, 2);

        Assert.False(caster.Ready());
        sender.PictureTaken();
        Assert.True(caster.Ready());
    }

    [Fact]
    public void A_phone_that_does_not_report_is_sent_pictures_as_fast_as_the_network_takes_them()
    {
        _source.OnStart = caster => caster.Output(Keyframe, false, 0);
        Start();
        var caster = _source.Casters[0];
        for (var i = 0; i < 100; i++) caster.Output(Delta, false, i);
        for (var i = 0; i < 102; i++) Next();

        Assert.True(SpinWait.SpinUntil(caster.Ready, 1000));
    }

    [Fact]
    public void The_phone_can_ask_for_the_compatible_way_once()
    {
        _source.OnStart = caster => caster.Output(Keyframe, false, 0);
        var sender = Start();

        sender.UseCompatible("手机端显示不出画面", null);
        sender.UseCompatible("手机端显示不出画面", null);

        Assert.Equal([false, true], _source.Specs.Select(s => s.Compatible));
    }

    [Fact]
    public async Task Says_when_the_last_cast_is_over_and_taken_down()
    {
        using var casts = new CastManager(_source);
        var over = new List<int>(); // how many casters were still there each time
        casts.AllEnded += () => { lock (over) over.Add(_source.Casters.Count(c => !c.Disposed)); };
        var (first, second) = (new QuietPhone(), new QuietPhone());
        casts.StartCast(1, Screen, new CastSettings(0, 0, 60));
        casts.StartCast(2, Screen, new CastSettings(0, 0, 60));
        var threads = new[] { (Id: 1, first), (Id: 2, second) }.Select(p => Task.Run(() => casts.ServeVideo(p.Id, p.Item2))).ToArray();
        Assert.True(SpinWait.SpinUntil(() => { lock (_source.Casters) return _source.Casters.Count == 2; }, 5000));

        first.Dispose(); // it just goes away
        await threads[0].WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(over);

        casts.StopCast(2); // it says so
        await threads[1].WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([0], over);
    }

    /// <summary>A video connection on which the 手机端 says nothing, until either side closes it.</summary>
    private sealed class QuietPhone : Stream
    {
        private readonly ManualResetEventSlim _closed = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { _closed.Wait(); return 0; }
        public override void Write(byte[] buffer, int offset, int count) { }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) => _closed.Set();
    }

    private sealed class FakeSource : ICastSource
    {
        public Action<CastSpec> OnCreate { get; set; } = _ => { };
        public Action<FakeCaster> OnStart { get; set; } = _ => { };
        public List<CastSpec> Specs { get; } = [];
        public List<FakeCaster> Casters { get; } = [];

        public IReadOnlyList<CastDisplay> GetDisplays() => [];

        public ICaster Create(CastSpec spec)
        {
            Specs.Add(spec);
            OnCreate(spec);
            var caster = new FakeCaster(spec, OnStart);
            lock (Casters) Casters.Add(caster);
            return caster;
        }
    }

    private sealed class FakeCaster(CastSpec spec, Action<FakeCaster> onStart) : ICaster
    {
        public CastSpec Spec => spec;
        public Action<byte[], bool, long> Output { get; private set; } = null!;
        public Func<bool> Ready { get; private set; } = null!;
        public byte[]? Header { get; set; }
        public bool Disposed { get; private set; }
        public int KeyframesRequested { get; private set; }
        public string Description => "假的";
        public byte[]? SequenceHeader => Header;
        public event Action<Exception>? Failed;
        public event Action<int, int>? Resized;

        public void Break(Exception e) => Failed?.Invoke(e);
        public void Resize(int width, int height) => Resized?.Invoke(width, height);
        public void Start(Action<byte[], bool, long> output, Func<bool> ready) { (Output, Ready) = (output, ready); onStart(this); }
        public void SetBitrate(int kbps) { }
        public void RequestKeyframe() => KeyframesRequested++;
        public void Dispose() => Disposed = true;
    }
}
