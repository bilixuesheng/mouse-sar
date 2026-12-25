using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;

/// <summary>
/// Whether a 独立光标 that its 手机端 draws itself stays out of the picture: moves one over a screen that does not change
/// otherwise, and compares how much there is to send with it in the picture and without. Without it nothing should be made
/// of the pictures Windows goes on giving; but when a small spot changes, that should be on its way at once.
/// </summary>
internal static class LeftOutProbe
{
    private static readonly TimeSpan BetweenChanges = TimeSpan.FromMilliseconds(1300);
    private const int Changes = 4;

    public static bool Run(ICastSource source, DisplayInfo display)
    {
        if (!CursorOverlay.CanLeaveOut())
        {
            Console.WriteLine("Cursor left out of the picture: this Windows cannot");
            return false;
        }
        return Run(source, display, compatible: false) & Run(source, display, compatible: true);
    }

    public static void Look(ICastSource source, DisplayInfo display)
    {
        Console.WriteLine($"SPOT processor {Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "")} x{Environment.ProcessorCount}");
        foreach (var compatible in new[] { false, true })
            Console.WriteLine($"SPOT sent after {string.Join(", ", Spot(source, display, compatible).Select(ms => $"{ms:0}"))} ms");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetWindow(nint w, uint c);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(nint w, out Rectangle r);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint w, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetClassNameW(nint w, System.Text.StringBuilder s, int n);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowTextW(nint w, System.Text.StringBuilder s, int n);
    private static string Over(nint form)
    {
        var all = new List<string>();
        for (var w = GetWindow(form, 3); w != 0; w = GetWindow(w, 3))
        {
            GetWindowRect(w, out var e);
            if (!IsWindowVisible(w) || e.X > 136 || e.Y > 136 || e.Width < 40 || e.Height < 40) continue;
            var (c, n) = (new System.Text.StringBuilder(99), new System.Text.StringBuilder(99));
            GetClassNameW(w, c, 99); GetWindowTextW(w, n, 99); GetWindowThreadProcessId(w, out var id);
            all.Add($"{(id == Environment.ProcessId ? "OURS" : Process.GetProcessById((int)id).ProcessName)}/{c}/{n}/{e.X},{e.Y}-{e.Width},{e.Height}/{GetWindowLongPtrW(w, -20):X}");
        }
        return $"form {GetWindowLongPtrW(form, -20):X} under [{string.Join(" | ", all)}]";
    }

    private static string OnScreen(Bitmap noise)
    {
        using var screen = new Bitmap(96, 96);
        using (var graphics = Graphics.FromImage(screen)) graphics.CopyFromScreen(40, 40, 0, 0, screen.Size);
        var same = 0;
        for (var y = 0; y < 96; y++)
            for (var x = 0; x < 96; x++) if (screen.GetPixel(x, y).ToArgb() == noise.GetPixel(x, y).ToArgb()) same++;
        return $"{same} of 9216 pixels on the screen";
    }

    private static bool Run(ICastSource source, DisplayInfo display, bool compatible)
    {
        var shown = Still(source, display, leftOut: false, compatible);
        var leftOut = Still(source, display, leftOut: true, compatible);
        var seen = Spot(source, display, compatible);
        Console.WriteLine($"A cursor moving on a still screen{(compatible ? ", compatible" : "")}: {shown.Kbps:0} kbps, {shown.Pictures:0} pictures/s, {shown.Used}");
        Console.WriteLine($"  left out of the picture: {leftOut.Kbps:0} kbps, {leftOut.Pictures:0} pictures/s, {leftOut.Used}");
        Console.WriteLine($"  a spot that changes meanwhile is sent after {string.Join(", ", seen.Select(ms => $"{ms:0}"))} ms");
        return leftOut.Kbps < shown.Kbps / 5 && leftOut.Pictures < 15 && seen.Count == Changes && seen.Max() < 200;
    }

    private static CursorOverlay Moving(DisplayInfo display, Stopwatch clock, bool leftOut) => new(() =>
    {
        var angle = clock.Elapsed.TotalSeconds * 3;
        return [new CursorVisual(1, display.Width / 2 + 250 * Math.Cos(angle), display.Height / 2 + 250 * Math.Sin(angle),
            CursorStyle.Arrow, 1, 0, 0, 0xFFFFFF, 0x1C94FF, 70, "手机", LeftOut: leftOut)];
    });

    private static (double Kbps, double Pictures, string Used) Still(ICastSource source, DisplayInfo display, bool leftOut, bool compatible)
    {
        var clock = Stopwatch.StartNew();
        using var overlay = Moving(display, clock, leftOut);
        var network = new PaceProbe.Network(clock);
        string used;
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, 6000, 30), compatible))
        {
            sender.Start();
            Thread.Sleep(2000); // starting up, and making the first picture clear
            var cost = new Cost();
            Thread.Sleep(2000);
            used = cost.SoFar();
        }
        var sent = network.Pictures().Where(p => p.At > TimeSpan.FromSeconds(2)).ToList();
        return (sent.Sum(p => (long)p.Frame.Data.Length) * 8 / 1000 / 2.0, sent.Count / 2.0, used);
    }

    /// <summary>How long after each change of a small spot on the screen the first picture came that had something to say, in milliseconds.</summary>
    private static List<double> Spot(ICastSource source, DisplayInfo display, bool compatible)
    {
        using var shown = new ManualResetEventSlim();
        var clock = Stopwatch.StartNew();
        var changed = new List<TimeSpan>();
        var seenOnScreen = new List<string>();
        Form? form = null;
        var ui = new Thread(() =>
        {
            var random = new Random(3);
            var noise = new Bitmap(96, 96);
            form = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 96, 96),
                TopMost = true, ShowInTaskbar = false, BackgroundImage = noise,
            };
            form.Shown += (_, _) => shown.Set();
            var timer = new System.Windows.Forms.Timer { Interval = (int)BetweenChanges.TotalMilliseconds };
            timer.Tick += (_, _) =>
            {
                for (var y = 0; y < noise.Height; y++)
                    for (var x = 0; x < noise.Width; x++) noise.SetPixel(x, y, Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)));
                if (changed.Count % 2 == 0) form.BringToFront();
                form.Refresh();
                lock (changed) changed.Add(clock.Elapsed);
                Thread.Sleep(200);
                seenOnScreen.Add($"\nSPOT {(changed.Count % 2 == 1 ? "brought up" : "left alone")}: {OnScreen(noise)}, {Over(form.Handle)}");
            };
            timer.Start();
            Application.Run(form);
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        if (!shown.Wait(TimeSpan.FromSeconds(10))) return [];
        using var overlay = Moving(display, clock, leftOut: true);
        var network = new PaceProbe.Network(clock);
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, 6000, 30), compatible))
        {
            sender.Start();
            Thread.Sleep((Changes + 2) * BetweenChanges);
        }
        form!.BeginInvoke(form.Close);
        ui.Join(TimeSpan.FromSeconds(5));
        var all = network.Pictures().ToList();
        foreach (var at in changed)
            Console.WriteLine($"SPOT change at {at.TotalMilliseconds:0}: before {all.LastOrDefault(p => p.At <= at).Frame?.Data.Length}; "
                + string.Join(" ", all.Where(p => p.At > at && p.At < at + BetweenChanges).Take(12).Select(p => $"+{(p.At - at).TotalMilliseconds:0}:{p.Frame.Data.Length}")));
        Console.WriteLine($"SPOT {string.Join("; ", seenOnScreen)}");
        var pictures = all.Where(p => p.Frame.Data.Length > 1500).ToList();
        // The first change is still in the noise of starting up.
        return [.. changed.Skip(1).Take(Changes).Select(at => pictures.FirstOrDefault(p => p.At > at).At - at).Where(after => after > TimeSpan.Zero).Select(after => after.TotalMilliseconds)];
    }
}
