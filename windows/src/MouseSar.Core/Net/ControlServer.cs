using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;

namespace MouseSar.Core.Net;

/// <summary>
/// TLS control connection listener. Both sides present self-signed certificates; the 会话核心 decides what a
/// 手机端 may do from its certificate fingerprint. Each socket becomes one DeviceConnection.
/// </summary>
/// <param name="hurry">Told about sockets whose data must not wait behind other traffic: control and video, not files.</param>
public sealed class ControlServer(
    SessionCore session, IScreenCastPort cast, X509Certificate2 certificate, int port, ITransferPort? transfers = null,
    Action<Socket>? hurry = null) : IDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The 手机端 sends a 心跳 every 5 s; this long without any data means the link is dead.</summary>
    private const int ReadTimeoutMillis = 15_000;

    /// <summary>A file that does not move at all for this long has broken off.</summary>
    private const int FileTimeoutMillis = 30_000;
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

        // It mostly waits for the 手机端 from here on: on a thread of its own, as a few of them would use up those that
        // everything else shares. Ahead of others, so the cursor moves on while this PC is busy.
        var over = new TaskCompletionSource();
        new Thread(() =>
        {
            try { Serve(client, tls); }
            finally { over.SetResult(); }
        }) { IsBackground = true, Name = "Mouse SAR connection", Priority = ThreadPriority.Highest }.Start();
        await over.Task;
    }

    private void Serve(TcpClient client, SslStream tls)
    {
        var fingerprint = tls.RemoteCertificate is { } remote ? PairingCrypto.Fingerprint(remote.GetRawCertData()) : null;
        tls.ReadTimeout = ReadTimeoutMillis;

        // A 投屏 video connection starts with a VideoHello instead of a handshake, a file connection with what it is about.
        Message? first;
        try { first = ProtocolCodec.ReadFrame(tls); }
        catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or EndOfStreamException) { return; }
        if (first is VideoHello)
        {
            tls.ReadTimeout = Timeout.Infinite;
            hurry?.Invoke(client.Client);
            if (session.AuthorizeVideo(fingerprint) is { } deviceId) cast.ServeVideo(deviceId, tls);
            return;
        }

        if (first is SendFile or FetchFile or FetchPath or ListFolder)
        {
            Thread.CurrentThread.Priority = ThreadPriority.Normal;
            tls.ReadTimeout = tls.WriteTimeout = FileTimeoutMillis;
            if (session.AuthorizeTransfer(fingerprint) is { } device) transfers?.Serve(device, first, tls, client.Dispose);
            return;
        }

        hurry?.Invoke(client.Client);
        var writeLock = new Lock();
        var connection = session.Accept(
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
            if (first is not null) connection.Receive(first);
            while (ProtocolCodec.ReadFrame(tls) is { } message)
                connection.Receive(message);
        }
        catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or EndOfStreamException)
        {
            // Drop the connection; the 手机端 reconnects.
        }
        finally
        {
            connection.Close();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
