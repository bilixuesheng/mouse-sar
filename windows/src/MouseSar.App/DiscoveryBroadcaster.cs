using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MouseSar.Core.Protocol;

namespace MouseSar.App;

/// <summary>
/// 局域网广播: every two seconds sends an <see cref="Announce"/> frame to the limited broadcast address and to
/// each network's directed broadcast address, so 手机端 on any of this 电脑端's networks can find it.
/// </summary>
internal sealed class DiscoveryBroadcaster : IDisposable
{
    private readonly byte[] _datagram;
    private readonly UdpClient _udp = new(AddressFamily.InterNetwork) { EnableBroadcast = true };
    private readonly Timer _timer;
    private volatile IPEndPoint[] _targets = []; // looked up again only when the addresses change: it is a lot of work for every two seconds

    public DiscoveryBroadcaster(Announce announce)
    {
        _datagram = ProtocolCodec.Encode(announce);
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
        FindTargets();
        _timer = new Timer(_ => Broadcast(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    private void Broadcast()
    {
        foreach (var target in _targets)
        {
            try { _udp.Send(_datagram, target); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }
    }

    private void OnAddressChanged(object? sender, EventArgs e) => FindTargets();

    private void FindTargets()
    {
        try { _targets = [.. Targets().Select(address => new IPEndPoint(address, ProtocolCodec.DiscoveryPort))]; }
        catch (NetworkInformationException) { /* asked in the middle of a change: another one follows */ }
        // Without the limited broadcast at least, a 手机端 would never find this 电脑端.
        if (_targets.Length == 0) _targets = [new IPEndPoint(IPAddress.Broadcast, ProtocolCodec.DiscoveryPort)];
    }

    private static IEnumerable<IPAddress> Targets()
    {
        yield return IPAddress.Broadcast;
        foreach (var unicast in LocalNetworks())
        {
            var address = unicast.Address.GetAddressBytes();
            var mask = unicast.IPv4Mask.GetAddressBytes();
            if (mask.Length != 4) continue;
            var broadcast = new byte[4];
            for (var i = 0; i < 4; i++) broadcast[i] = (byte)(address[i] | ~mask[i]);
            yield return new IPAddress(broadcast);
        }
    }

    /// <summary>IPv4 addresses of this 电脑端's active, non-loopback networks.</summary>
    public static IEnumerable<UnicastIPAddressInformation> LocalNetworks() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address));

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        _timer.Dispose();
        _udp.Dispose();
    }
}
