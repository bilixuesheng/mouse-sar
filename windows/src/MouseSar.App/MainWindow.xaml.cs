using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using MouseSar.Core.Pairing;
using MouseSar.Core.Settings;
using QRCoder;
using Windows.System;
using Windows.UI.Core;

namespace MouseSar.App;

/// <summary>
/// Shows what <see cref="Background"/> does, and its settings. Made the first time it is asked for, and from then on only
/// hidden when it is closed: WinUI gives hardly anything of a window back, and takes more for each new one.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly Background _background;
    private readonly Action _exit;
    private Hotkey? _pendingHotkey;
    private bool _exiting;

    /// <param name="exit">Ends the whole program (to install an update).</param>
    internal MainWindow(Background background, Action exit)
    {
        _background = background;
        _exit = exit;
        InitializeComponent();
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        var headerIcon = Path.Combine(AppContext.BaseDirectory, "Assets", "MouseSar-256.png");
        // Decoded no larger than it is shown, on displays of up to 200%.
        if (File.Exists(headerIcon))
        {
            HeaderIcon.Source = new BitmapImage(new Uri(headerIcon)) { DecodePixelWidth = 112 };
            TopIcon.Source = new BitmapImage(new Uri(headerIcon)) { DecodePixelWidth = 32 };
        }
        SizeWindow(1040, 760);
        Root.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        AppIcon.Apply(AppWindow);

        PopupsSwitch.IsOn = Settings.ReceivePopups;
        PreviewSwitch.IsOn = Settings.WindowPreview;
        BackgroundClicksSwitch.IsOn = Settings.BackgroundClicks;
        DressMouseSwitch.IsOn = Settings.DressMouse;
        BrowseSwitch.IsOn = Settings.BrowseFolders;
        StartInTraySwitch.IsOn = Settings.StartInTray;
        PortBox.Value = Settings.Port;
        HotkeyBox.Text = Settings.DisconnectHotkey().ToString();
        InitPages();
        ShowAddress();
        ShowStatus();
        ShowPairingCode();
        ShowPairedDevices();
        ShowReceiveFolder();
        ShowConfigFolder();
        _ = LoadAutostartAsync();
        InitUpdate();
        InitTransfers();

        background.NoticeChanged += OnNoticeChanged;
        background.Session.ConnectionsChanged += OnConnectionsChanged;
        background.Session.PairingCodeChanged += OnPairingCodeChanged;
        background.Session.PairedDevicesChanged += OnPairedDevicesChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        // Closing it only puts Mouse SAR away in the tray; only 退出 in the tray's menu ends it.
        AppWindow.Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true;
            AppWindow.Hide();
            Memory.GiveBack();
        };
    }

    public void Open()
    {
        AppWindow.Show();
        Activate();
        CheckForUpdateNowAndThen();
    }

    public void CloseForGood()
    {
        _exiting = true;
        Close();
    }

    private PcSettings Settings => _background.Settings;

    private void OnNoticeChanged() => Later(ShowNotice);
    private void OnConnectionsChanged() => Later(ShowStatus);
    private void OnPairingCodeChanged() => Later(ShowPairingCode);
    private void OnPairedDevicesChanged() => Later(ShowPairedDevices);

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => Later(() =>
    {
        ShowAddress();
        ShowPairingCode();
    });

    /// <summary>Runs this on the window's thread.</summary>
    private void Later(Action show) => DispatcherQueue.TryEnqueue(() => show());

    private void ShowNotice() => Say(_background.Notice);

    private void ShowAddress() => AddressText.Text = $"本机 IP：{string.Join("、", LocalIPv4Addresses())} · 端口 {_background.Port}";

    /// <summary>
    /// Opens at <paramref name="width"/> x <paramref name="height"/> DIPs (scaled to the display), centred, never bigger than
    /// the work area, and can be made smaller only as far as everything still fits.
    /// </summary>
    private void SizeWindow(int width, int height)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var w = Math.Min((int)(width * scale), work.Width * 9 / 10);
        var h = Math.Min((int)(height * scale), work.Height * 9 / 10);
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(660 * scale), w);
            presenter.PreferredMinimumHeight = Math.Min((int)(480 * scale), h);
        }
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
    }

    /// <summary>主页 in two columns when there is room; one (the phones under the pairing) when the window is narrow.</summary>
    private void Arrange(double width)
    {
        var narrow = width < 930;
        Grid.SetColumn(PhonesPanel, narrow ? 0 : 1);
        Grid.SetRow(PhonesPanel, narrow ? 1 : 0);
        RightColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private async Task LoadAutostartAsync()
    {
        try
        {
            var enabled = await Task.Run(() => _background.Autostart.IsEnabled);
            AutostartSwitch.IsOn = enabled;
            AutostartSwitch.IsEnabled = true;
        }
        catch (Exception e)
        {
            Say($"读取开机自启状态失败：{e.Message}");
        }
    }

    private async void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (!AutostartSwitch.IsEnabled) return; // initial load, not a user change
        var on = AutostartSwitch.IsOn;
        AutostartSwitch.IsEnabled = false;
        try
        {
            await Task.Run(() => { if (on) _background.Autostart.Enable(); else _background.Autostart.Disable(); });
            Say(on ? "已开启开机自启（任务计划，最高权限，不弹 UAC）。" : "已关闭开机自启。");
        }
        catch (Exception ex)
        {
            Say(ex.Message);
            AutostartSwitch.IsOn = !on;
        }
        finally
        {
            AutostartSwitch.IsEnabled = true;
        }
    }

    private void OnPopupsToggled(object sender, RoutedEventArgs e)
    {
        if (PopupsSwitch.IsOn == Settings.ReceivePopups) return; // initial load, not a user change
        _background.Change(Settings with { ReceivePopups = PopupsSwitch.IsOn });
    }

    private void OnPreviewToggled(object sender, RoutedEventArgs e)
    {
        if (PreviewSwitch.IsOn == Settings.WindowPreview) return; // initial load, not a user change
        _background.Change(Settings with { WindowPreview = PreviewSwitch.IsOn });
    }

    private void OnBackgroundClicksToggled(object sender, RoutedEventArgs e)
    {
        if (BackgroundClicksSwitch.IsOn == Settings.BackgroundClicks) return; // initial load, not a user change
        _background.Change(Settings with { BackgroundClicks = BackgroundClicksSwitch.IsOn });
    }

    private void OnDressMouseToggled(object sender, RoutedEventArgs e)
    {
        if (DressMouseSwitch.IsOn == Settings.DressMouse) return; // initial load, not a user change
        _background.Change(Settings with { DressMouse = DressMouseSwitch.IsOn });
    }

    private void OnBrowseToggled(object sender, RoutedEventArgs e)
    {
        if (BrowseSwitch.IsOn == Settings.BrowseFolders) return; // initial load, not a user change
        _background.Change(Settings with { BrowseFolders = BrowseSwitch.IsOn });
    }

    private void OnStartInTrayToggled(object sender, RoutedEventArgs e)
    {
        if (StartInTraySwitch.IsOn == Settings.StartInTray) return; // initial load, not a user change
        _background.Change(Settings with { StartInTray = StartInTraySwitch.IsOn });
    }

    private void OnSavePortClicked(object sender, RoutedEventArgs e)
    {
        if (double.IsNaN(PortBox.Value) || PortBox.Value % 1 != 0 || PortBox.Value is < 1 or > 65535)
        {
            Say("端口必须是 1 到 65535 之间的整数。");
            return;
        }
        _background.Change(Settings.WithPort((int)PortBox.Value));
        Say($"已保存端口 {Settings.Port}，重启 Mouse SAR 后生效。");
    }

    /// <summary>Shows the current PIN and a QR code holding this 电脑端's addresses, fingerprint and pairing token.</summary>
    private async void ShowPairingCode()
    {
        var code = _background.Session.CurrentPairingCode;
        PinText.Text = $"{code.Pin[..3]} {code.Pin[3..]}";
        var uri = PairingUri.Format(
            _background.Session.PcName, DiscoveryBroadcaster.LocalNetworks().Select(a => a.Address.ToString()),
            _background.Port, _background.Session.ServerFingerprint, code.Token);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(new MemoryStream(png).AsRandomAccessStream());
        PairingQr.Source = bitmap;
    }

    private void ShowStatus()
    {
        var devices = _background.Session.ConnectedDevices;
        StatusText.Text = devices.Count == 0 ? "正在运行，等待手机端连接" : $"已连接 {devices.Count} 台手机端";
        ConnectedList.Children.Clear();
        if (devices.Count == 0) ConnectedList.Children.Add(Caption("没有手机端连接。"));
        foreach (var device in devices)
            ConnectedList.Children.Add(DeviceRow(device.Name, null, "断开", () => _background.Session.Disconnect(device.Id)));
        ShowSendTargets(devices);
    }

    private void ShowPairedDevices()
    {
        PairedList.Children.Clear();
        var devices = _background.Session.PairedDevices;
        if (devices.Count == 0) PairedList.Children.Add(Caption("还没有配对的手机。"));
        foreach (var device in devices)
        {
            PairedList.Children.Add(DeviceRow(
                device.Name, Caption($"配对于 {device.PairedAt.ToLocalTime():yyyy-MM-dd HH:mm}"), "移除", () => ConfirmRemove(device)));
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
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) _background.Session.RemovePairedDevice(device.Fingerprint);
    }

    private static Grid DeviceRow(string name, TextBlock? detail, string? action, Action? onClick)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (detail is not null) text.Children.Add(detail);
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
        if (!_background.Hotkey.Register(hotkey))
        {
            Say($"{hotkey} 被其他程序占用，请换一个。");
            _background.Hotkey.Register(Settings.DisconnectHotkey());
            HotkeyBox.Text = Settings.DisconnectHotkey().ToString();
            return;
        }
        _background.Change(Settings with { DisconnectAllHotkey = hotkey.ToString() });
        _background.SettleNotice();
        _pendingHotkey = null;
        Say($"已保存：按 {hotkey} 断开所有手机端。");
    }

    private static IEnumerable<string> LocalIPv4Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .DefaultIfEmpty("未找到");
}
