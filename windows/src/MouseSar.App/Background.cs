using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.UI.Dispatching;
using MouseSar.Core.Cast;
using MouseSar.Core.Net;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Settings;
using MouseSar.Core.Transfer;
using MouseSar.Platform;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Transfer;
using MouseSar.Platform.Windowing;

namespace MouseSar.App;

/// <summary>
/// All that the 电脑端 does whether or not its main window is open: the server, the 会话核心, the 独立光标, the settings and
/// the tray icon. The window only shows it, so it is not made, with the memory it takes, before somebody asks for it.
/// </summary>
internal sealed class Background : IDisposable
{
    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    private readonly X509Certificate2 _identity = PcIdentity.LoadOrCreate(Config.Folder.File(ConfigFolder.Identity));
    private readonly ControlServer _server;
    private readonly DiscoveryBroadcaster _broadcaster;
    private readonly CastManager _cast;
    private readonly WindowPort _windows;
    private readonly WindowPreviews _previews = new();
    private readonly WindowsClipboard _clipboard = new();
    private readonly CursorOverlay _cursorOverlay;
    private readonly System.Threading.Timer _cursorStyles;
    private readonly System.Threading.Timer _cursorReports;
    private readonly HiddenWindow _window = new();
    private readonly Win32DesktopPort _desktop;
    private readonly TrayIcon _tray;

