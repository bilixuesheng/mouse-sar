using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Transfer;
using MouseSar.Platform.Windowing;
using MouseSar.WindowProbe;

// Usage: MouseSar.WindowProbe [touch] <out folder>; with "touch": see TouchProbe.
// 单独控制窗口 on a real Windows: controls a Windows Forms, a WPF, a file and three browser windows while another window covers them
// all and has the keyboard, and checks that the real mouse and the window in front stay as they are. Saves the 投屏 of a
// covered window (window-cast.h264) and a picture of the screen with its preview (window-preview.png). Also that they stay
// behind when nobody is at the PC, and Windows would let them come to the front. Then the same for windows
// on another virtual desktop (…-desktop).
// Exit code 0 when all of it works.
System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
if (args is ["fixture", var kind])
{
    var ui = new Thread(kind switch { "wpf" => Fixtures.RunWpf, "cover" => Fixtures.RunCover, _ => Fixtures.RunForms });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    return 0;
}

if (args is ["touch", var pictures]) return TouchProbe.Run(Directory.CreateDirectory(pictures).FullName);

var output = Directory.CreateDirectory(args.Length > 0 ? args[0] : ".").FullName;
var failed = 0;
var programs = new List<Process>();
using var clipboard = new WindowsClipboard();
using var port = new WindowPort(clipboard);
nint front = 0;
var ignored = new HashSet<uint>();
port.InputIgnored += w => { lock (ignored) ignored.Add(w); };
try
{
    foreach (var name in new[] { "forms", "wpf" })
    {
        File.Delete(Fixtures.StatePath(name));
        programs.Add(Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["fixture", name]))!);
    }
    var browsers = StartBrowsers();
    Process.Start("explorer.exe", Environment.SystemDirectory);
    var forms = WaitFor("探针 WinForms");
    var wpf = WaitFor("探针 WPF");
    var pages = browsers.Select(name => (Name: name, Window: WaitForPage(name))).ToList();
    var folder = WaitFor(Path.GetFileName(Environment.SystemDirectory));
    Thread.Sleep(2000);
    Console.WriteLine("Windows: " + string.Join(" | ", port.GetWindows().Select(w => $"{w.Title} [{w.Program}] {w.Width}x{w.Height}")));

    programs.Add(Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["fixture", "cover"]))!);
    var cover = WaitFor("正在用的程序");
    port.BringToFront(cover.Id);
    Thread.Sleep(1000);
    SetCursorPos(700, 500);
    front = GetForegroundWindow();
    Check("the covering window is in front", front == (nint)cover.Id);
    if (args.Length > 1)
    {
        front = ShowOwnCover();
        Thread.Sleep(1000);
        TryAlone([("forms", forms.Id), ("wpf", wpf.Id), .. pages.Select(p => (p.Name, p.Window.Id))], cover.Id);
        Console.WriteLine($"ALONE {failed} failed");
        return failed;
    }
    // Windows lets programs come to the front by themselves once nobody has used the PC for some minutes: someone does.
    using var typist = new System.Threading.Timer(_ => PressRealKey(0xE8), null, 0, 200);

    Try("forms", forms.Id);
    TryFormsOnly(forms.Id);
    Try("wpf", wpf.Id);
    TryFolder(folder.Id);
    foreach (var (name, page) in pages)
    {
        using var cast = Casting(page.Id);
        TryPage(name, page.Id);
    }

    Check("the real mouse has not moved", GetCursorPos(out var at) && at == new Point(700, 500));

    // The same while Mouse SAR's own window is the one in front.
    front = ShowOwnCover();
    Thread.Sleep(1000);
    Check("the own window is in front", GetForegroundWindow() == front);
    Console.WriteLine("--- behind the own window");
    Click(wpf.Id, "wpf", "check");
    Check("wpf: a click unticks the box", Is("wpf", "checked", "False"));
    Click(forms.Id, "forms", "textBox");
    port.TypeText(forms.Id, "w");
    Check("forms: text is typed", Until(() => Fixtures.State("forms")["text"].Contains('w')));
    foreach (var (name, page) in pages)
    {
        using var cast = Casting(page.Id);
        ClickPage(page.Id, 0.25);
        Check($"{name}: a click presses a button", Until(() => Title(page.Id).Contains("clicks=2")), Title(page.Id));
        ScrollPage(name, page.Id);
    }
    Cast(forms.Id, "");
    foreach (var (name, page) in pages) CastPage(name, page.Id);
    Preview(forms.Id);

    typist.Change(Timeout.Infinite, Timeout.Infinite);
    TryAlone([("forms", forms.Id), ("wpf", wpf.Id), .. pages.Select(p => (p.Name, p.Window.Id))], cover.Id);
    front = 0;
    port.BringToFront(forms.Id);
    Thread.Sleep(500);
    Check("can be brought to the front", GetForegroundWindow() == (nint)forms.Id);

    Console.WriteLine("--- on another virtual desktop");
    PressRealKeys(0x5B /* Win */, 0x11 /* Ctrl */, (byte)'D'); // makes a new one and goes there
    Check("a new desktop hides all of them", Until(() => new[] { forms, wpf, folder }.Concat(pages.Select(p => p.Window)).All(w => IsHidden(w.Id))));
    var listed = port.GetWindows();
    foreach (var window in new[] { forms, wpf, folder }.Concat(pages.Select(p => p.Window)))
        Check($"is on the list: {window.Title}", listed.Any(w => w.Id == window.Id && w.Width == window.Width && w.Height == window.Height));
    Console.WriteLine("Windows: " + string.Join(" | ", listed.Select(w => $"{w.Title} [{w.Program}] {w.Width}x{w.Height}")));
    var clicks = int.Parse(Fixtures.State("forms")["clicks"]);
    Click(forms.Id, "forms", "button");
    Check("forms: a click presses a button", Is("forms", "clicks", $"{clicks + 1}"));
    Click(forms.Id, "forms", "ask");
    Check("forms: a dialog opens", Until(() => Fixtures.State("forms")["dialogButton"] != ""));
    Click(forms.Id, "forms", "dialogButton");
    Check("forms: and its button closes it", Is("forms", "dialogs", "2"));
    Click(wpf.Id, "wpf", "check");
    Check("wpf: a click ticks the box", Is("wpf", "checked", "True"));
    foreach (var (name, page) in pages)
    {
        using var cast = Casting(page.Id);
        ClickPage(page.Id, 0.25);
        Check($"{name}: a click presses a button", Until(() => Title(page.Id).Contains("clicks=3")), Title(page.Id));
        ScrollPage(name, page.Id);
    }
    Cast(forms.Id, "-desktop");
    foreach (var (name, page) in pages) CastPage(name, page.Id, "-desktop");
    Preview(forms.Id, "-desktop");
    Check("all that did not change the desktop", IsHidden(forms.Id));
    port.BringToFront(forms.Id);
    Check("bringing one to the front goes to its desktop", Until(() => !IsHidden(forms.Id) && GetForegroundWindow() == (nint)forms.Id));
}
finally
{
    foreach (var program in programs)
    {
        try { program.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }
}
Console.WriteLine(failed == 0 ? "All good" : $"{failed} failed");
return failed == 0 ? 0 : 1;

void Try(string name, uint window)
{
    Console.WriteLine($"--- {name}");
    Click(window, name, "button");
    Check($"{name}: a click presses a button once", Is(name, "clicks", "1"));
    Click(window, name, "check");
    Check($"{name}: a click ticks a box", Is(name, "checked", "True"));
    Click(window, name, "textBox");
    port.TypeText(window, "你好 abc");
    Check($"{name}: text is typed", Is(name, "text", "你好 abc"));
    port.PressKey(window, 0x11);
    port.PressKey(window, 'A');
    port.ReleaseKey(window, 'A');
    port.ReleaseKey(window, 0x11);
    port.PressKey(window, 'Q');
    port.ReleaseKey(window, 'Q');
    Check($"{name}: Ctrl+A and a key replace it", Is(name, "text", "q"));
    var (x, y) = At(name, "list");
    port.ScrollWheel(window, 0, -120, x, y);
    port.ScrollWheel(window, 0, -120, x, y);
    Check($"{name}: the wheel scrolls", Until(() => Fixtures.State(name)["top"] is not ("0" or "-1")));
    Click(window, name, "list");
    Check($"{name}: a click picks an entry", Until(() => Fixtures.State(name)["picked"] != "-1"));
}

// Nobody has used the real mouse or keyboard for a while: then Windows no longer keeps programs from coming to the front.
// Nor does it on a PC where that is switched off.
void TryAlone(List<(string Name, uint Id)> windows, uint cover)
{
    Console.WriteLine("--- nobody at the PC");
    SystemParametersInfoW(0x2000 /* SPI_GETFOREGROUNDLOCKTIMEOUT */, 0, out var usual, 0);
    var own = (uint)front; // this program's own window: only the one in front may change what Windows allows
    foreach (var refusesFor in new uint[] { 0 })
    {
        front = 0;
        port.BringToFront(own);
        Check($"Windows refuses for {refusesFor} ms", SystemParametersInfoSetW(0x2001 /* SPI_SETFOREGROUNDLOCKTIMEOUT */, 0, (nint)refusesFor, 0));
        foreach (var (name, id) in windows)
        {
            using var cast = name is "forms" or "wpf" ? null : Casting(id);
            SetWindowPos((nint)id, 1 /* HWND_BOTTOM */, 0, 0, 0, 0, 0x13 /* no size, no move, no activation */);
            front = 0;
            port.BringToFront(cover);
            Thread.Sleep(300);
            front = (nint)cover;
            var above = Above(id);
            var clicks = name is "forms" or "wpf" ? 0 : PageValue(id, "clicks");
            Console.WriteLine($"ORDER {name} before: {Order()}");
            // Browsers only try at the second click: the first already has them believe that they are active.
            for (var i = 0; i < 2; i++)
            {
                if (i == 0) PressRealKey(0xE8);
                else Thread.Sleep((int)refusesFor + 500);
                if (name is "forms" or "wpf") Click(id, name, "textBox");
                else ClickPage(id, 0.25);
            }
            var (inFront, clock) = (0, Stopwatch.StartNew());
            var orders = "";
            while (clock.ElapsedMilliseconds < 1200)
            {
                if (GetForegroundWindow() != front) inFront++;
                if (Order() is var o && !orders.EndsWith(o)) orders += $"\nORDER {name} +{clock.ElapsedMilliseconds} fg {GetForegroundWindow():X}: {o}";
                Thread.Sleep(1);
            }
            Console.WriteLine(orders);
            Check($"{name}: stays behind: seen in front {inFront} times, {above} windows above it before and {Above(id)} after",
                (refusesFor == 0 || inFront == 0) && Above(id) >= above);
            if (name is not ("forms" or "wpf")) Check($"{name}: and the click presses the button", Until(() => PageValue(id, "clicks") == clicks + 2), Title(id));
        }
    }
    front = 0;
    port.BringToFront(own);
    SystemParametersInfoSetW(0x2001, 0, (nint)usual, 0);
}

static string Order()
{
    var all = new List<string>();
    for (var w = GetWindow(GetForegroundWindow(), 0); w != 0; w = GetWindow(w, 2))
    {
        if (!IsWindowVisible(w)) continue;
        var text = new char[200];
        var title = new string(text, 0, GetWindowTextW(w, text, 200));
        GetWindowThreadProcessId(w, out var process);
        var name = new char[200];
        var kind = new string(name, 0, GetClassNameW(w, name, 200));
        all.Add($"{w:X}/{process}/{kind[..Math.Min(18, kind.Length)]}/{title[..Math.Min(8, title.Length)]}{((GetWindowLongPtrW(w, -20) & 8) != 0 ? "^" : "")}");
    }
    return string.Join(" > ", all);
}

// How many visible windows are in front of this one.
static int Above(uint id)
{
    var above = 0;
    for (var w = GetWindow((nint)id, 3 /* GW_HWNDPREV */); w != 0; w = GetWindow(w, 3))
        if (IsWindowVisible(w)) above++;
    return above;
}

void TryFormsOnly(uint window)
{
    Click(window, "forms", "textBox");
    foreach (var key in new[] { 0x78 /* F9 */, 0x11, 'A' }) port.PressKey(window, key);
    foreach (var key in new[] { 'A', 0x11 }) port.ReleaseKey(window, key);
    port.TypeText(window, "z");
    Check("forms: Ctrl counts for the A even when the program stops for a while first", Is("forms", "text", "z"));
    var (x, y) = At("forms", "textBox");
    x = int.Parse(Fixtures.State("forms")["textLeft"]) + 8; // on the one letter in it
    for (var i = 0; i < 2; i++)
    {
        port.Press(window, MouseButton.Left, x, y);
        port.Release(window, MouseButton.Left, x, y);
    }
    Check("forms: a double click selects a word", Is("forms", "selected", "1"));
    (x, y) = At("forms", "panel");
    port.Press(window, MouseButton.Left, x, y);
    for (var i = 1; i <= 5; i++)
    {
        port.MoveTo(window, x + i * 5, y);
        port.Flush();
    }
    port.Release(window, MouseButton.Left, x + 25, y);
    Check("forms: dragging", Until(() => int.Parse(Fixtures.State("forms")["drags"]) >= 3));

    // The text box's own menu, a real Windows menu: right click, then "Select all".
    Click(window, "forms", "textBox");
    port.PressKey(window, 0x27); // to the end: nothing selected
    port.ReleaseKey(window, 0x27);
    var (tx, ty) = At("forms", "textBox");
    port.Press(window, MouseButton.Right, tx, ty);
    port.Release(window, MouseButton.Right, tx, ty);
    port.Flush();
    Check("forms: a right click opens the menu", Until(() => FindWindowW("#32768", null) != 0));
    if (SelectAllItem() is { } item)
    {
        port.Press(window, MouseButton.Left, item.X, item.Y);
        port.Release(window, MouseButton.Left, item.X, item.Y);
        port.Flush();
        Check("forms: a click in the menu does what it says", Until(() => Fixtures.State("forms")["selected"] == "1"));
    }
    else
    {
        Check("forms: the menu has \"Select all\"", false);
    }

    Click(window, "forms", "ask");
    Check("forms: a dialog opens", Until(() => Fixtures.State("forms")["dialogButton"] != ""));
    Click(window, "forms", "dialogButton");
    Check("forms: and its button closes it", Is("forms", "dialogs", "1"));
}

void TryPage(string name, uint window)
{
    Console.WriteLine($"--- {name}");
    ClickPage(window, 0.25);
    Check($"{name}: a click presses a button", Until(() => Title(window).Contains("clicks=1")), Title(window));
    ClickPage(window, 0.86);
    port.TypeText(window, "你好 abc");
    Check($"{name}: text is typed", Until(() => Title(window).Contains("text=你好 abc end")), Title(window));
    // Many times: a browser that is drawing comes to its keys late, and must still find Ctrl held for the right ones.
    var wrong = new List<string>();
    var clock = Stopwatch.StartNew();
    for (var letter = 'A'; letter <= 'T'; letter++)
    {
        port.PressKey(window, 0x11);
        port.PressKey(window, 'A');
        port.ReleaseKey(window, 'A');
        port.ReleaseKey(window, 0x11);
        port.PressKey(window, letter);
        port.ReleaseKey(window, letter);
        var text = $"text={char.ToLowerInvariant(letter)} end";
        if (!Until(() => Title(window).Contains(text))) wrong.Add(Title(window));
    }
    Check($"{name}: Ctrl+A and a key replace it, 20 times", wrong.Count == 0, $"{wrong.Count} wrong, first {wrong.FirstOrDefault()}");
    Console.WriteLine($"     {name}: {clock.ElapsedMilliseconds / 20} ms each, most of it waiting for the browser before Ctrl is let go");
    ScrollPage(name, window);
}

// As on the phone, where a window controlled on its own is always cast. Browsers need that: they scroll with the next picture they draw.
IDisposable Casting(uint window)
{
    var place = port.Locate(window)!;
    var sender = new VideoSender(Stream.Null, new ScreenCastSource(() => []), new WindowTarget(window, "", place.Width, place.Height), new CastSettings(480, 1000, 30), compatible: false);
    sender.Start();
    Thread.Sleep(1000);
    return sender;
}

void ClickPage(uint window, double down)
{
    var (x, y) = InPage(window, down);
    port.Press(window, MouseButton.Left, x, y);
    port.Release(window, MouseButton.Left, x, y);
}

void ScrollPage(string name, uint window)
{
    var (x, y) = InPage(window, 0.61);
    var before = PageValue(window, "top");
    for (var i = 0; i < 3; i++) port.ScrollWheel(window, 0, -40, x, y);
    if (name == "firefox")
    {
        // It scrolls only under the real mouse: the phone is told, and offers to bring it to the front.
        Check("firefox: says that it does not scroll", Until(() => { lock (ignored) return ignored.Contains(window); }));
        return;
    }
    Check($"{name}: the wheel scrolls", Until(() => PageValue(window, "top") > before), Title(window));
}

// Whether the page goes on drawing while it is cast, though nobody at the PC can see it.
void CastPage(string name, uint window, string suffix = "")
{
    Thread.Sleep(1500);
    var (before, during) = (PageValue(window, "frames"), 0);
    Thread.Sleep(1500);
    Console.WriteLine($"{name}: {PageValue(window, "frames") - before} pictures in 1.5 s while covered and not cast");
    Cast(window, $"-{name}{suffix}", () => during = PageValue(window, "frames"));
    var drawn = PageValue(window, "frames") - during;
    Check($"{name}: goes on drawing while covered: {drawn} pictures", drawn >= 15, Title(window));
}

(int X, int Y) InPage(uint window, double down)
{
    var place = port.Locate(window)!;
    return (place.Left + place.Width / 2, place.Top + place.Height - 8 - (int)(PageValue(window, "height") * (1 - down)));
}

int PageValue(uint window, string name)
{
    var title = Title(window);
    var at = title.LastIndexOf($" {name}=", StringComparison.Ordinal);
    return at < 0 ? -1 : int.Parse(title[(at + name.Length + 2)..].Split(' ')[0]);
}

void TryFolder(uint window)
{
    Console.WriteLine("--- folder");
    var root = System.Windows.Automation.AutomationElement.FromHandle((nint)window);
    var list = root.FindAll(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.IsScrollPatternAvailableProperty, true))
        .Cast<System.Windows.Automation.AutomationElement>().OrderByDescending(e => e.Current.BoundingRectangle.Width * e.Current.BoundingRectangle.Height).FirstOrDefault();
    if (list is null)
    {
        Check("folder: has a list", false);
        return;
    }
    var scroll = (System.Windows.Automation.ScrollPattern)list.GetCurrentPattern(System.Windows.Automation.ScrollPattern.Pattern);
    var r = list.Current.BoundingRectangle;
    var before = scroll.Current.VerticalScrollPercent;
    for (var i = 0; i < 3; i++) port.ScrollWheel(window, 0, -120, (int)(r.Left + r.Width / 2), (int)(r.Top + r.Height / 2));
    Check("folder: the wheel scrolls", Until(() => scroll.Current.VerticalScrollPercent > before), $"{before} {scroll.Current.VerticalScrollPercent}");
}

