// Measures the finished 电脑端 as people run it: what it takes in the tray, with a phone connected, while casting…, and
// whether it gives back what it took. Usage: MouseSar.AppProbe <MouseSar.exe> [NAME=value …: try these settings of the
// .NET runtime too, one after the other]
using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Net;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Settings;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var exe = Path.GetFullPath(args[0]);
var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseSar");
var pairedPath = Path.Combine(data, "paired-devices.json");
var settingsPath = Path.Combine(data, "settings.json");
if (new[] { pairedPath, settingsPath }.FirstOrDefault(File.Exists) is { } own)
{
    Console.WriteLine($"{own} exists: this machine's own phones or settings would be lost.");
    return 2;
}
var temp = Directory.CreateTempSubdirectory("AppProbe");
var identity = PcIdentity.LoadOrCreate(Path.Combine(temp.FullName, "phone.pfx"));
Directory.CreateDirectory(data);
new JsonPairedDeviceStore(pairedPath).Save([new PairedDevice(PairingCrypto.Fingerprint(identity.RawData), "Probe", DateTimeOffset.Now)]);
var received = Path.Combine(temp.FullName, "received");
(new PcSettings { ReceiveFolder = received }).Save(settingsPath);

var problems = new List<string>();
try
{
    Console.WriteLine($"{"",-34}{"private MB",11}{"in RAM MB",11}{"CPU",8}{"Mcycles/s",11}{"threads",9}{"handles",9}");
    Whole();
    Arriving();
    Quiet("start at sign-in", []);
    Dressed();
    foreach (var setting in args.Skip(1)) Quiet(setting, setting.Split(','));
}
finally
{
    File.Delete(pairedPath);
    File.Delete(settingsPath);
    identity.Dispose();
    temp.Delete(recursive: true);
}
foreach (var problem in problems) Console.WriteLine($"PROBLEM: {problem}");
return problems.Count == 0 ? 0 : 1;

void Whole()
{
    using var app = new App(exe, "", []);
    app.WaitForWindow();
    Measure(app, "window open");
    Console.WriteLine($"  largest private allocations: {Usage.Largest(app.Process, 12)}");
    app.CloseWindow();
    var tray = Measure(app, "closed to the tray");
    for (var i = 0; i < 5; i++)
    {
        app.OpenWindow();
        Thread.Sleep(1500);
        app.CloseWindow();
        Thread.Sleep(500);
    }
    Measure(app, "opened and closed 5 more times");

    using (var phone = new Phone(identity))
    {
        Measure(app, "phone connected");
        for (var i = 0; i < 8; i++)
        {
            phone.Send(new PopupMessage("提醒", "开会了", 32, 1, FullScreen: i % 2 == 1));
            Thread.Sleep(2000);
        }
        Measure(app, "8 弹窗消息 came and went");
        phone.Send(new SetCursorMode(CursorMode.Independent));
        phone.Send(new RelativeMove(1, 1));
        Measure(app, "独立光标, resting");
        using (Moving(phone)) Measure(app, "独立光标, moving");
        phone.StartCast();
        using (Moving(phone)) Measure(app, "casting, 独立光标 moving");
        Measure(app, "casting, nothing moves");
        if (phone.VideoBytes < 20_000) problems.Add($"only {phone.VideoBytes} bytes of video");
        phone.StopCast();
        var once = Measure(app, "cast ended");
        for (var i = 0; i < 8; i++)
        {
            phone.StartCast();
            Thread.Sleep(700);
            phone.StopCast();
            Thread.Sleep(300);
        }
        var often = Measure(app, "cast 8 more times");
        Console.WriteLine($"  largest private allocations: {Usage.Largest(app.Process, 12)}");
        if (often.Private - once.Private > 20) problems.Add($"8 casts left {often.Private - once.Private:0} MB and {often.Handles - once.Handles} handles behind");
    }
    var left = Measure(app, "phone gone");
    Console.WriteLine($"  after all that: {left.Private - tray.Private:+0;-0} MB private, {left.Handles - tray.Handles:+0;-0} handles, {left.Threads - tray.Threads:+0;-0} threads");
    app.OpenWindow();
    Measure(app, "window open again");
    using (var phone = new Phone(identity))
    {
        var answer = phone.SendFile("照片.jpg", [1, 2, 3]);
        var file = Path.Combine(received, "照片.jpg");
        if (answer is FileDone && File.Exists(file) && File.ReadAllBytes(file) is [1, 2, 3]) Console.WriteLine("  a file from the phone is in the chosen 接收文件夹");
        else problems.Add($"a file for the chosen 接收文件夹 ended with {answer}");
    }
    if (app.Quit() is { } trouble) problems.Add($"退出 with the window open: {trouble}");
}

// 互传 in the window while a slow file arrives.
void Arriving()
{
    TransferPage.AnimationsOn(); // servers come with them off
    using var app = new App(exe, "", []);
    app.WaitForWindow();
    using (var phone = new Phone(identity)) problems.AddRange(TransferPage.Try(app.Window(), phone));
}

// Just started in the tray, as at sign-in.
void Quiet(string name, string[] settings)
{
    using var app = new App(exe, "--autostart", settings);
    app.WaitForServer();
    Thread.Sleep(4000);
    Measure(app, name);
    if (app.Quit() is { } trouble) problems.Add($"退出 without a window: {trouble}");
}

// 鼠标换装: what it takes, and that the mouse is as before once the program is gone.
void Dressed()
{
    (new PcSettings { DressMouse = true }).Save(settingsPath);
    using var app = new App(exe, "--autostart", []);
    app.WaitForServer();
    Thread.Sleep(4000);
    Measure(app, "鼠标换装, the mouse rests");
    if (!Mouse.Dressed()) problems.Add("the mouse does not look like a 独立光标");
    using (Mouse.Moving()) Measure(app, "鼠标换装, the mouse moves");
    if (app.Quit() is { } trouble) problems.Add($"退出 with 鼠标换装: {trouble}");
    if (Mouse.Dressed()) problems.Add("the mouse still looks like a 独立光标 after 退出");
}

