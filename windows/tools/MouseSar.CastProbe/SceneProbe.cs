using System.Drawing;
using System.Windows.Forms;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;

/// <summary>
/// What happens when the whole screen changes at once, as when another window opens: how big the pictures get, and how
/// long the slowest one would take to reach the phone over a network only a little faster than the bitrate.
/// </summary>
internal static class SceneProbe
{
    private const int Kbps = 6000;
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(6);

    public static bool Run(ICastSource source, DisplayInfo display)
    {
        using var shown = new ManualResetEventSlim();
        Form? form = null;
        var ui = new Thread(() =>
        {
            form = Pages();
            form.Shown += (_, _) => shown.Set();
            Application.Run(form);
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        if (!shown.Wait(TimeSpan.FromSeconds(10))) return false;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var network = new PaceProbe.Network(clock);
        string? failure = null;
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, Kbps, 60)))
        {
            sender.Report += (message, e) => Console.WriteLine(e is null ? message : $"{message}: {e}");
            sender.Failed += reason => failure = reason;
            sender.Start();
            for (var i = 0; i < Length.TotalSeconds * 10 && failure is null; i++) Thread.Sleep(100);
        }
        form!.BeginInvoke(form.Close);
        ui.Join(TimeSpan.FromSeconds(5));

        var pictures = network.Pictures().ToList();
        if (failure is not null || pictures.Count < 10)
        {
            Console.WriteLine($"Whole screen changing: {pictures.Count} pictures, {failure ?? "too few"}");
            return false;
        }
        var free = TimeSpan.Zero;
        var waits = new List<double>();
        foreach (var (at, frame) in pictures)
        {
            free = (free > at ? free : at) + TimeSpan.FromMilliseconds(frame.Data.Length * 8 / (Kbps * 1.25));
            waits.Add((free - at).TotalMilliseconds);
        }
        // The first picture is a keyframe with nothing before it to wait for.
        var sizes = pictures.Skip(1).Select(p => p.Frame.Data.Length).Order().ToList();
        var later = waits.Skip(1).Order().ToList();
        Console.WriteLine($"Whole screen changing twice a second, {Kbps} kbps: {pictures.Count} pictures, first {pictures[0].Frame.Data.Length / 1024} KB, "
            + $"then median {sizes[sizes.Count / 2] / 1024.0:0.0} KB, largest {sizes[^1] / 1024.0:0.0} KB ({sizes[^1] * 8.0 / Kbps:0} ms of the bitrate); "
            + $"on a network of {Kbps * 1.25 / 1000:0.#} Mbps they arrive after {later[later.Count / 2]:0} ms (95% {later[later.Count * 95 / 100]:0}, worst {later[^1]:0}); "
            + $"{pictures.Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / Length.TotalSeconds:0} kbps");
        return true;
    }

    /// <summary>Fills the screen with one page of small text after another.</summary>
    private static Form Pages()
    {
        var bounds = Screen.PrimaryScreen!.Bounds;
        var random = new Random(3);
        var pages = Enumerable.Range(0, 4).Select(n =>
        {
            var page = new Bitmap(bounds.Width, bounds.Height);
            using var g = Graphics.FromImage(page);
            using var font = new Font("Segoe UI", 11);
            g.Clear(n % 2 == 0 ? Color.White : Color.FromArgb(30, 30, 34));
            for (var y = 0; y < bounds.Height; y += 20)
                g.DrawString(string.Concat(Enumerable.Range(0, 260).Select(_ => (char)random.Next(33, 122))), font, n % 2 == 0 ? Brushes.Black : Brushes.Gainsboro, 0, y);
            return page;
        }).ToList();
        var form = new Form { FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, TopMost = true, BackgroundImage = pages[0] };
        var turn = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 500, Enabled = true };
        timer.Tick += (_, _) => form.BackgroundImage = pages[++turn % pages.Count];
        return form;
    }
}