// What the phone would get for a covered window, with a cursor on it.
void Cast(uint window, string suffix, Action? started = null)
{
    Console.WriteLine($"--- cast{suffix}");
    var place = port.Locate(window)!;
    IReadOnlyList<CursorVisual> cursors = [Cursor(window, place)];
    foreach (var compatible in started is null ? new[] { false, true } : [false])
    {
        var connection = new MemoryStream();
        string? failure = null;
        using (var sender = new VideoSender(connection, new ScreenCastSource(() => cursors), new WindowTarget(window, "", place.Width, place.Height), new CastSettings(720, 2000, 30), compatible))
        {
            sender.Report += (message, e) => Console.WriteLine(e is null ? message : $"{message}: {e}");
            sender.Failed += reason => failure = reason;
            sender.Start();
            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(50);
                if (i == 20) started?.Invoke();
                cursors = [cursors[0] with { X = cursors[0].X + 2 }];
            }
        }
        var (received, frames) = (new MemoryStream(connection.ToArray()), 0);
        using var file = File.Create(Path.Combine(output, $"window-cast{suffix}{(compatible ? "-compatible" : "")}.h264"));
        while (Next(received) is { } packet)
        {
            if (packet is VideoFormat format) Console.WriteLine($"Picture {format.Width}x{format.Height}");
            if (packet is not VideoFrame frame) continue;
            file.Write(frame.Data);
            frames++;
        }
        Check($"cast of a covered window{(compatible ? ", the compatible way" : "")}: {frames} frames", failure is null && frames >= 15, failure);
    }
}

