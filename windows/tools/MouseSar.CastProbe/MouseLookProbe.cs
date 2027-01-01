using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Input;

/// <summary>
/// 鼠标换装: whether the real system cursor takes the look of a 独立光标, streaks and sways while the mouse moves, also where it
/// becomes another one on its way, dips for a click, goes away for a finger on the screen, and is what it was before in the
/// end; also when Windows loads its own cursors again meanwhile. Casts the screen while it does (cast-probe-mouse-look.h264),
/// and measures what it costs.
/// </summary>
internal static class MouseLookProbe
{
    public static bool Run(ICastSource source, DisplayInfo display, string record)
    {
        var originals = All();
        using var ground = new Ground(display);
        Move(ground.Left);
        Thread.Sleep(200);
        using var touch = new TouchInjector();
        var usually = Touched(touch, ground);
        var (cameUsually, _) = Back(touch, ground, originals);
        Move(ground.Left);
        Thread.Sleep(200);
        var objects = GetGuiResources(-1, 0) + GetGuiResources(-1, 1);

        var clock = Stopwatch.StartNew();
        var network = new PaceProbe.Network(clock);
        var look = new SystemCursorLook();
        var problems = new List<string>();
        string resting, moving, touched;
        TimeSpan? back;
        TimeSpan sways;
        using (var sender = new VideoSender(network, source, new DisplayTarget(display), new CastSettings(0, 12000, 60)))
        {
            sender.Start();
            Thread.Sleep(1200);
            var dressed = All();
            foreach (var style in originals.Keys.Where(s => Same(originals[s], dressed[s]))) problems.Add($"{style} did not change");
            var still = Arrow();

            var (strokes, upright) = (new List<Picture>(), 0);
            for (var i = 0; i < 6; i++)
            {
                var (from, to) = i % 2 == 0 ? (ground.Left, ground.Right) : (ground.Right, ground.Left);
                var stroke = Stroke(from, to, 220);
                upright += stroke[(stroke.Count / 4)..(stroke.Count * 3 / 4)].Zip(stroke[(stroke.Count / 4 - 1)..], (now, before) => now.Style != before.Style && Same(now, dressed[now.Style]) ? 1 : 0).Sum();
                strokes.AddRange(stroke);
                strokes.AddRange(Watch(150));
            }
            // It becomes the one of a text and the arrow again twelve times.
            if (upright > 2) problems.Add($"{upright} times upright in the middle of a stroke, when it became another one");
            var texts = strokes.Count(p => p.Style == CursorStyle.IBeam);
            if (texts == 0) problems.Add("it did not become the one of a text");
            var looks = Different(strokes);
            if (looks < 20) problems.Add($"only {looks} pictures while the mouse moves");
            sways = Settled();
            if (!Same(still, Arrow())) problems.Add("it does not come back to rest");

            mouse_event(0x0002 /* LEFTDOWN */, 0, 0, 0, 0);
            mouse_event(0x0004 /* LEFTUP */, 0, 0, 0, 0); // as quick as a tap on a phone
            var dips = Different(Watch(400));
            Settled();
            if (dips < 4) problems.Add($"only {dips} pictures for a click");
            if (!Same(still, Arrow())) problems.Add("it does not come back from a click");

            SystemParametersInfoW(0x57 /* SPI_SETCURSORS */, 0, 0, 0);
            var asked = clock.Elapsed;
            back = null;
            while (back is null && clock.Elapsed - asked < TimeSpan.FromSeconds(3))
            {
                Thread.Sleep(20);
                if (Same(still, Arrow())) back = clock.Elapsed - asked;
            }
            if (back is null) problems.Add("it does not come back when Windows loads its own cursors");

            // Windows puts it away for a finger on the screen, until the mouse moves again; then it loads its own.
            var (gone, stays) = Touched(touch, ground);
            touched = $"{gone?.TotalMilliseconds:0} ms after a finger comes down it is gone (without the look {usually.Gone?.TotalMilliseconds:0} ms)";
            if (gone is null != usually.Gone is null || stays != usually.Stays) problems.Add($"a finger on the screen: gone {gone is not null}, stays so {stays}; without the look {usually.Gone is not null}, {usually.Stays}");
            var (came, plain) = Back(touch, ground, originals);
            touched += $", back after {came} ms (without the look {cameUsually}), {string.Join(", ", plain.Select(t => $"{t.TotalMilliseconds:0}"))} ms of that as Windows has it";
            if (plain.Max().TotalMilliseconds > 60) problems.Add($"it looks as Windows has it for {plain.Max().TotalMilliseconds:0} ms after a touch");
            Settled();
            foreach (var (style, picture) in All().Where(p => !Same(p.Value, dressed[p.Key]))) problems.Add($"{style} has another look after a touch");
        }

        // What it costs, without the cast and without watching.
        Thread.Sleep(500);
        var cost = new Cost();
        Thread.Sleep(2000);
        resting = cost.SoFar();
        cost = new Cost();
        for (var i = 0; i < 2000 / 5; i++)
        {
            var angle = i * 0.06;
            Move(new Point(display.Width / 2 + (int)(200 * Math.Cos(angle)), display.Height / 2 + (int)(100 * Math.Sin(angle))));
            Thread.Sleep(5);
        }
        moving = cost.SoFar();
        var phone = new SystemCursorCopier { Look = look }.Current();
        if (phone is null) problems.Add("nothing for a phone that draws it itself");

        look.Dispose();
        Thread.Sleep(200);
        var after = All();
        foreach (var style in originals.Keys.Where(s => !Same(originals[s], after[s]))) problems.Add($"{style} is not what it was before");
        var left = (int)(GetGuiResources(-1, 0) + GetGuiResources(-1, 1)) - (int)objects;
        if (left > 20) problems.Add($"{left} objects left behind");
        File.WriteAllBytes(record, [.. network.Pictures().SelectMany(p => p.Frame.Data)]);

        Console.WriteLine($"The mouse in the look of a 独立光标: {(problems.Count == 0 ? "good" : string.Join("; ", problems))}; "
            + $"sways for {sways.TotalMilliseconds:0} ms after it stops; back after {back?.TotalMilliseconds:0} ms when Windows loads its own; {phone?.As(1).Packed.Length} bytes for a phone; {touched}");
        Console.WriteLine($"  at rest: {resting}");
        Console.WriteLine($"  moving: {moving}");
        return problems.Count == 0;
    }