Usage Measure(App app, string state)
{
    Thread.Sleep(3000);
    var before = Usage.Of(app.Process);
    var clock = Stopwatch.StartNew();
    Thread.Sleep(5000);
    var after = Usage.Of(app.Process);
    var seconds = clock.Elapsed.TotalSeconds;
    Console.WriteLine($"{state,-34}{after.Private,11:0.0}{after.InRam,11:0.0}{(after.Cpu - before.Cpu).TotalSeconds / seconds,8:0.0%}"
        + $"{(after.Cycles - before.Cycles) / seconds,11:0.0}{after.Threads,9}{after.Handles,9}");
    return after;
}

// A finger going round on the touchpad.
static IDisposable Moving(Phone phone)
{
    var step = 0;
    return new Timer(_ =>
    {
        var at = Interlocked.Increment(ref step) / 15.0;
        try { phone.Send(new RelativeMove((int)Math.Round(12 * Math.Cos(at)), (int)Math.Round(12 * Math.Sin(at)))); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }, null, 0, 16);
}

/// <summary>The mouse of this computer.</summary>
internal static class Mouse
{
    /// <summary>A 独立光标 has its glow around it, so its tip is far from the edge of its picture; the arrow of Windows points with its corner.</summary>
    public static bool Dressed()
    {
        if (!GetIconInfo(LoadCursorW(0, 32512), out var icon)) return false;
        DeleteObject(icon.Mask);
        DeleteObject(icon.Color);
        return icon.X > 40;
    }

    /// <summary>A hand that goes round with it, 125 times a second.</summary>
    public static IDisposable Moving()
    {
        var step = 0;
        return new Timer(_ =>
        {
            var at = Interlocked.Increment(ref step) / 30.0;
            mouse_event(1 /* MOVE */, (int)Math.Round(8 * Math.Cos(at)), (int)Math.Round(8 * Math.Sin(at)), 0, 0);
        }, null, 0, 8);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon, X, Y;
        public nint Mask, Color;
    }

    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint module, nint name);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint cursor, out IconInfo info);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
}

/// <summary>The program being measured. Ends with this.</summary>
internal sealed class App : IDisposable
{
    private readonly string _exe;
    private readonly Stopwatch _since = Stopwatch.StartNew();

    public App(string exe, string arguments, string[] settings)
    {
        _exe = exe;
        var start = new ProcessStartInfo(exe, arguments) { UseShellExecute = false };
        foreach (var setting in settings) start.Environment[setting.Split('=')[0]] = setting.Split('=')[1];
        Process = Process.Start(start)!;
    }

    public Process Process { get; }

    public void WaitForServer() => WaitUntil("answers", () =>
    {
        try { new System.Net.Sockets.TcpClient("127.0.0.1", ProtocolCodec.DefaultPort).Dispose(); }
        catch (System.Net.Sockets.SocketException) { return false; }
        return true;
    });

    public void WaitForWindow()
    {
        WaitUntil("shows its window", () => Window() != 0);
        Console.WriteLine($"  window after {_since.ElapsedMilliseconds} ms");
    }

    public void CloseWindow()
    {
        PostMessageW(Window(), 0x112 /* WM_SYSCOMMAND */, 0xF060 /* SC_CLOSE */, 0);
        WaitUntil("closes its window", () => Window() == 0);
    }

    /// <summary>Starting it once more brings up the one that runs.</summary>
    public void OpenWindow()
    {
        using var second = Process.Start(_exe);
        WaitUntil("opens its window", () => Window() != 0);
        second.WaitForExit(10_000);
    }

    /// <summary>退出 in the tray icon's menu; what went wrong, if anything did.</summary>
    public string? Quit()
    {
        nint tray = 0;
        while ((tray = FindWindowExW(0, tray, "MouseSarBackground", null)) != 0)
        {
            GetWindowThreadProcessId(tray, out var process);
            if (process == Process.Id) break;
        }
        if (tray == 0) return "no tray icon";
        PostMessageW(tray, 0x8001 /* the icon's */, 1, 0x205 /* WM_RBUTTONUP */);
        Thread.Sleep(1000);
        foreach (var key in (nint[])[0x26 /* VK_UP: from the bottom */, 0x0D /* VK_RETURN */]) PostMessageW(tray, 0x100 /* WM_KEYDOWN */, key, 0);
        if (!Process.WaitForExit(10_000)) return "it still runs";
        return Process.ExitCode == 0 ? null : $"exit code {Process.ExitCode:X}";
    }

    /// <summary>Its main window, if that is on the screen.</summary>
    public nint Window()
    {
        nint found = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            var title = new char[32];
            if (process != Process.Id || !IsWindowVisible(window) || new string(title, 0, GetWindowTextW(window, title, title.Length)) != "Mouse SAR") return true;
            found = window;
            return false;
        }, 0);
        return found;
    }

    private void WaitUntil(string what, Func<bool> done)
    {
        for (var clock = Stopwatch.StartNew(); !done(); Thread.Sleep(20))
        {
            if (Process.HasExited) throw new InvalidOperationException($"MouseSar.exe ended with {Process.ExitCode} before it {what}.");
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException($"MouseSar.exe never {what}.");
        }
    }

    public void Dispose()
    {
        if (!Process.HasExited) Process.Kill();
        Process.WaitForExit();
        Process.Dispose();
    }

    private delegate bool EnumProc(nint window, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, char[] text, int length);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