void Preview(uint window, string suffix = "")
{
    var place = port.Locate(window)!;
    using var previews = new WindowPreviews();
    previews.Show([new WindowControl(1, "我的手机", window, "探针 WinForms")]);
    using var overlay = new CursorOverlay(() => previews.WithCursors([Cursor(window, place)]));
    Thread.Sleep(2500);
    var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
    using var shot = new Bitmap(screen.Width, screen.Height);
    using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
    shot.Save(Path.Combine(output, $"window-preview{suffix}.png"));
}

static CursorVisual Cursor(uint window, WindowPlace place) =>
    new(1, place.Left + place.Width / 2, place.Top + place.Height / 2, CursorStyle.Arrow, 1, 0, 0, 0xFFFFFF, 0x4B7BFF, 60, "我的手机", Window: window);

void Click(uint window, string name, string control)
{
    var (x, y) = At(name, control);
    port.Press(window, MouseButton.Left, x, y);
    port.Release(window, MouseButton.Left, x, y);
    port.Flush();
}

static (int X, int Y) At(string name, string control)
{
    var parts = Fixtures.State(name)[control].Split(',');
    return (int.Parse(parts[0]), int.Parse(parts[1]));
}

static bool Is(string name, string key, string value) => Until(() => Fixtures.State(name)[key] == value);

