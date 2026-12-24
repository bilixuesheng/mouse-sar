using MouseSar.Core.Cast;
using MouseSar.Core.Net;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;

// Usage: MouseSar.DevPc <data folder> [port] [video.h264] [width] [height]
// Prints the PIN and everything a phone does. PIN pairing is allowed without asking. With an H.264 file (Annex B, one
// access unit delimiter per frame), 投屏 plays it in a loop; "broken" instead of a file plays a graphics driver that
// never delivers until asked for the compatible way.
var folder = args.Length > 0 ? args[0] : "devpc";
var port = args.Length > 1 ? int.Parse(args[1]) : 47831;
var video = args.Length > 2 ? args[2] : null;
var size = args.Length > 4 ? (int.Parse(args[3]), int.Parse(args[4])) : (1280, 720);
Directory.CreateDirectory(folder);

var identity = PcIdentity.LoadOrCreate(Path.Combine(folder, "identity.pfx"));
using var cast = new CastManager(new FileCastSource(video, size));
var clipboard = new FileClipboard(Path.Combine(folder, "clipboard.txt"));
var transfers = new TransferCenter(clipboard, Path.Combine(folder, "received"), Path.Combine(folder, "sent"),
    new PcFolders([("桌面", Directory.CreateDirectory(Path.GetFullPath(Path.Combine(folder, "desktop"))).FullName)])) { BrowsingAllowed = true };
transfers.Received += t => Print($"收到文件：{t.Path}（{t.Size} 字节，来自 {t.DeviceName}）");
transfers.TextReceived += (d, text) => Print($"{d.Name} 发来剪贴板：{text}");
var session = new SessionCore(new PrintingDesktop(), new SessionOptions
{
    PcName = "测试电脑",
    ServerFingerprint = PairingCrypto.Fingerprint(identity.RawData),
    PairedDeviceStore = new JsonPairedDeviceStore(Path.Combine(folder, "paired-devices.json")),
    ScreenCast = cast,
    CursorsCanBeLeftOut = true, // the file has none
    Windows = new PrintingWindows(size),
    Transfers = transfers,
});
cast.Report += (message, e) => Print($"投屏：{message}{(e is null ? "" : $"\n{e}")}");
session.ConnectionsChanged += () => Print($"已连接：{string.Join("、", session.ConnectedDevices.Select(d => d.Name))}");
session.PairingCodeChanged += () => Print($"PIN {session.CurrentPairingCode.Pin}");
using var cursors = new Timer(_ =>
{
    session.CursorFrame(); // nobody draws them here, but this is what moves them
    session.ReportCursors();
}, null, 0, 33);
using var server = new ControlServer(session, cast, identity, port, transfers);
server.Start();
Print($"PIN {session.CurrentPairingCode.Pin} · 端口 {port}");
// A file put into <data folder>/outbox goes to every connected phone.
var outbox = Directory.CreateDirectory(Path.Combine(folder, "outbox")).FullName;
while (true)
{
    foreach (var file in Directory.GetFiles(outbox))
    {
        var moved = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "outbox-sent")).FullName, Path.GetFileName(file));
        File.Move(file, moved, overwrite: true);
        foreach (var device in session.ConnectedDevices) transfers.SendFile(device, moved);
        Print($"发文件 {Path.GetFileName(file)}");
    }
    clipboard.Poll();
    Thread.Sleep(500);
}