    public static void Modes(DisplayInfo display)
    {
        using var ground = new Ground(display);
        using var touch = new TouchInjector();
        var originals = All();
        foreach (var again in new[] { 1, 2 })
            foreach (var mode in new[] { 0, 6, 3, 7, 8, 10 })
            {
                SystemCursorLook.Mode = mode;
                var look = mode is not (0 or 6) ? new SystemCursorLook() : null;
                using var sink = mode == 6 ? new Sink() : null;
                Thread.Sleep(700);
                var came = new List<string>();
                for (var i = 0; i < 9; i++)
                {
                    Move(ground.Left);
                    if (mode == 1)
                        foreach (var id in new[] { 32512, 32513, 32514, 32649, 32650, 32651 }) SetSystemCursor(CopyImage(LoadCursorW(0, id), 2, 96, 96, 0), id);
                    Thread.Sleep(150);
                    touch.Inject([new TouchPoint(0, TouchPhase.Down, ground.Right.X, ground.Right.Y)]);
                    Thread.Sleep(80);
                    touch.Inject([new TouchPoint(0, TouchPhase.Up, ground.Right.X, ground.Right.Y)]);
                    Thread.Sleep(300);
                    var clock = Stopwatch.StartNew();
                    mouse_event(1, -12, 0, 0, 0);
                    TimeSpan? shown = null, plain = null;
                    while (clock.ElapsedMilliseconds < 450)
                    {
                        Thread.Sleep(1);
                        if (!Showing()) continue;
                        shown ??= clock.Elapsed;
                        if (OnScreen() is var now && Same(now, originals[now.Style])) plain = clock.Elapsed;
                    }
                    came.Add($"{(shown is null ? "-" : $"{shown.Value.TotalMilliseconds:0}")}{(plain is null ? "" : $"(plain to {plain.Value.TotalMilliseconds:0})")}");
                }
                Console.WriteLine($"MODE {mode}: {string.Join(" ", came)}");
                look?.Dispose();
                SystemParametersInfoW(0x57, 0, 0, 0);
                Thread.Sleep(200);
            }
    }
    private sealed class Sink : NativeWindow, IDisposable
    {
        private readonly ApplicationContext _context = new();
        public Sink()
        {
            using var ready = new ManualResetEventSlim();
            new Thread(() =>
            {
                CreateHandle(new CreateParams { Parent = -3 });
                var d = new RID { page = 1, usage = 2, flags = 0x100, target = Handle };
                if (!RegisterRawInputDevices(ref d, 1, Marshal.SizeOf<RID>())) Console.WriteLine("no raw input");
                ready.Set();
                Application.Run(_context);
                d = d with { flags = 1, target = 0 };
                RegisterRawInputDevices(ref d, 1, Marshal.SizeOf<RID>());
                DestroyHandle();
            }) { IsBackground = true }.Start();
            ready.Wait();
        }
        public void Dispose() => _context.ExitThread();
    }
    [StructLayout(LayoutKind.Sequential)] private record struct RID { public ushort page, usage; public uint flags; public nint target; }
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(ref RID device, uint count, int size);
    [DllImport("user32.dll")] private static extern bool SetSystemCursor(nint cursor, int id);
    [DllImport("user32.dll")] private static extern nint CopyImage(nint image, uint type, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);

