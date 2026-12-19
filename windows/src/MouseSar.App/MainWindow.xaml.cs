using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.UI.Xaml;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.App;

public sealed partial class MainWindow : Window
{
    private readonly SessionCore _session;
    private readonly ControlServer _server;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(480, 400));
        _session = new SessionCore(new Win32DesktopPort(DispatcherQueue));
        PopupsToggle.Toggled += (_, _) => _session.PopupsEnabled = PopupsToggle.IsOn;

        AddressText.Text = $"本机 IP：{string.Join("、", LocalIPv4Addresses())}\n端口：{ProtocolCodec.DefaultPort}";
        _session.ConnectionsChanged += () => DispatcherQueue.TryEnqueue(ShowStatus);
        ShowStatus();

        _server = new ControlServer(_session, ProtocolCodec.DefaultPort);
        _server.Start();
        Closed += (_, _) => _server.Dispose();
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
