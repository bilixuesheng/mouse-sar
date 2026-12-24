using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;

/// <summary>
/// How even and how prompt a cast is on this machine: keeps the mouse moving, so the screen always has something new, and
/// notes when each picture is handed to the network.
/// </summary>
internal static class PaceProbe
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(5);

    public static bool Run(ICastSource source, DisplayInfo display, int fps, bool compatible)
    {
        var clock = Stopwatch.StartNew();
        var timed = new TimedSource(source, clock);
        var network = new Network(clock);
        string? failure = null;
        var used = "";
        var stop = false;
        var mouse = new Thread(() =>
        {
            for (var step = 0; !Volatile.Read(ref stop); step++)
            {
                SetCursorPos(display.Width / 2 + (int)(200 * Math.Cos(step / 20.0)), display.Height / 2 + (int)(200 * Math.Sin(step / 20.0)));
                Thread.Sleep(5);
            }
        }) { IsBackground = true };
        using (var sender = new VideoSender(network, timed, new DisplayTarget(display), new CastSettings(0, 0, fps), compatible))
        {
            sender.Report += (message, e) => Console.WriteLine(e is null ? message : $"{message}: {e}");
            sender.Failed += reason => failure = reason;
            mouse.Start();
            sender.Start();
            Thread.Sleep(1000);
            var cost = Cost.Start();
            for (var i = 0; i < (Length.TotalSeconds - 1) * 10 && failure is null; i++) Thread.Sleep(100);
            used = cost.SoFar();
        }
        Volatile.Write(ref stop, true);
        mouse.Join();
        // The first second is starting up.
        var pictures = network.Pictures().Where(p => p.At - timed.Created > TimeSpan.FromSeconds(1)).ToList();
        if (failure is not null || pictures.Count < 10)
        {
            Console.WriteLine($"Pace {fps} fps{(compatible ? ", compatible" : "")}: {pictures.Count} pictures, {failure ?? "too few"}");
            return false;
        }
        var gaps = pictures.Zip(pictures.Skip(1), (a, b) => (b.At - a.At).TotalMilliseconds).Order().ToList();
        // A picture's time is that of the caster's clock, which starts when it is made.
        var ages = pictures.Select(p => (p.At - timed.Created).TotalMilliseconds - p.Frame.PtsMicros / 1000.0).Order().ToList();
        Console.WriteLine($"Pace {fps} fps{(compatible ? ", compatible" : "")}: {pictures.Count / (Length.TotalSeconds - 1):0.0} pictures/s, "
            + $"{pictures.Count(p => p.Frame.Keyframe)} keyframes; between them {Spread(gaps)} ms; encoded and handed over after {Spread(ages)} ms; "
            + $"{pictures.Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / (Length.TotalSeconds - 1):0} kbps; {used}");
        return true;
    }

    public static string Spread(List<double> sorted) =>
        $"{sorted[sorted.Count / 2]:0.0} (5% {sorted[sorted.Count / 20]:0.0}, 95% {sorted[sorted.Count * 95 / 100]:0.0}, worst {sorted[^1]:0.0})";

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    private sealed class TimedSource(ICastSource source, Stopwatch clock) : ICastSource
    {
        public TimeSpan Created { get; private set; }

        public IReadOnlyList<CastDisplay> GetDisplays() => source.GetDisplays();

        public ICaster Create(CastSpec spec)
        {
            Created = clock.Elapsed;
            return source.Create(spec);
        }
    }

    /// <summary>A connection that takes everything at once and notes when.</summary>
    internal sealed class Network(Stopwatch clock) : MemoryStream
    {
        private readonly List<(TimeSpan At, byte[] Packet)> _packets = [];

        public IEnumerable<(TimeSpan At, VideoFrame Frame)> Pictures()
        {
            lock (_packets)
                return [.. _packets.Select(p => (p.At, VideoPackets.Read(new MemoryStream(p.Packet)) as VideoFrame)).Where(p => p.Item2 is not null).Select(p => (p.At, p.Item2!))];
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var at = clock.Elapsed;
            lock (_packets) _packets.Add((at, buffer.ToArray()));
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    }
}