// Up to 10 s: on CI a browser has been seen to stop for four.
static bool Until(Func<bool> done)
{
    for (var i = 0; i < 133; i++)
    {
        if (done()) return true;
        Thread.Sleep(75);
    }
    return false;
}

void Check(string what, bool good, string? detail = null)
{
    if (front != 0 && GetForegroundWindow() is var now && now != front)
    {
        failed++;
        Console.WriteLine($"FAIL by the end of this, another window has come to the front: {port.GetWindows().FirstOrDefault(w => w.Id == (uint)now)?.Title ?? now.ToString("X")}");
        port.BringToFront((uint)front);
        Thread.Sleep(300);
    }
    if (!good) failed++;
    Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || detail is null ? "" : $": {detail}")}");
    if (good) return;
    foreach (var name in new[] { "forms", "wpf" })
        Console.WriteLine($"       {name}: {string.Join(" ", Fixtures.State(name).Select(s => $"{s.Key}={s.Value}"))}");
}

WindowInfo WaitFor(string title)
{
    WindowInfo? found = null;
    for (var i = 0; i < 300 && found is null; i++)
    {
        found = port.GetWindows().FirstOrDefault(w => w.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase));
        if (found is null) Thread.Sleep(200);
    }
    return found ?? throw new InvalidOperationException($"No window \"{title}\": {string.Join(" | ", port.GetWindows().Select(w => $"{w.Title} [{w.Program}]"))}");
}

