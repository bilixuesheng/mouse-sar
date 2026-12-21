using MouseSar.Core.Cast;
using MouseSar.Platform;
using MouseSar.Platform.Cast;

// Usage: MouseSar.CastProbe <out.h264> [seconds] [software]
// Exit code 0 when frames came out and at least one keyframe carries SPS and PPS.
var output = args.Length > 0 ? args[0] : "probe.h264";
var seconds = args.Length > 1 ? int.Parse(args[1]) : 4;
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
var monitor = Displays.Enumerate().First(m => m.Info.Primary);
var (width, height) = CastSizing.OutputSize(monitor.Width, monitor.Height, 720);
Console.WriteLine($"Display {monitor.Info.Name} {monitor.Width}x{monitor.Height} -> {width}x{height}");

var sets = new H264ParameterSets();
var (frames, keyframes, bytes) = (0, 0, 0L);
Exception? failure = null;
using (var file = File.Create(output))
using (var caster = new ScreenCaster(monitor.Handle, width, height, 30, 2000, (data, _, _) =>
{
    lock (sets)
    {
        var (prepared, keyframe) = sets.Prepare(data);
        file.Write(prepared);
        frames++;
        if (keyframe) keyframes++;
        bytes += prepared.Length;
    }
}))
{
    caster.Failed += e => failure = e;
    Console.WriteLine($"Encoder: {(caster.IsHardwareEncoding ? "hardware" : "software")}");
    var until = DateTime.UtcNow.AddSeconds(seconds);
    while (DateTime.UtcNow < until && failure is null) Thread.Sleep(100);
}
Console.WriteLine($"Frames: {frames}, keyframes: {keyframes}, bytes: {bytes}, SPS/PPS known: {sets.Known}");
if (failure is not null) Console.WriteLine($"Failed: {failure}");
return failure is null && frames > 0 && keyframes > 0 && sets.Known ? 0 : 1;