    private record struct Picture(CursorStyle Style, uint[] Argb, int Width, int Height, int HotX, int HotY);

    private static bool Same(Picture a, Picture b) =>
        (a.Width, a.Height, a.HotX, a.HotY) == (b.Width, b.Height, b.HotX, b.HotY) && a.Argb.AsSpan().SequenceEqual(b.Argb);

    private static int Different(IReadOnlyList<Picture> pictures) => pictures.Zip(pictures.Skip(1), (a, b) => Same(a, b) ? 0 : 1).Sum();

    /// <summary>A finger taps: how long until the mouse is out of sight, and whether it stays so.</summary>
    private static (TimeSpan? Gone, bool Stays) Touched(TouchInjector touch, Ground ground, int ms = 1500)
    {
        Move(ground.Left);
        Thread.Sleep(300);
        var clock = Stopwatch.StartNew();
        TimeSpan? gone = null;
        var (up, seenAgain) = (false, 0);
        touch.Inject([new TouchPoint(0, TouchPhase.Down, ground.Right.X, ground.Right.Y)]);
        while (clock.ElapsedMilliseconds < ms)
        {
            if (!up && clock.ElapsedMilliseconds >= 80)
            {
                up = true;
                touch.Inject([new TouchPoint(0, TouchPhase.Up, ground.Right.X, ground.Right.Y)]);
            }
            if (!Showing()) gone ??= clock.Elapsed;
            else if (gone is not null) seenAgain++;
            Thread.Sleep(2);
        }
        return (gone, gone is not null && seenAgain == 0);
    }

    /// <summary>
    /// After a touch the mouse moves again, by a nudge and other times by a stroke: when it is there, if it comes within
    /// half a second, and for how long it looks as Windows has it.
    /// </summary>
    private static (string Came, List<TimeSpan> Plain) Back(TouchInjector touch, Ground ground, Dictionary<CursorStyle, Picture> originals)
    {
        var (came, plain) = (new List<string>(), new List<TimeSpan>());
        for (var i = 0; i < 6; i++)
        {
            Touched(touch, ground, 300);
            var (comes, last, shown, its) = (Stopwatch.StartNew(), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
            mouse_event(1 /* MOVE */, -12, 0, 0, 0);
            for (; comes.ElapsedMilliseconds < 500; last = comes.Elapsed)
            {
                if (i >= 3) mouse_event(1, -3, 0, 0, 0);
                Thread.Sleep(4);
                if (!Showing()) continue;
                if (shown == TimeSpan.Zero) shown = comes.Elapsed;
                if (OnScreen() is var now && Same(now, originals[now.Style])) its += comes.Elapsed - last;
            }
            came.Add(shown == TimeSpan.Zero ? "-" : $"{shown.TotalMilliseconds:0}");
            plain.Add(its);
        }
        return (string.Join(" ", came), plain);
    }

    private static bool Showing()
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        return GetCursorInfo(ref info) && info.flags == 1;
    }

