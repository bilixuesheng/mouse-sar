using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using MouseSar.Core.Cast;
using MouseSar.Core.Net;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Settings;
using MouseSar.Core.Transfer;
using MouseSar.Platform.Cast;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Transfer;
using MouseSar.Platform.Windowing;
using QRCoder;
using Windows.System;
using Windows.UI.Core;

namespace MouseSar.App;

public sealed partial class MainWindow : Window
{
    private static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseSar");
    private static readonly string SettingsPath = Path.Combine(DataDir, "settings.json");

    private readonly SessionCore _session;
    private readonly X509Certificate2 _identity = PcIdentity.LoadOrCreate(Path.Combine(DataDir, "identity.pfx"));
    private readonly ControlServer _server;
    private readonly DiscoveryBroadcaster _broadcaster;
    private readonly CastManager _cast;
    private readonly WindowPort _windows;
    private readonly WindowPreviews _previews = new();
    private readonly WindowsClipboard _clipboard = new();
    private readonly TransferCenter _transfers;
    private readonly CursorOverlay _cursorOverlay;
    private readonly System.Threading.Timer _cursorStyles;
    private readonly System.Threading.Timer _cursorReports;
    private readonly TrayIcon _tray;
    private readonly GlobalHotkey _hotkey;
    private Hotkey? _pendingHotkey;
    private readonly Autostart _autostart =
        new(new SchtasksAutostartPort(), Environment.ProcessPath!, WindowsIdentity.GetCurrent().Name);
    private PcSettings _settings = PcSettings.Load(SettingsPath);
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        var headerIcon = Path.Combine(AppContext.BaseDirectory, "Assets", "MouseSar-256.png");
        if (File.Exists(headerIcon)) HeaderIcon.Source = new BitmapImage(new Uri(headerIcon));
        SizeWindow(1040, 760);
        Root.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        AppIcon.Apply(AppWindow);
        _cast = new CastManager(new ScreenCastSource(() => _session!.CursorFrame()));
        _windows = new WindowPort(_clipboard);
        _transfers = new TransferCenter(_clipboard, Path.Combine(DownloadsFolder.Path, "Mouse SAR"), Path.Combine(Path.GetTempPath(), "MouseSar"),
            new PcFolders(
            [
                ("桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                ("下载", DownloadsFolder.Path),
                ("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                ("视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
                ("音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            ])) { BrowsingAllowed = _settings.BrowseFolders };
        _session = new SessionCore(new Win32DesktopPort(DispatcherQueue), new SessionOptions
        {
            PcName = Environment.MachineName,
            ServerFingerprint = PairingCrypto.Fingerprint(_identity.RawData),
            PairedDeviceStore = new JsonPairedDeviceStore(Path.Combine(DataDir, "paired-devices.json")),
            ScreenCast = _cast,
            Windows = _windows,
            Transfers = _transfers,
        }) { PopupsEnabled = _settings.ReceivePopups, BackgroundClicks = _settings.BackgroundClicks };
        // 独立光标: drawn every display refresh; the style under each resting cursor is worked out a few times a second.
        _cursorOverlay = new CursorOverlay(() => _previews.WithCursors(_session.CursorFrame()));
        _session.ControlledWindowsChanged += ShowPreviews;
        _previews.StopRequested += _session.StopControllingWindow;
        _previews.FrontRequested += _windows.BringToFront;
        _cursorStyles = new System.Threading.Timer(_ => _session.InferCursorStyles(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(120));
        // Phones that follow their cursor in the 投屏 picture smooth the way between these.
        _cursorReports = new System.Threading.Timer(_ => _session.ReportCursors(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(33));
        // Getting ready to hide the system cursor takes a moment the first time: not during the first click.
        ThreadPool.QueueUserWorkItem(_ => SystemCursor.Show(true));
        _cast.Report += CastLog.Write;
        _cast.CastFailed += (_, reason) => DispatcherQueue.TryEnqueue(() => SettingsHint.Text = $"{reason}（详情见 {CastLog.Path}）");
        PopupsSwitch.IsOn = _settings.ReceivePopups;
        PreviewSwitch.IsOn = _settings.WindowPreview;
        BackgroundClicksSwitch.IsOn = _settings.BackgroundClicks;
        BrowseSwitch.IsOn = _settings.BrowseFolders;

        AddressText.Text = $"本机 IP：{string.Join("、", LocalIPv4Addresses())} · 端口 {_settings.Port}";
        PortBox.Value = _settings.Port;
        _session.ConnectionsChanged += () => DispatcherQueue.TryEnqueue(ShowStatus);
        ShowStatus();

        _ = Task.Run(() => FirewallRule.Ensure(Environment.ProcessPath!));
        _server = new ControlServer(_session, _cast, _identity, _settings.Port, _transfers);
        try { _server.Start(); }
        catch (SocketException) { SettingsHint.Text = $"端口 {_settings.Port} 被占用，请换一个端口并重启 Mouse SAR。"; }
        _broadcaster = new DiscoveryBroadcaster(new Announce(_settings.Port, _session.ServerFingerprint, _session.PcName));

        _session.PairingCodeChanged += () => DispatcherQueue.TryEnqueue(ShowPairingCode);
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        ShowPairingCode();

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _tray = new TrayIcon(hwnd, "Mouse SAR", ShowMainWindow, ExitApp);
        _hotkey = new GlobalHotkey(hwnd, _session.DisconnectAll);
        HotkeyBox.Text = _settings.DisconnectHotkey().ToString();
        if (!_hotkey.Register(_settings.DisconnectHotkey()))
            SettingsHint.Text = $"快捷键 {_settings.DisconnectHotkey()} 被其他程序占用，请换一个。";
        _session.PairedDevicesChanged += () => DispatcherQueue.TryEnqueue(ShowPairedDevices);
        ShowPairedDevices();
        // 关闭主窗口只是缩到托盘；只有托盘菜单的“退出”真正退出。
        AppWindow.Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true;
            AppWindow.Hide();
        };
        Closed += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            _hotkey.Dispose();
            _tray.Dispose();
            _broadcaster.Dispose();
            _server.Dispose();
            _cast.Dispose();
            _cursorStyles.Dispose();
            _cursorReports.Dispose();
            _clipboard.Dispose();
            _cursorOverlay.Dispose();
            _previews.Dispose();
            _windows.Dispose();
        };

        _ = LoadAutostartAsync();
        InitUpdate();
        InitTransfers();
    }

    /// <summary>Opens at <paramref name="width"/> x <paramref name="height"/> DIPs (scaled to the display), centred, never bigger than the work area.</summary>
    private void SizeWindow(int width, int height)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var w = Math.Min((int)(width * scale), work.Width * 9 / 10);
        var h = Math.Min((int)(height * scale), work.Height * 9 / 10);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
    }

    /// <summary>Two columns when there is room; one (settings under devices) when the window is narrow.</summary>
    private void Arrange(double width)
    {
        var narrow = width < 860;
        Grid.SetColumn(RightPanel, narrow ? 0 : 1);
        Grid.SetRow(RightPanel, narrow ? 2 : 1);
        RightColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void ShowMainWindow()
    {
        AppWindow.Show();
        Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
        Application.Current.Exit();
    }

    private async Task LoadAutostartAsync()
    {
        try
        {
            var enabled = await Task.Run(() =>
            {
                _autostart.RefreshOnStartup();
                return _autostart.IsEnabled;
            });
            AutostartSwitch.IsOn = enabled;
            AutostartSwitch.IsEnabled = true;
        }
        catch (Exception e)
        {
            SettingsHint.Text = $"读取开机自启状态失败：{e.Message}";
        }
    }

    private async void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (!AutostartSwitch.IsEnabled) return; // initial load, not a user change
        var on = AutostartSwitch.IsOn;
        AutostartSwitch.IsEnabled = false;
        try
        {
            await Task.Run(() => { if (on) _autostart.Enable(); else _autostart.Disable(); });
            SettingsHint.Text = on ? "已开启开机自启（任务计划，最高权限，不弹 UAC）。" : "已关闭开机自启。";
        }
        catch (Exception ex)
        {
            SettingsHint.Text = ex.Message;
            AutostartSwitch.IsOn = !on;
        }
        finally
        {
            AutostartSwitch.IsEnabled = true;
        }
    }

    private void OnPopupsToggled(object sender, RoutedEventArgs e)
    {
        if (PopupsSwitch.IsOn == _settings.ReceivePopups) return; // initial load, not a user change
        _session.PopupsEnabled = PopupsSwitch.IsOn;
        _settings = _settings with { ReceivePopups = PopupsSwitch.IsOn };
        _settings.Save(SettingsPath);
    }

    private void OnPreviewToggled(object sender, RoutedEventArgs e)
    {
        if (PreviewSwitch.IsOn == _settings.WindowPreview) return; // initial load, not a user change
        _settings = _settings with { WindowPreview = PreviewSwitch.IsOn };
        _settings.Save(SettingsPath);
        ShowPreviews();
    }

    private void OnBackgroundClicksToggled(object sender, RoutedEventArgs e)
    {
        if (BackgroundClicksSwitch.IsOn == _settings.BackgroundClicks) return; // initial load, not a user change
        _session.BackgroundClicks = BackgroundClicksSwitch.IsOn;
        _settings = _settings with { BackgroundClicks = BackgroundClicksSwitch.IsOn };
        _settings.Save(SettingsPath);
    }

    private void OnBrowseToggled(object sender, RoutedEventArgs e)
    {
        if (BrowseSwitch.IsOn == _settings.BrowseFolders) return; // initial load, not a user change
        _transfers.BrowsingAllowed = BrowseSwitch.IsOn;
        _settings = _settings with { BrowseFolders = BrowseSwitch.IsOn };
        _settings.Save(SettingsPath);
    }

    /// <summary>单独控制预览: with the switch off, only the 独立光标 on the window shows that someone controls it.</summary>
    private void ShowPreviews() => _previews.Show(_settings.WindowPreview ? _session.ControlledWindows : []);

    private void OnSavePortClicked(object sender, RoutedEventArgs e)
    {
        if (double.IsNaN(PortBox.Value) || PortBox.Value % 1 != 0 || PortBox.Value is < 1 or > 65535)
        {
            SettingsHint.Text = "端口必须是 1 到 65535 之间的整数。";
            return;
        }
        _settings = _settings.WithPort((int)PortBox.Value);
        _settings.Save(SettingsPath);
        SettingsHint.Text = $"已保存端口 {_settings.Port}，重启 Mouse SAR 后生效。";
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        AddressText.Text = $"本机 IP：{string.Join("、", LocalIPv4Addresses())} · 端口 {_settings.Port}";
        ShowPairingCode();
    });

    /// <summary>Shows the current PIN and a QR code holding this 电脑端's addresses, fingerprint and pairing token.</summary>
    private async void ShowPairingCode()
    {
        var code = _session.CurrentPairingCode;
        PinText.Text = $"{code.Pin[..3]} {code.Pin[3..]}";
        var uri = PairingUri.Format(
            _session.PcName, DiscoveryBroadcaster.LocalNetworks().Select(a => a.Address.ToString()),
            _settings.Port, _session.ServerFingerprint, code.Token);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(new MemoryStream(png).AsRandomAccessStream());
        PairingQr.Source = bitmap;
    }

    private void ShowStatus()
    {
        var devices = _session.ConnectedDevices;
        StatusText.Text = devices.Count == 0 ? "正在运行，等待手机端连接" : $"已连接 {devices.Count} 台手机端";
        ConnectedList.Children.Clear();
        if (devices.Count == 0) ConnectedList.Children.Add(Caption("没有手机端连接。"));
        foreach (var device in devices)
            ConnectedList.Children.Add(DeviceRow(device.Name, null, "断开", () => _session.Disconnect(device.Id)));
        ShowSendTargets(devices);
    }

    private void ShowPairedDevices()
    {
        PairedList.Children.Clear();
        var devices = _session.PairedDevices;
        if (devices.Count == 0) PairedList.Children.Add(Caption("还没有配对的手机。"));
        foreach (var device in devices)
        {
            PairedList.Children.Add(DeviceRow(
                device.Name, $"配对于 {device.PairedAt.ToLocalTime():yyyy-MM-dd HH:mm}", "移除", () => ConfirmRemove(device)));
        }
    }

    private async void ConfirmRemove(PairedDevice device)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = $"移除“{device.Name}”？",
            Content = "移除后它会立刻断开，以后要重新配对才能连接。",
            PrimaryButtonText = "移除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) _session.RemovePairedDevice(device.Fingerprint);
    }

    private static Grid DeviceRow(string name, string? detail, string? action, Action? onClick)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (detail is not null) text.Children.Add(Caption(detail));
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(text);
        if (action is null) return row;
        var button = new Button { Content = action, HorizontalAlignment = HorizontalAlignment.Right };
        button.Click += (_, _) => onClick!();
        Grid.SetColumn(button, 1);
        row.Children.Add(button);
        return row;
    }

    private static TextBlock Caption(string text) =>
        new() { Text = text, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], TextWrapping = TextWrapping.Wrap };

