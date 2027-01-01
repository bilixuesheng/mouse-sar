using System.Net.Sockets;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Platform;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;

// Usage: MouseSar.CastProbe <out.h264> [seconds]
// Casts the primary display the way the app does, first with the graphics driver and then the compatible way, and
// writes what the phone would receive to <out.h264> and <out>-compatible.h264. Then tries the system cursor and the
// clipboard, and measures how evenly and how soon pictures come while the mouse keeps moving, and what happens when the
// whole screen changes. Then the same for a single window that another one covers. Last, whether pictures that are the
// same are noticed, whether a 独立光标 and the system cursor can be kept out of the picture, what the copies of the
// system cursors look like, and whether the system cursor can look like a 独立光标 itself (鼠标换装).
// Exit code 0 when all of it works.
if (args is ["demo", ..])
{
    Demo.Run(args[1..]);
    return 0;
}
if (args is ["dress"])
{
    DressLook.Run();
    return 0;
}
if (args is ["look"])
{
    var screen = new ScreenCastSource(() => []);
    return MouseLookProbe.Run(screen, screen.GetDisplays().First(d => d.Info.Primary).Info, "../dist/look.h264") ? 0 : 1;
}
if (args is ["fixture"])
{
    WindowPaceProbe.RunFixture();
    return 0;
}
var output = Path.GetFullPath(args.Length > 0 ? args[0] : "probe.h264");
var seconds = args.Length > 1 ? int.Parse(args[1]) : 4;
Directory.CreateDirectory(Path.GetDirectoryName(output)!);

var source = new ScreenCastSource(() => []);
var display = source.GetDisplays().First(d => d.Info.Primary).Info;
Console.WriteLine($"Display {display.Name} {display.Width}x{display.Height}");
var ok = Probe(compatible: false, output)
    & Probe(compatible: true, Path.ChangeExtension(output, null) + "-compatible.h264");

// 瞬移点击 hides the system cursor while it is away.
foreach (var when in new[] { "at once", "after a second" })
{
    var before = SystemCursor.Showing();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var hidden = SystemCursor.Show(false);
    var took = clock.Elapsed.TotalMilliseconds;
    var during = SystemCursor.Showing();
    var shown = SystemCursor.Show(true);
    Console.WriteLine($"Hiding the system cursor {when}: {hidden} in {took:0.0} ms, back: {shown}; "
        + $"reported showing {before} -> {during} -> {SystemCursor.Showing()}; {SystemCursor.ShowProblem ?? "no problem"}");
    Thread.Sleep(1000);
}
ok &= ClipboardProbe.Run();
foreach (var (fps, compatible) in new[] { (60, false), (30, false), (30, true) }) ok &= PaceProbe.Run(source, display, fps, compatible);
ok &= WindowPaceProbe.Run();
ok &= SceneProbe.Run(source, display);
ok &= SameProbe.Run();
ok &= LeftOutProbe.Run(source, display);
ok &= SystemCursorProbe.Run(source, display, Path.Combine(Path.GetDirectoryName(output)!, "system-cursors.png"));
ok &= MouseLookProbe.Run(source, display, Path.ChangeExtension(output, null) + "-mouse-look.h264");
// Whether this Windows can put the app's packets first (Windows Server comes without that).
// It must be a connection that leaves this PC, but nothing is sent on it.
using (var elsewhere = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
{
    elsewhere.Connect("github.com", 443);
    Console.WriteLine($"Network priority: {NetworkPriority.Raise(elsewhere) ?? "raised"}");
}
return ok ? 0 : 1;

bool Probe(bool compatible, string path)
{
    Console.WriteLine($"--- {(compatible ? "Compatible" : "Default")}");
    var connection = new MemoryStream();
    string? failure = null;
    using (var sender = new VideoSender(connection, source, new DisplayTarget(display), new CastSettings(720, 2000, 30), compatible))
    {
        sender.Report += (message, e) => Console.WriteLine(e is null ? message : $"{message}: {e}");
        sender.Failed += reason => failure = reason;
        sender.Start();
        for (var i = 0; i < seconds * 10 && failure is null; i++) Thread.Sleep(100);
    }
    var received = new MemoryStream(connection.ToArray());
    var (frames, keyframes) = (0, 0);
    using var file = File.Create(path);
    while (NextPacket(received) is { } packet)
    {
        if (packet is not VideoFrame frame) continue;
        file.Write(frame.Data);
        frames++;
        if (frame.Keyframe) keyframes++;
    }
    Console.WriteLine($"Frames: {frames}, keyframes: {keyframes}{(failure is null ? "" : $", failed: {failure}")}");
    return failure is null && frames >= seconds * 5 && keyframes > 0;
}

// The last packet may be cut off, as when a real connection closes.
static VideoPacket? NextPacket(Stream stream)
{
    try { return VideoPackets.Read(stream); }
    catch (IOException) { return null; }
}
