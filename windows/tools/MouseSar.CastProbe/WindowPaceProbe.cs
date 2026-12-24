using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cast;

/// <summary>
/// How even a cast of a single window is while another one covers it, and what it costs: with something moving in it, with a
/// dialog open on top, with only the 独立光标 moving, and with nothing going on at all. The window is another program's,
/// so what it takes to draw it does not count.
/// </summary>
internal static class WindowPaceProbe
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(5);

    /// <summary>A picture in which only the clock went on is smaller than this; one in which the bar moved is larger.</summary>
    private const int SomethingNew = 400;

    public static bool Run()
    {
        using var program = new Process
        {
            StartInfo = new ProcessStartInfo(Environment.ProcessPath!, ["fixture"]) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true },
        };
        program.Start();
        try
        {
            var parts = program.StandardOutput.ReadLine()!.Split(' ').Select(int.Parse).ToArray();
            var (window, place) = ((uint)parts[0], new Rectangle(parts[1], parts[2], parts[3], parts[4]));
            var ok = true;
            foreach (var (name, state, cursor) in new[]
            {
                ("moving", "move", false), ("moving, 独立光标 drawn here", "move", true), ("moving, dialog open", "move dialog", false),
                ("still, 独立光标 drawn here", "still", true), ("still", "still", false),
            })
            {
                program.StandardInput.WriteLine(state);
                Thread.Sleep(700);
                ok &= Cast($"Window, {name}", window, place, 60, false, cursor);
            }
            program.StandardInput.WriteLine("move");
            ok &= Cast("Window, moving", window, place, 30, true, false);
            return ok;
        }
        finally
        {
            program.Kill();
        }
    }

    private static bool Cast(string name, uint window, Rectangle place, int fps, bool compatible, bool cursor)
    {
        var clock = Stopwatch.StartNew();
        var network = new PaceProbe.Network(clock);
        string? failure = null;
        IReadOnlyList<CursorVisual> Cursors()
        {
            if (!cursor) return [];
            var at = clock.Elapsed.TotalSeconds * 4;
            return [new CursorVisual(1, place.X + place.Width / 2 + 150 * Math.Cos(at), place.Y + place.Height / 2 + 150 * Math.Sin(at),
                CursorStyle.Arrow, 1, 0, 0, 0xFFFFFF, 0x4A9BFF, 80, "Probe", Window: window)];
        }

        Cost cost;
        string used;
        using (var sender = new VideoSender(network, new ScreenCastSource(Cursors), new WindowTarget(window, "", place.Width, place.Height), new CastSettings(0, 6000, fps), compatible))
        {
            sender.Report += (message, e) => { if (e is not null) Console.WriteLine($"{message}: {e}"); };
            sender.Failed += reason => failure = reason;
            sender.Start();
            Thread.Sleep(1000);
            cost = Cost.Start();
            for (var i = 0; i < (Length.TotalSeconds - 1) * 10 && failure is null; i++) Thread.Sleep(100);
            used = cost.SoFar();
        }
        var pictures = network.Pictures().Where(p => p.At > TimeSpan.FromSeconds(1)).ToList();
        var seconds = Length.TotalSeconds - 1;
        var fresh = pictures.Where(p => p.Frame.Data.Length > SomethingNew).ToList();
        var gaps = fresh.Zip(fresh.Skip(1), (a, b) => (b.At - a.At).TotalMilliseconds).Order().ToList();
        Console.WriteLine($"{name}, {fps} fps{(compatible ? ", compatible" : "")}: {pictures.Count / seconds:0.0} pictures/s, {fresh.Count / seconds:0.0} of them new"
            + (gaps.Count < 10 ? "" : $", between new ones {PaceProbe.Spread(gaps)} ms, {gaps.Count(g => g > 2500.0 / fps)} longer than 2.5 pictures")
            + $"; {pictures.Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / seconds:0} kbps; {used}{(failure is null ? "" : $"; failed: {failure}")}");
        return failure is null && pictures.Count > 0;
    }

    /// <summary>
    /// The other program: a window with a patterned bar that goes across it, and one in front that covers it. Told on its
    /// input what to do: "move" or "still", and "dialog" for one more window that belongs to the first.
    /// </summary>
    public static void RunFixture()
    {
        var ui = new Thread(() =>
        {
            var state = "";
            using var pattern = new Bitmap(160, 160);
            using (var g = Graphics.FromImage(pattern))
            {
                var random = new Random(5);
                for (var x = 0; x < 160; x += 8)
                    for (var y = 0; y < 160; y += 8)
                        using (var brush = new SolidBrush(Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)))) g.FillRectangle(brush, x, y, 8, 8);
            }
            var form = new Moving(pattern) { Text = "Window pace", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(60, 40, 900, 640), BackColor = Color.White };
            var dialog = new Form { Text = "Dialog", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(200, 330, 560, 320), BackColor = Color.Beige };
            var cover = new Form { Text = "Cover", FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, TopMost = true, BackColor = Color.SlateGray };
            form.Shown += (_, _) =>
            {
                cover.Show();
                Console.WriteLine($"{form.Handle} {form.Left} {form.Top} {form.Width} {form.Height}");
                new Thread(() =>
                {
                    while (Console.ReadLine() is { } line)
                    {
                        Volatile.Write(ref state, line);
                        form.Invoke(() =>
                        {
                            if (line.Contains("dialog")) { if (!dialog.Visible) dialog.Show(form); }
                            else dialog.Hide();
                        });
                    }
                }) { IsBackground = true }.Start();
                new Thread(() =>
                {
                    while (true)
                    {
                        DwmFlush();
                        if (Volatile.Read(ref state).Contains("move")) form.Invoke(form.Step);
                    }
                }) { IsBackground = true }.Start();
            };
            Application.Run(form);
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
    }

    private sealed class Moving : Form
    {
        private readonly Bitmap _pattern;
        private int _step;

        public Moving(Bitmap pattern)
        {
            _pattern = pattern;
            DoubleBuffered = true;
        }

        public void Step()
        {
            Invalidate(new Rectangle(Left(_step) - 10, 100, 180, 160));
            _step++;
            Invalidate(new Rectangle(Left(_step) - 10, 100, 180, 160));
            Update();
        }

        private new int Left(int step) => (int)(360 + 340 * Math.Sin(step / 40.0));

        protected override void OnPaint(PaintEventArgs e) => e.Graphics.DrawImageUnscaled(_pattern, Left(_step), 100);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