    /// <summary>Records the combination pressed in the hotkey box; it takes effect on 保存.</summary>
    private void OnHotkeyKeyDown(object sender, KeyRoutedEventArgs e)
    {
        e.Handled = true;
        static bool Down(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        var modifiers = HotkeyModifiers.None;
        if (Down(VirtualKey.Control)) modifiers |= HotkeyModifiers.Ctrl;
        if (Down(VirtualKey.Menu)) modifiers |= HotkeyModifiers.Alt;
        if (Down(VirtualKey.Shift)) modifiers |= HotkeyModifiers.Shift;
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) modifiers |= HotkeyModifiers.Win;
        var hotkey = Hotkey.FromKeyPress(modifiers, (int)e.Key);
        if (hotkey is null) return; // still holding modifiers only, or not a usable combination
        _pendingHotkey = hotkey;
        HotkeyBox.Text = hotkey.ToString();
    }

    private void OnSaveHotkeyClicked(object sender, RoutedEventArgs e)
    {
        if (_pendingHotkey is not { } hotkey) return;
        if (!_hotkey.Register(hotkey))
        {
            SettingsHint.Text = $"{hotkey} 被其他程序占用，请换一个。";
            _hotkey.Register(_settings.DisconnectHotkey());
            HotkeyBox.Text = _settings.DisconnectHotkey().ToString();
            return;
        }
        _settings = _settings with { DisconnectAllHotkey = hotkey.ToString() };
        _settings.Save(SettingsPath);
        _pendingHotkey = null;
        SettingsHint.Text = $"已保存：按 {hotkey} 断开所有手机端。";
    }

    private static IEnumerable<string> LocalIPv4Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .DefaultIfEmpty("未找到");
}
