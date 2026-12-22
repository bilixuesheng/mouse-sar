using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Net;

/// <summary>
/// TLS control connection listener. Both sides present self-signed certificates; the 会话核心 decides what a
/// 手机端 may do from its certificate fingerprint. Each socket becomes one DeviceConnection.
/// </summary>
public sealed class ControlServer(SessionCore session, IScreenCastPort cast, X509Certificate2 certificate, int port) : IDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The 手机端 sends a 心跳 every 5 s; this long without any data means the link is dead.</summary>
    private const int ReadTimeoutMillis = 15_000;
    private readonly TcpListener _listener = new(IPAddress.Any, port);
    private readonly CancellationTokenSource _cts = new();

    public void Start()
    {
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            client.NoDelay = true;
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        // Any client certificate is accepted here: trust is the 会话核心's call, by fingerprint.
        await using var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, _, _, _) => true);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            timeout.CancelAfter(HandshakeTimeout);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, timeout.Token);
        }
        catch (Exception e) when (e is AuthenticationException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        var fingerprint = tls.RemoteCertificate is { } remote ? PairingCrypto.Fingerprint(remote.GetRawCertData()) : null;
        tls.ReadTimeout = ReadTimeoutMillis;

        // A 投屏 video connection starts with a VideoHello instead of a handshake.
        Message? first;
        try { first = ProtocolCodec.ReadFrame(tls); }
        catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or EndOfStreamException) { return; }
        if (first is VideoHello)
        {
            tls.ReadTimeout = Timeout.Infinite;
            if (session.AuthorizeVideo(fingerprint) is { } deviceId) cast.ServeVideo(deviceId, tls);
            return;
        }

        var writeLock = new Lock();
        var device = session.Accept(
            fingerprint,
            message =>
            {
                lock (writeLock)
                {
                    try { tls.Write(ProtocolCodec.Encode(message)); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
                }
            },
            // Kicked by the 会话核心 (断开, 一键断开, 移除): closing the socket ends the read loop below.
            () => client.Dispose());
        try
        {
            if (first is not null) device.Receive(first);
            while (ProtocolCodec.ReadFrame(tls) is { } message)
                device.Receive(message);
        }
        catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or EndOfStreamException)
        {
            // Drop the connection; the 手机端 reconnects.
        }
        finally
        {
            device.Close();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
