using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Input;
using MouseSar.Platform.Transfer;
using MouseSar.Platform.Windowing;

namespace MouseSar.WindowProbe;

/// <summary>
/// 触屏输入 with an 独立光标 on a real Windows, from the phone's messages to what is on the PC's own screen: the real mouse
/// is back where it was after every touch, and the cursor the PC draws goes with the finger, also while the finger scrolls
/// a window that is controlled on its own. Saves pictures of the screen (touch-*.png).
/// </summary>
internal static class TouchProbe
{
    private const string Phone = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly Point Home = new(940, 40);
    private static int _failed;
    private static string _output = "";

    public static int Run(string output)
    {
        _output = output;
        var programs = new List<Process>();
        using var clipboard = new WindowsClipboard();
        using var port = new WindowPort(clipboard);
        using var touch = new TouchInjector();
        try
        {
            foreach (var name in new[] { "forms", "wpf" })
            {
                File.Delete(Fixtures.StatePath(name));
                programs.Add(Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["fixture", name]))!);
            }
            var page = StartPage(programs);
            var windows = new List<(string Name, uint Id)> { ("forms", Wait(port, "探针 WinForms")), ("wpf", Wait(port, "探针 WPF")) };
            if (page) windows.Add(("edge", Wait(port, "probe page")));
            Thread.Sleep(2000);

            Console.WriteLine("=== What Windows does with the real mouse, left alone");
            foreach (var (name, id) in windows)
            {
                Front(port, id);
                foreach (var (what, at, to, hold) in Touches(port, name, id)) Watch($"{name}, {what}", touch, at, to, hold);
            }

