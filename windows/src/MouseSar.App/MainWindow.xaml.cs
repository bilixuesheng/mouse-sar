using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using Microsoft.UI.Xaml;
using MouseSar.Core.Session;
using MouseSar.Core.Settings;

namespace MouseSar.App;

public sealed partial class MainWindow : Window
{
    private static readonly string SettingsPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseSar", "settings.json");

    private readonly SessionCore _session;
    private readonly ControlServer _server;
    private readonly TrayIcon _tray;
    private readonly Autostart _autostart =
        new(new SchtasksAutostartPort(), Environment.ProcessPath!, WindowsIdentity.GetCurrent().Name);
    private PcSettings _settings = PcSettings.Load(SettingsPath);
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(480, 920));
        _session = new SessionCore(new Win32DesktopPort(DispatcherQueue)) { PopupsEnabled = _settings.ReceivePopups };
        PopupsSwitch.IsOn = _settings.ReceivePopups;

        AddressText.Text = $"本机 IP：{string.Join("、", LocalIPv4Addresses())}\n端口：{_settings.Port}";
        PortBox.Value = _settings.Port;
        _session.ConnectionsChanged += () => DispatcherQueue.TryEnqueue(ShowStatus);
        ShowStatus();

        _server = new ControlServer(_session, _settings.Port);
        try { _server.Start(); }
        catch (SocketException) { SettingsHint.Text = $"端口 {_settings.Port} 被占用，请换一个端口并重启 Mouse SAR。"; }

        _tray = new TrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), "Mouse SAR", ShowMainWindow, ExitApp);
        // 关闭主窗口只是缩到托盘；只有托盘菜单的“退出”真正退出。
        AppWindow.Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true;
            AppWindow.Hide();
        };
        Closed += (_, _) =>
        {
            _tray.Dispose();
            _server.Dispose();
        };

        _ = LoadAutostartAsync();
        InitUpdate();
    }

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

    private void ShowStatus()
    {
        var count = _session.ConnectedDeviceCount;
        StatusText.Text = count == 0 ? "等待手机端连接…" : $"已连接（{count} 台手机端）";
    }

    private static IEnumerable<string> LocalIPv4Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .DefaultIfEmpty("未找到");
}
