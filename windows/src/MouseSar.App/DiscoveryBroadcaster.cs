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

    public DiscoveryBroadcaster(Announce announce)
    {
        _datagram = ProtocolCodec.Encode(announce);
        _timer = new Timer(_ => Broadcast(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    private void Broadcast()
    {
        foreach (var target in Targets())
        {
            try { _udp.Send(_datagram, new IPEndPoint(target, ProtocolCodec.DiscoveryPort)); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }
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
        _timer.Dispose();
        _udp.Dispose();
    }
}