    /// <summary>Waits until the one on the screen stays the same: swaying, it also comes past upright. Returns when it did.</summary>
    private static TimeSpan Settled()
    {
        var clock = Stopwatch.StartNew();
        var (last, since) = (OnScreen(), TimeSpan.Zero);
        while (clock.Elapsed - since < TimeSpan.FromMilliseconds(400) && clock.Elapsed < TimeSpan.FromSeconds(4))
        {
            Thread.Sleep(20);
            if (OnScreen() is var now && !Same(last, now)) (last, since) = (now, clock.Elapsed);
        }
        return since;
    }

    private static Dictionary<CursorStyle, Picture> All() => SystemCursor.Standard.ToDictionary(c => c.Value, c => Of(c.Key, c.Value));

    private static Picture Arrow() => Of(SystemCursor.Standard.First(c => c.Value == CursorStyle.Arrow).Key, CursorStyle.Arrow);

    private static Picture OnScreen()
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        GetCursorInfo(ref info);
        return Of(info.hCursor, SystemCursor.Standard.GetValueOrDefault(info.hCursor, CursorStyle.Arrow));
    }

    private static Picture Of(nint cursor, CursorStyle style) =>
        SystemCursorCopier.Pixels(cursor) is var (argb, width, height, hotX, hotY) ? new(style, argb, width, height, hotX, hotY) : new(style, [], 0, 0, 0, 0);

    private static List<Picture> Stroke(Point from, Point to, int ms) => Watch(ms, t => Move(new Point(from.X + (int)((to.X - from.X) * t), from.Y + (int)((to.Y - from.Y) * t))));

    private static List<Picture> Watch(int ms, Action<double>? move = null)
    {
        var (clock, seen) = (Stopwatch.StartNew(), new List<Picture>());
        while (clock.ElapsedMilliseconds < ms)
        {
            // Eased, as a hand does it.
            move?.Invoke((1 - Math.Cos(Math.PI * Math.Min(1, clock.Elapsed.TotalMilliseconds / ms))) / 2);
            seen.Add(OnScreen());
            Thread.Sleep(4);
        }
        move?.Invoke(1);
        return seen;
    }

    /// <summary>As a mouse would: setting the position alone is none of its moves.</summary>
    private static void Move(Point to) => mouse_event(0x8001 /* ABSOLUTE | MOVE */,
        (to.X * 65536 + 32768) / GetSystemMetrics(0), (to.Y * 65536 + 32768) / GetSystemMetrics(1), 0, 0);

    /// <summary>A window that is half light and half dark, in front of everything, and shows the arrow, and in its middle the one of a text.</summary>
    private sealed class Ground : IDisposable
    {
        private Form? _form;

        public Ground(DisplayInfo display)
        {
            var (width, height) = (display.Width * 7 / 10, display.Height / 2);
            var bounds = new Rectangle((display.Width - width) / 2, (display.Height - height) / 2, width, height);
            Left = new Point(bounds.X + width / 5, bounds.Y + height / 2);
            Right = new Point(bounds.X + width * 4 / 5, bounds.Y + height / 2);
            using var shown = new ManualResetEventSlim();
            var ui = new Thread(() =>
            {
                _form = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = bounds, BackColor = Color.FromArgb(236, 239, 244),
                    ShowInTaskbar = false, TopMost = true,
                };
                _form.Controls.Add(new Panel { Dock = DockStyle.Right, Width = width / 2, BackColor = Color.FromArgb(32, 34, 40) });
                var text = new Panel { Bounds = new Rectangle(width * 2 / 5, 0, width / 5, height), BackColor = Color.White, Cursor = Cursors.IBeam };
                _form.Controls.Add(text);
                text.BringToFront();
                _form.Shown += (_, _) =>
                {
                    SetWindowPos(_form.Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* no size, no move, no activation */);
                    shown.Set();
                };
                Application.Run(_form);
            }) { IsBackground = true };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            shown.Wait();
        }

        public Point Left { get; }
        public Point Right { get; }

        public void Dispose() => _form!.Invoke(_form.Close);
    }

    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize, flags; public nint hCursor; public int x, y; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint kind);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint a, nint b, uint c);
}
