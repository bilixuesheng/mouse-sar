using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;

/// <summary>
/// Whether the system cursor can be left out of the picture for a 手机端 that draws it itself (接管光标), also in the middle of
/// a cast over a screen that does not change; and what its copies look like, on light and dark (system-cursors.png).
/// </summary>
internal static class SystemCursorProbe
{
    public static bool Run(ICastSource source, DisplayInfo display, string sheet)
    {
        // Without a mouse, as in CI, Windows shows its cursor only once something moves it as one would.
        mouse_event(1 /* MOVE */, 1, 0, 0, 0);
        mouse_event(1, -1, 0, 0, 0);
        var (shown, _) = Cast(source, display, _ => false);
        var (leftOut, _) = Cast(source, display, _ => true);
        // Put away and shown again while it rests: each time a picture has to come that says so.
        var (_, changes) = Cast(source, display, at => at.TotalSeconds is > 3 and < 5, moves: false, seconds: 7, record: Path.Combine(Path.GetDirectoryName(sheet)!, "cast-probe-system-cursor.h264"));
        var copies = Copies(sheet);
        Console.WriteLine($"The system cursor moving on a still screen: {shown:0} kbps, left out of the picture {leftOut:0} kbps; "
            + $"put away while it rests, a picture says so after {Text(changes.Away)}, back after {Text(changes.Back)}; {copies.Text}");
        return leftOut < shown / 1.5 && changes is { Away: < 200, Back: < 200 } && copies.Good;

        static string Text(double? ms) => ms is { } some ? $"{some:0} ms" : "never";
    }

    /// <param name="leftOut">At which times it is to be left out.</param>
    private static (double Kbps, (double? Away, double? Back) Changes) Cast(
        ICastSource source, DisplayInfo display, Func<TimeSpan, bool> leftOut, bool moves = true, double seconds = 4.5, string? record = null)
    {
        var clock = Stopwatch.StartNew();
        var network = new PaceProbe.Network(clock);
        TimeSpan? away = null, back = null;
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, 6000, 30)))
        {
            var now = leftOut(TimeSpan.Zero);
            sender.ShowSystemCursor(!now);
            SetCursorPos(display.Width / 2, display.Height / 2);
            sender.Start();
            while (clock.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                if (moves)
                {
                    var angle = clock.Elapsed.TotalSeconds * 3;
                    SetCursorPos(display.Width / 2 + (int)(250 * Math.Cos(angle)), display.Height / 2 + (int)(250 * Math.Sin(angle)));
                }
                if (leftOut(clock.Elapsed) is var next && next != now)
                {
                    now = next;
                    if (now) away = clock.Elapsed;
                    else back = clock.Elapsed;
                    sender.ShowSystemCursor(!now);
                }
                Thread.Sleep(5);
            }
        }
        var pictures = network.Pictures().ToList();
        if (record is not null) File.WriteAllBytes(record, [.. pictures.SelectMany(p => p.Frame.Data)]);
        // Left out, there is still what repeats the last picture. The first two seconds are starting up, and making the first picture clear.
        return (pictures.Where(p => p.At > TimeSpan.FromSeconds(2)).Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / 2.5, (After(away), After(back)));

        // What the screen had last is sent again every 500 ms while nothing changes, but every 100 ms right after a new one.
        double? After(TimeSpan? change)
        {
            if (change is not { } at) return null;
            Console.WriteLine($"  Pictures around {at.TotalMilliseconds:0} ms: "
                + string.Join(", ", pictures.Where(p => p.At > at - TimeSpan.FromSeconds(1) && p.At < at + TimeSpan.FromSeconds(1.2)).Select(p => $"{(p.At - at).TotalMilliseconds:0} ({p.Frame.Data.Length} B)")));
            var after = pictures.Where(p => p.At > at && p.At < at + TimeSpan.FromSeconds(1)).ToList();
            return after.Count >= 6 ? (after[0].At - at).TotalMilliseconds : null;
        }
    }

    private static (bool Good, string Text) Copies(string path)
    {
        var copier = new SystemCursorCopier();
        var clock = Stopwatch.StartNew();
        var current = copier.Current();
        var took = clock.Elapsed.TotalMilliseconds;
        var same = ReferenceEquals(current, copier.Current());
        var all = SystemCursor.Standard.OrderBy(c => c.Value).ToList();
        const int cell = 128;
        using var sheet = new Bitmap(cell * 8, cell * ((all.Count + 7) / 8), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        var missing = new List<CursorStyle>();
        for (var i = 0; i < all.Count; i++)
        {
            var (x, y) = (i % 8 * cell, i / 8 * cell);
            g.FillRectangle(Brushes.White, x, y, cell / 2, cell);
            g.FillRectangle(Brushes.Black, x + cell / 2, y, cell / 2, cell);
            if (SystemCursorCopier.Pixels(all[i].Key) is not { } copy || copy.Argb.All(p => p >> 24 == 0))
            {
                missing.Add(all[i].Value);
                continue;
            }
            var pixels = GCHandle.Alloc(copy.Argb, GCHandleType.Pinned);
            using var picture = new Bitmap(copy.Width, copy.Height, copy.Width * 4, PixelFormat.Format32bppArgb, pixels.AddrOfPinnedObject());
            // Each twice: its hot spot in the middle of the light side's, and of the dark side's half.
            foreach (var side in new[] { cell / 4, cell * 3 / 4 })
            {
                g.SetClip(new Rectangle(x + side - cell / 4, y, cell / 2, cell));
                g.DrawImage(picture, x + side - copy.HotX * 2, y + cell / 2 - copy.HotY * 2, copy.Width * 2, copy.Height * 2);
            }
            g.ResetClip();
            pixels.Free();
        }
        sheet.Save(path, ImageFormat.Png);
        return (current is not null && same && missing.Count == 0,
            $"copied in {took:0.0} ms{(current is null ? " (nothing)" : "")}{(same ? "" : ", another one each time")}, {all.Count} standard ones{(missing.Count == 0 ? "" : $", without {string.Join(", ", missing)}")}");
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
}