string Title(uint window)
{
    var text = new char[1024];
    return new string(text, 0, GetWindowTextW((nint)window, text, text.Length));
}

List<string> StartBrowsers()
{
    var html = Path.Combine(Path.GetTempPath(), "mousesar-probe.html");
    File.WriteAllText(html, Fixtures.Page);
    var (x64, x86) = (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
    var started = new List<string>();
    foreach (var (name, path) in new[]
    {
        ("edge", Path.Combine(x86, @"Microsoft\Edge\Application\msedge.exe")),
        ("chrome", Path.Combine(x64, @"Google\Chrome\Application\chrome.exe")),
        ("firefox", Path.Combine(x64, @"Mozilla Firefox\firefox.exe")),
    })
    {
        if (!File.Exists(path)) continue;
        var profile = Directory.CreateTempSubdirectory($"mousesar-{name}").FullName;
        // No welcome in front of the page.
        if (name == "firefox")
            File.WriteAllLines(Path.Combine(profile, "user.js"), new[] { "browser.preonboarding.enabled", "browser.aboutwelcome.enabled" }.Select(p => $"user_pref(\"{p}\", false);")
                .Concat(new[] { "termsofuse.bypassNotification", "datareporting.policy.dataSubmissionPolicyBypassNotification" }.Select(p => $"user_pref(\"{p}\", true);")));
        string[] options = name == "firefox"
            ? ["-no-remote", "-profile", profile, "-width", "560", "-height", "520", new Uri(html).ToString()]
            : [$"--app={new Uri(html)}", $"--user-data-dir={profile}", "--no-first-run", "--window-position=120,120", "--window-size=560,440"];
        programs.Add(Process.Start(new ProcessStartInfo(path, options))!);
        started.Add(name);
    }
    return started;
}

WindowInfo WaitForPage(string name)
{
    for (var i = 0; i < 300; i++)
    {
        var found = port.GetWindows().FirstOrDefault(w => w.Title.StartsWith("probe page") && w.Program.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        Thread.Sleep(200);
    }
    throw new InvalidOperationException($"No page in {name}: {string.Join(" | ", port.GetWindows().Select(w => $"{w.Title} [{w.Program}]"))}");
}

static nint ShowOwnCover()
{
    nint handle = 0;
    using var shown = new ManualResetEventSlim();
    var ui = new Thread(() =>
    {
        var form = Fixtures.Cover("Mouse SAR");
        form.Shown += (_, _) =>
        {
            SetForegroundWindow(form.Handle);
            handle = form.Handle;
            shown.Set();
        };
        System.Windows.Forms.Application.Run(form);
    }) { IsBackground = true };
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    shown.Wait();
    return handle;
}

static void PressRealKey(byte key)
{
    keybd_event(key, 0, 0, 0);
    keybd_event(key, 0, 2 /* up */, 0);
}

static void PressRealKeys(params byte[] keys)
{
    foreach (var key in keys) keybd_event(key, 0, 0, 0);
    foreach (var key in keys.Reverse()) keybd_event(key, 0, 2 /* up */, 0);
}

// Visible as far as the program knows, but not shown: what Windows does with those on another virtual desktop.
static bool IsHidden(uint window) => DwmGetWindowAttribute((nint)window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

static Point? SelectAllItem()
{
    var popup = FindWindowW("#32768", null);
    if (popup == 0) return null;
    var menu = SendMessageW(popup, 0x1E1 /* MN_GETHMENU */, 0, 0);
    for (var i = 0; i < GetMenuItemCount(menu); i++)
        if (GetMenuItemID(menu, i) == 0xB1 /* EM_SETSEL */ && GetMenuItemRect(popup, menu, (uint)i, out var r)) return new Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    return null;
}

static VideoPacket? Next(Stream stream)
{
    try { return VideoPackets.Read(stream); }
    catch (IOException) { return null; }
}

[DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint hwnd, [Out] char[] text, int size);
[DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint hwnd, int index);
[DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
[DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, uint which);
[DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, out uint value, uint flags);
[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfoSetW(uint action, uint param, nint value, uint flags);
[DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
[DllImport("user32.dll")] static extern bool GetCursorPos(out Point at);
[DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
[DllImport("user32.dll")] static extern nint GetForegroundWindow();
[DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint hwnd, [Out] char[] text, int size);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string? className, string? title);
[DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
[DllImport("user32.dll")] static extern int GetMenuItemCount(nint menu);
[DllImport("user32.dll")] static extern uint GetMenuItemID(nint menu, int index);
[DllImport("user32.dll")] static extern bool GetMenuItemRect(nint hwnd, nint menu, uint item, out MenuRect rect);

[StructLayout(LayoutKind.Sequential)]
internal struct MenuRect
{
    public int Left, Top, Right, Bottom;
}
