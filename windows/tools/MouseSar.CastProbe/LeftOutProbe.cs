using System.Diagnostics;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;

/// <summary>
/// Whether a 独立光标 that its 手机端 draws itself stays out of the picture: moves one over a screen that does not change
/// otherwise, and compares how much there is to send with it in the picture and without.
/// </summary>
internal static class LeftOutProbe
{
    public static bool Run(ICastSource source, DisplayInfo display)
    {
        if (!CursorOverlay.CanLeaveOut())
        {
            Console.WriteLine("Cursor left out of the picture: this Windows cannot");
            return false;
        }
        var (shown, leftOut) = (Kbps(source, display, false), Kbps(source, display, true));
        Console.WriteLine($"A cursor moving on a still screen: {shown:0} kbps, left out of the picture {leftOut:0} kbps");
        return leftOut < shown / 5;
    }

    private static double Kbps(ICastSource source, DisplayInfo display, bool leftOut)
    {
        var clock = Stopwatch.StartNew();
        using var overlay = new CursorOverlay(() =>
        {
            var angle = clock.Elapsed.TotalSeconds * 3;
            return [new CursorVisual(1, display.Width / 2 + 250 * Math.Cos(angle), display.Height / 2 + 250 * Math.Sin(angle),
                CursorStyle.Arrow, 1, 0, 0, 0xFFFFFF, 0x1C94FF, 70, "手机", LeftOut: leftOut)];
        });
        var network = new PaceProbe.Network(clock);
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, 6000, 30)))
        {
            sender.Start();
            Thread.Sleep(4000);
        }
        // The first two seconds are starting up, and making the first picture clear.
        return network.Pictures().Where(p => p.At > TimeSpan.FromSeconds(2)).Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / 2.0;
    }
}