static void Print(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");

/// <summary>A text file in place of the clipboard: edit it to "copy" something.</summary>
internal sealed class FileClipboard(string path) : IClipboardPort
{
    private string? _last;

    public event Action? Changed;

    public ClipboardContent Read() => new(File.Exists(path) ? File.ReadAllText(path) : null);

    public void WriteText(string text) => File.WriteAllText(path, text);

    public void Poll()
    {
        var text = Read().Text;
        if (text == _last) return;
        _last = text;
        Changed?.Invoke();
    }
}

internal sealed class PrintingDesktop : IDesktopPort
{
    private (int X, int Y) _cursor = (960, 540);

    private static void Print(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");

    public void MoveCursorBy(int dx, int dy)
    {
        _cursor = (Math.Clamp(_cursor.X + dx, 0, 1919), Math.Clamp(_cursor.Y + dy, 0, 1079));
        Print($"移动 {dx},{dy}");
    }

    public void PressButton(MouseButton button) => Print($"按下 {button}");
    public void ReleaseButton(MouseButton button) => Print($"松开 {button}");
    public void TypeText(string text) => Print($"输入 {text}");
    public void PressKey(int key) => Print($"按键 {key:X2}");
    public void ReleaseKey(int key) => Print($"松键 {key:X2}");
    public void ShowPopup(string deviceName, PopupMessage popup) => Print($"弹窗 {deviceName}：{popup}");
    public void ScrollWheel(int dx, int dy) => Print($"滚动 {dx},{dy}");
    public void CtrlScrollWheel(int delta) => Print($"缩放 {delta}");
    public void AskToPair(string deviceName, Action<bool> decide) => ThreadPool.QueueUserWorkItem(_ => decide(true));
    public void InjectTouch(IReadOnlyList<TouchPoint> points) => Print($"触摸 {string.Join(" ", points.Select(p => $"{p.PointerId}:{p.Phase}@{p.X},{p.Y}"))}");
    public (int X, int Y) GetCursorPosition() => _cursor;
    public void SetCursorPosition(int x, int y) => _cursor = (x, y);
    public void ShowSystemCursor(bool visible) { }
    public (int Left, int Top, int Width, int Height) VirtualScreen() => (0, 0, 1920, 1080);
    public CursorStyle GetSystemCursorStyle() => CursorStyle.Arrow;

    /// <summary>A plain arrow in a colour nothing else has.</summary>
    private readonly SystemCursorPicture _arrow = new(
        [.. Enumerable.Range(0, 32 * 32).Select(i => (X: i % 32, Y: i / 32) is var (x, y) && y < 28 && x <= y && x + y / 2 < 28 ? 0xFFFF00C8u : 0u)], 32, 32, 0, 0, 100);

    public SystemCursorPicture? GetSystemCursorPicture() => _arrow;
    public CursorStyle InferCursorStyle(int x, int y) => CursorStyle.Arrow;
}

/// <summary>
/// Pretend windows to control on their own: one that takes everything, one that is minimized, and one that ignores
/// input in the background.
/// </summary>
internal sealed class PrintingWindows((int Width, int Height) size) : IWindowPort
{
    private bool _minimized = true;

    private static void Print(uint window, string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 窗口 {window}：{text}");

    public IReadOnlyList<WindowInfo> GetWindows() =>
    [
        new WindowInfo(11, "预算 2027.xlsx - Excel", "Microsoft Excel", size.Width, size.Height, false),
        new WindowInfo(12, "随便写写.txt - 记事本", "记事本", size.Width, size.Height, _minimized),
        new WindowInfo(13, "某个游戏", "Game.exe", size.Width, size.Height, false),
    ];

    public WindowPlace? Locate(uint window) => new((int)window * 20, 40, size.Width, size.Height, window == 12 && _minimized);

    public void Restore(uint window)
    {
        _minimized = false;
        Print(window, "还原");
    }

    public void BringToFront(uint window) => Print(window, "放到前台");
    public bool IsInFront(uint window) => false;
    public uint? TakesInputAt(int x, int y) => null;
    public void MoveTo(uint window, int x, int y) => Print(window, $"光标到 {x},{y}");

    public void Press(uint window, MouseButton button, int x, int y)
    {
        Print(window, $"按下 {button} 在 {x},{y}");
        if (window == 13) InputIgnored?.Invoke(window);
    }

    public void Release(uint window, MouseButton button, int x, int y) => Print(window, $"松开 {button} 在 {x},{y}");
    public void ScrollWheel(uint window, int dx, int dy, int x, int y) => Print(window, $"滚动 {dx},{dy} 在 {x},{y}");
    public void CtrlScrollWheel(uint window, int delta, int x, int y) => Print(window, $"缩放 {delta} 在 {x},{y}");
    public void TypeText(uint window, string text) => Print(window, $"输入 {text}");
    public void PressKey(uint window, int key) => Print(window, $"按键 {key:X2}");
    public void ReleaseKey(uint window, int key) => Print(window, $"松键 {key:X2}");
    public CursorStyle InferCursorStyle(uint window, int x, int y) => CursorStyle.Arrow;
    public event Action<uint>? InputIgnored;
}

/// <summary>Plays an H.264 file in place of the screen.</summary>
internal sealed class FileCastSource(string? path, (int Width, int Height) size) : ICastSource
{
    public IReadOnlyList<CastDisplay> GetDisplays() =>
        path is null ? [] : [new CastDisplay(new DisplayInfo(0, "测试显示器", size.Width, size.Height, true), 0, 0)];

    public ICaster Create(CastSpec spec) => new FileCaster(path!, spec);

    private sealed class FileCaster(string path, CastSpec spec) : ICaster
    {
        private readonly CancellationTokenSource _stop = new();

        public string Description => $"文件 {path}{(spec.Compatible ? "（兼容方式）" : "")}";
        public byte[]? SequenceHeader => null;
        public event Action<Exception>? Failed { add { } remove { } }
        public event Action<int, int>? Resized { add { } remove { } }

        public void Start(Action<byte[], bool, long> output, Func<bool> ready)
        {
            if (path == "broken" && !spec.Compatible) return;
            var frames = AccessUnits(File.ReadAllBytes(path == "broken" ? Environment.GetEnvironmentVariable("DEVPC_VIDEO")! : path));
            new Thread(() =>
            {
                for (long n = 0; !_stop.IsCancellationRequested; n++)
                {
                    while (!ready() && !_stop.IsCancellationRequested) Thread.Sleep(2);
                    output(frames[(int)(n % frames.Count)], false, n * 1_000_000 / spec.Fps);
                    Thread.Sleep(1000 / spec.Fps);
                }
            }) { IsBackground = true }.Start();
        }

        public void SetBitrate(int kbps) { }
        public bool SystemCursorShown { set => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 画面里{(value ? "有" : "没有")}系统光标"); }
        public void RequestKeyframe() { }
        public void Dispose() => _stop.Cancel();

        /// <summary>Splits at access unit delimiters (NAL type 9).</summary>
        private static List<byte[]> AccessUnits(byte[] data)
        {
            var starts = new List<int>();
            for (var i = 0; i + 4 < data.Length; i++)
                if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 0 && data[i + 3] == 1 && (data[i + 4] & 0x1F) == 9) starts.Add(i);
            return [.. starts.Select((from, k) => data[from..(k + 1 < starts.Count ? starts[k + 1] : data.Length)])];
        }
    }
}