    /// <param name="open">Shows the main window. Runs on this thread, as does <paramref name="exit"/>.</param>
    public Background(Action open, Action exit)
    {
        Settings = PcSettings.Load(Config.Folder.File(ConfigFolder.Settings));
        Port = Settings.Port;
        _cast = new CastManager(new ScreenCastSource(() => Session!.CursorFrame()));
        _windows = new WindowPort(_clipboard);
        Transfers = new TransferCenter(_clipboard, UsualReceiveFolder, Path.Combine(Path.GetTempPath(), "MouseSar"),
            new PcFolders(
            [
                ("桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                ("下载", DownloadsFolder.Path),
                ("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                ("视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
                ("音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            ]));
        var paired = new JsonPairedDeviceStore(() => Config.Folder.File(ConfigFolder.PairedDevices));
        paired.SaveFailed += e => Say($"已配对的手机没存下来，重启后要重新配对：{e.Message}");
        _desktop = new Win32DesktopPort(_ui);
        Session = new SessionCore(_desktop, new SessionOptions
        {
            PcName = Environment.MachineName,
            ServerFingerprint = PairingCrypto.Fingerprint(_identity.RawData),
            PairedDeviceStore = paired,
            ScreenCast = _cast,
            CursorsCanBeLeftOut = CursorOverlay.CanLeaveOut(),
            Windows = _windows,
            Transfers = Transfers,
        });
        ApplySettings();
        // 独立光标: drawn every display refresh while one moves; the style under each resting cursor is worked out a few times a second.
        _cursorOverlay = new CursorOverlay(() => _previews.WithCursors(Session.CursorFrame()));
        Session.CursorsStirred += _cursorOverlay.Wake;
        _cursorStyles = new System.Threading.Timer(_ => Session.InferCursorStyles());
        // Phones that follow their cursor in the 投屏 picture smooth the way between these.
        _cursorReports = new System.Threading.Timer(_ => Session.ReportCursors());
        Session.ConnectionsChanged += KeepUp;
        KeepUp();
        Session.ControlledWindowsChanged += ShowPreviews;
        _previews.StopRequested += Session.StopControllingWindow;
        _previews.FrontRequested += _windows.BringToFront;
        // Getting ready to hide the system cursor takes a moment the first time: not during the first click.
        ThreadPool.QueueUserWorkItem(_ => SystemCursor.Show(true));
        _cast.Report += CastLog.Write;
        _cast.AllEnded += Memory.GiveBack;
        _cast.CastFailed += (_, reason) => Say($"{reason}（详情见 {CastLog.Path}）");

        _tray = new TrayIcon(_window.Handle, "Mouse SAR", () => _ui.TryEnqueue(() => open()), () => _ui.TryEnqueue(() => exit()));
        Transfers.Received += file => _ui.TryEnqueue(() =>
            _tray.Notify($"收到“{file.Name}”", $"来自“{file.DeviceName}”，点按打开所在文件夹", () => ShowInExplorer(file.Path!)));
        Hotkey = new GlobalHotkey(_window.Handle, Session.DisconnectAll);
        if (!Hotkey.Register(Settings.DisconnectHotkey())) Say($"快捷键 {Settings.DisconnectHotkey()} 被其他程序占用，请换一个。");

        if (Config.Folder.Missing is { } missing)
            Say($"找不到配置目录 {missing}，这次先用默认的。它所在的盘接好后，重启 Mouse SAR 就会再用它。");

        _ = Task.Run(() => FirewallRule.Ensure(Environment.ProcessPath!));
        _ = Task.Run(() =>
        {
            try { Autostart.RefreshOnStartup(); }
            catch (Exception e) { Say($"更新开机自启任务失败：{e.Message}"); }
        });
        _server = new ControlServer(Session, _cast, _identity, Port, Transfers, socket => NetworkPriority.Raise(socket));
        try { _server.Start(); }
        catch (SocketException) { Say($"端口 {Port} 被占用，请换一个端口并重启 Mouse SAR。"); }
        _broadcaster = new DiscoveryBroadcaster(new Announce(Port, Session.ServerFingerprint, Session.PcName));
    }

    /// <summary>The 接收文件夹 unless the user chose another.</summary>
    public static string UsualReceiveFolder => Path.Combine(DownloadsFolder.Path, "Mouse SAR");

    public SessionCore Session { get; }

    public TransferCenter Transfers { get; }

    public GlobalHotkey Hotkey { get; }

    public Autostart Autostart { get; } = new(new SchtasksAutostartPort(), Environment.ProcessPath!, WindowsIdentity.GetCurrent().Name);

    /// <summary>The port in use; the one in <see cref="Settings"/> counts from the next start on.</summary>
    public int Port { get; }

    /// <summary>Changes are saved and take effect at once, but for the port and the hotkey.</summary>
    public PcSettings Settings { get; private set; }

    /// <summary>The last thing the user should know about, for the window to show; empty if there is none.</summary>
    public string Notice { get; private set; } = "";

    /// <summary>Raised on any thread.</summary>
    public event Action? NoticeChanged;

    /// <summary>What the last notice was about is taken care of.</summary>
    public void SettleNotice() => Notice = "";

    public void Change(PcSettings settings)
    {
        Settings = settings;
        try { settings.Save(Config.Folder.File(ConfigFolder.Settings)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"设置没存下来，重启后会变回去：{e.Message}"); }
        ApplySettings();
    }

    public static void ShowInExplorer(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });

    private void ApplySettings()
    {
        Session.PopupsEnabled = Settings.ReceivePopups;
        Session.BackgroundClicks = Settings.BackgroundClicks;
        _desktop.DressMouse(Settings.DressMouse);
        Transfers.ReceiveFolder = Settings.ReceiveFolderOr(UsualReceiveFolder);
        if (Transfers.BrowsingAllowed != Settings.BrowseFolders) Transfers.BrowsingAllowed = Settings.BrowseFolders;
        ShowPreviews();
    }

    /// <summary>单独控制预览: with the switch off, only the 独立光标 on the window shows that someone controls it.</summary>
    private void ShowPreviews() => _previews.Show(Settings.WindowPreview ? Session.ControlledWindows : []);

    /// <summary>
    /// Without a 手机端 there are no cursors to keep up with. With one, this program goes a little ahead of others: it needs
    /// the processor for moments only, but then at once, also while a game or a build keeps it busy.
    /// </summary>
    private void KeepUp()
    {
        lock (_cursorOverlay)
        {
            var needed = Session.ConnectedDeviceCount > 0;
            _cursorStyles.Change(needed ? 0 : Timeout.Infinite, 120);
            _cursorReports.Change(needed ? 0 : Timeout.Infinite, 33);
            _cursorOverlay.Resting = !needed;
            using var self = Process.GetCurrentProcess();
            try { self.PriorityClass = needed ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal; }
            catch (System.ComponentModel.Win32Exception) { /* then like the others */ }
        }
    }

    private void Say(string notice)
    {
        Notice = notice;
        NoticeChanged?.Invoke();
    }

    public void Dispose()
    {
        Hotkey.Dispose();
        _tray.Dispose();
        _broadcaster.Dispose();
        _server.Dispose();
        _cast.Dispose();
        _cursorStyles.Dispose();
        _cursorReports.Dispose();
        _clipboard.Dispose();
        _cursorOverlay.Dispose();
        _desktop.DressMouse(false);
        _previews.Dispose();
        _windows.Dispose();
        _window.Dispose();
    }
}