            using var cast = new CastManager(new ScreenCastSource(() => []));
            var session = new SessionCore(new Desktop(touch), new SessionOptions
            {
                PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(Phone, "我的手机", DateTimeOffset.UnixEpoch)]),
                ScreenCast = cast, Windows = port, CursorsCanBeLeftOut = CursorOverlay.CanLeaveOut(),
            });
            using var previews = new WindowPreviews();
            session.ControlledWindowsChanged += () => previews.Show(session.ControlledWindows);
            using var overlay = new CursorOverlay(() => previews.WithCursors(session.CursorFrame()));
            session.CursorsStirred += overlay.Wake;
            using var reports = new System.Threading.Timer(_ => session.ReportCursors(), null, 0, 33);
            var phone = session.Accept(Phone);
            phone.Receive(new Handshake(ProtocolCodec.CurrentVersion));
            phone.Receive(new SetCursorMode(CursorMode.Independent));
            var display = cast.GetDisplays()[0];
            phone.Receive(new StartCast(display.Info.Id, 720, 2000, 30));
            var screen = new WindowPlace(display.Left, display.Top, display.Info.Width, display.Info.Height, false);

            Console.WriteLine("=== 投屏 of the display, 触屏, 独立光标");
            foreach (var (name, id) in windows)
            {
                Front(port, id);
                foreach (var (what, at, to, hold) in Touches(port, name, id))
                {
                    SetCursorPos(Home.X, Home.Y);
                    var before = Happened(name, id);
                    Finger(phone, display.Info.Id, screen, at, to, hold, $"{name}-{what}");
                    Check($"{name}, {what}: does something", Until(() => Happened(name, id) != before), Happened(name, id));
                    Thread.Sleep(1200);
                    Check($"{name}, {what}: the real mouse is back, and showing", Mouse() is (var at2, 1) && at2 == Home, Mouse().ToString());
                    if (what == "held") PressEscape();
                }
            }

            Console.WriteLine("=== Another window that is always on top comes in front of the cursor");
            var other = (nint)windows[0].Id;
            var slowest = 0L;
            for (var i = 0; i < 10; i++)
            {
                SetWindowPos(other, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* no move, no size, no activation */);
                var covered = Stopwatch.StartNew();
                while (!IsCursorInFrontOf(other) && covered.ElapsedMilliseconds < 2000) Thread.Sleep(1);
                slowest = Math.Max(slowest, covered.ElapsedMilliseconds);
                Thread.Sleep(130);
            }
            SetWindowPos(other, -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, 0x13);
            Check($"the cursor is in front again within {slowest} ms", slowest < 200);

            Console.WriteLine("=== 单独控制窗口, 触屏");
            foreach (var inFront in new[] { false, true })
            {
                foreach (var (name, id) in windows)
                {
                    if (inFront) Front(port, id);
                    phone.Receive(new StartWindowCast(id, 720, 2000, 30));
                    phone.Receive(new SetWindowInFront(inFront));
                    Thread.Sleep(500);
                    var (what, at, to, hold) = Touches(port, name, id).Single(t => t.What == "scroll");
                    SetCursorPos(Home.X, Home.Y);
                    var before = Happened(name, id);
                    var way = inFront ? "in front" : "in the background";
                    Finger(phone, 0, port.Locate(id)!, at, to, hold, $"window-{(inFront ? "front" : "back")}-{name}");
                    if (name != "edge" || inFront) Check($"{name}, {way}: scrolls", Until(() => Happened(name, id) != before), Happened(name, id));
                    Thread.Sleep(1200);
                    Check($"{name}, {way}: the real mouse is where it was", Mouse().At == Home, Mouse().ToString());
                }
            }
            phone.Close();
        }
        finally
        {
            foreach (var program in programs)
            {
                try { program.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
        Console.WriteLine(_failed == 0 ? "All good" : $"{_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static IEnumerable<(string What, Point At, Point To, int Hold)> Touches(WindowPort port, string name, uint id)
    {
        Point button, list;
        if (name == "edge")
        {
            var place = port.Locate(id)!;
            button = new(place.Left + place.Width / 3, place.Top + place.Height / 3);
            list = new(place.Left + place.Width / 2, place.Top + place.Height * 65 / 100);
        }
        else (button, list) = (At(name, "button"), At(name, "list"));
        yield return ("tap", button, button, 60);
        // Long enough for a whole notch of the wheel, which is the least that Windows' own lists take.
        yield return name == "edge" ? ("scroll", list, new Point(list.X + 30, list.Y - 70), 60) : ("scroll", new Point(list.X, list.Y + 70), new Point(list.X + 30, list.Y - 70), 60);
        yield return ("tap that slips", button, new Point(button.X + 3, button.Y + 2), 60);
        if (name == "forms") yield return ("held", At(name, "textBox"), At(name, "textBox"), 1200);
    }

    /// <summary>One finger, by itself: where the real mouse goes, and when.</summary>
    private static void Watch(string what, TouchInjector touch, Point at, Point to, int hold)
    {
        SetCursorPos(Home.X, Home.Y);
        Thread.Sleep(300);
        var clock = Stopwatch.StartNew();
        var last = Mouse().ToString();
        var seen = new List<string> { last };
        void Look(string? now = null)
        {
            var mouse = Mouse().ToString();
            if (now is not null) seen.Add($"[{now} {clock.ElapsedMilliseconds} ms]");
            else if (mouse != last) seen.Add($"{clock.ElapsedMilliseconds} ms: {last = mouse}");
        }
        void Rest(int ms) { for (var end = clock.ElapsedMilliseconds + ms; clock.ElapsedMilliseconds < end; Thread.Sleep(5)) Look(); }
        touch.Inject([new TouchPoint(0, TouchPhase.Down, at.X, at.Y)]);
        Look("down");
        Rest(hold);
        for (var i = 1; i <= 10 && to != at; i++)
        {
            touch.Inject([new TouchPoint(0, TouchPhase.Move, at.X + (to.X - at.X) * i / 10, at.Y + (to.Y - at.Y) * i / 10)]);
            Rest(16);
        }
        touch.Inject([new TouchPoint(0, TouchPhase.Up, to.X, to.Y)]);
        Look("up");
        Rest(1200);
        SetCursorPos(Home.X, Home.Y);
        Look("set back");
        Rest(100);
        mouse_event(1 /* MOVE */, 0, 0, 0, 0);
        Look("moved by nothing");
        Rest(100);
        mouse_event(1, 1, 0, 0, 0);
        mouse_event(1, -1, 0, 0, 0);
        Look("moved there and back");
        Rest(100);
        Console.WriteLine($"{what}: finger {at} to {to}: {string.Join(" ", seen)}");
        if (hold > 1000) PressEscape();
        Thread.Sleep(300);
    }

    /// <summary>One finger from the phone, resting for a while before it goes up, with a look at the cursor on this screen.</summary>
    private static void Finger(DeviceConnection phone, int display, WindowPlace area, Point at, Point to, int hold, string name)
    {
        void Send(TouchPhase phase, double x, double y) => phone.Receive(new TouchFrame(display, [new TouchContact(0, phase,
            (int)Math.Round((x - area.Left) / (area.Width - 1) * 65535), (int)Math.Round((y - area.Top) / (area.Height - 1) * 65535))]));
        Send(TouchPhase.Down, at.X, at.Y);
        if (Math.Abs(to.X - at.X) < 10)
        {
            Thread.Sleep(hold); // the phone says nothing while a finger holds still
            Send(TouchPhase.Up, to.X, to.Y);
            return;
        }
        // Moving at once, as a finger does; then it rests, so that the cursor is upright and without a streak.
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(16);
            Send(TouchPhase.Move, at.X + (to.X - at.X) * i / 20.0, at.Y + (to.Y - at.Y) * i / 20.0);
        }
        Thread.Sleep(1500);
        var (first, cursors) = (Nearest(to), Cursors());
        Shoot($"touch-{name}.png", at, to);
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(16);
            Send(TouchPhase.Move, to.X + (at.X - to.X) * i / 20.0, to.Y + (at.Y - to.Y) * i / 20.0);
        }
        Thread.Sleep(1500);
        var second = Nearest(at);
        // The window of a cursor starts a fixed way up and left of its tip.
        var (moved, wanted) = (new Size(second.X - first.X, second.Y - first.Y), new Size(at.X - to.X, at.Y - to.Y));
        Check($"{name}: the cursor on this screen goes with the finger", Math.Abs(moved.Width - wanted.Width) <= 2 && Math.Abs(moved.Height - wanted.Height) <= 2,
            $"moved {moved}, the finger {wanted}; windows {string.Join(" ", cursors)}");
        for (var i = 1; i <= 10; i++)
        {
            Thread.Sleep(16);
            Send(TouchPhase.Move, at.X + (to.X - at.X) * i / 10.0, at.Y + (to.Y - at.Y) * i / 10.0);
        }
        Send(TouchPhase.Up, to.X, to.Y);

        static Point Nearest(Point tip) => Cursors().Where(r => r.Contains(tip)).Select(r => r.Location).FirstOrDefault(new Point(-9999, -9999));
    }

    private static List<Rectangle> Cursors()
    {
        var found = new List<Rectangle>();
        for (var w = FindWindowExW(0, 0, "MouseSarCursor", null); w != 0; w = FindWindowExW(0, w, "MouseSarCursor", null))
            if (GetWindowRect(w, out var r)) found.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
        return found;
    }

    private static bool IsCursorInFrontOf(nint window)
    {
        for (var w = FindWindowExW(0, 0, "MouseSarCursor", null); w != 0; w = FindWindowExW(0, w, "MouseSarCursor", null))
        {
            if (!IsWindowVisible(w)) continue;
            for (var behind = w; behind != 0; behind = GetWindow(behind, 2 /* GW_HWNDNEXT */))
                if (behind == window) return true;
        }
        return false;
    }

    /// <summary>The screen, with a cross where the finger landed and a ring where it is.</summary>
    private static void Shoot(string file, Point from, Point finger)
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var shot = new Bitmap(screen.Width, screen.Height);
        using (var g = Graphics.FromImage(shot))
        {
            g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
            using var pen = new Pen(Color.Red, 2);
            g.DrawLine(pen, from.X - 8, from.Y, from.X + 8, from.Y);
            g.DrawLine(pen, from.X, from.Y - 8, from.X, from.Y + 8);
            g.DrawEllipse(pen, finger.X - 22, finger.Y - 22, 44, 44);
        }
        shot.Save(Path.Combine(_output, file));
    }

    private static string Happened(string name, uint id)
    {
        if (name == "edge")
        {
            var text = new char[1024];
            var title = new string(text, 0, GetWindowTextW((nint)id, text, text.Length));
            return string.Join(" ", title.Split(' ').Where(p => p.StartsWith("clicks=") || p.StartsWith("top=")));
        }
        var state = Fixtures.State(name);
        return $"clicks={state["clicks"]} top={state["top"]} picked={state["picked"]} menu={FindWindowExW(0, 0, "#32768", null) != 0}";
    }

    private static bool StartPage(List<Process> programs)
    {
        var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(edge)) return false;
        var html = Path.Combine(Path.GetTempPath(), "mousesar-probe.html");
        File.WriteAllText(html, Fixtures.Page);
        programs.Add(Process.Start(new ProcessStartInfo(edge,
            [$"--app={new Uri(html)}", $"--user-data-dir={Directory.CreateTempSubdirectory("mousesar-touch").FullName}", "--no-first-run", "--window-position=120,120", "--window-size=560,440"]))!);
        return true;
    }

    private static uint Wait(WindowPort port, string title)
    {
        for (var i = 0; i < 300; i++)
        {
            if (port.GetWindows().FirstOrDefault(w => w.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase)) is { } found) return found.Id;
            Thread.Sleep(200);
        }
        throw new InvalidOperationException($"No window \"{title}\"");
    }

    private static void Front(WindowPort port, uint id)
    {
        port.BringToFront(id);
        Thread.Sleep(500);
    }

    private static Point At(string name, string control)
    {
        var parts = Fixtures.State(name)[control].Split(',');
        return new Point(int.Parse(parts[0]), int.Parse(parts[1]));
    }

    private static bool Until(Func<bool> done)
    {
        for (var i = 0; i < 60; i++)
        {
            if (done()) return true;
            Thread.Sleep(50);
        }
        return false;
    }

    private static void Check(string what, bool good, string? detail = null)
    {
        if (!good) _failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || detail is null ? "" : $": {detail}")}");
    }

    private static void PressEscape()
    {
        keybd_event(0x1B, 0, 0, 0);
        keybd_event(0x1B, 0, 2 /* up */, 0);
        Thread.Sleep(300);
    }

    /// <summary>Where the real mouse is, and whether Windows shows it (1), hides it (0) or keeps it back because of a touch (2).</summary>
    private static (Point At, uint Shown) Mouse()
    {
        var info = new CursorInfo { Size = (uint)Marshal.SizeOf<CursorInfo>() };
        GetCursorInfo(ref info);
        return (new Point(info.X, info.Y), info.Flags);
    }

    /// <summary>The real touch input and the real mouse, as in the app; nothing else happens here.</summary>
    private sealed class Desktop(TouchInjector touch) : IDesktopPort
    {
        public void InjectTouch(IReadOnlyList<TouchPoint> points) => touch.Inject(points);
        public (int X, int Y) GetCursorPosition() => SystemCursor.Position();
        public void SetCursorPosition(int x, int y) => SystemCursor.MoveTo(x, y);
        public void ShowSystemCursor(bool visible) => SystemCursor.Show(visible);
        public (int Left, int Top, int Width, int Height) VirtualScreen() => SystemCursor.VirtualScreen();
        public CursorStyle GetSystemCursorStyle() => SystemCursor.CurrentStyle();
        public SystemCursorPicture? GetSystemCursorPicture() => null;
        public CursorStyle InferCursorStyle(int x, int y) => CursorStyle.Arrow;
        public void MoveCursorBy(int dx, int dy) => mouse_event(1 /* MOVE */, dx, dy, 0, 0);
        public void PressButton(MouseButton button) { }
        public void ReleaseButton(MouseButton button) { }
        public void TypeText(string text) { }
        public void PressKey(int key) { }
        public void ReleaseKey(int key) { }
        public void ShowPopup(string deviceName, PopupMessage popup) { }
        public void ScrollWheel(int dx, int dy) { }
        public void CtrlScrollWheel(int delta) { }
        public void AskToPair(string deviceName, Action<bool> decide) => decide(false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public uint Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out MenuRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, [Out] char[] text, int size);
}
