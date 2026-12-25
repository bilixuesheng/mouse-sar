using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using MouseSar.Core.Protocol;
using MouseSar.Core.Transfer;

/// <summary>A 手机端 that is already paired: the control connection, and the video connection while it casts.</summary>
internal sealed class Phone : IDisposable
{
    private readonly X509Certificate2 _identity;
    private readonly SslStream _control;
    private readonly BlockingCollection<Message> _heard = [];
    private readonly Timer _heartbeat;
    private SslStream? _video;
    private long _videoBytes;

    public Phone(X509Certificate2 identity)
    {
        _identity = identity;
        _control = Connect();
        Send(new Handshake(ProtocolCodec.CurrentVersion));
        new Thread(() =>
        {
            try
            {
                while (ProtocolCodec.ReadFrame(_control) is { } message) _heard.Add(message);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            _heard.CompleteAdding();
        }) { IsBackground = true }.Start();
        if (!Wait<Welcome>().Paired) throw new InvalidOperationException("The PC does not know this phone.");
        _heartbeat = new Timer(_ => { try { Send(new Heartbeat()); } catch (IOException) { } }, null, 2000, 2000);
    }

    public long VideoBytes => Interlocked.Read(ref _videoBytes);

    public void Send(Message message)
    {
        lock (_control) _control.Write(ProtocolCodec.Encode(message));
    }

    /// <summary>Casts the main display, as the app does with its default settings.</summary>
    public void StartCast()
    {
        Send(new RequestDisplays());
        var display = Wait<DisplayList>().Displays.OrderByDescending(d => d.Primary).First();
        Send(new StartCast(display.Id, 0, 0, 60));
        Wait<CastStarted>();
        var video = _video = Connect();
        video.Write(ProtocolCodec.Encode(new VideoHello()));
        new Thread(() =>
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (video.Read(buffer) is var read and > 0) Interlocked.Add(ref _videoBytes, read);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }) { IsBackground = true }.Start();
    }

    public void StopCast()
    {
        Send(new StopCast());
        _video?.Dispose();
    }

    /// <summary>What the PC said last: <see cref="FileDone"/>, or why it did not take the file.</summary>
    public Message? SendFile(string name, byte[] contents) => SendFile(name, contents.Length, new MemoryStream(contents));

    public Message? SendFile(string name, long size, Stream contents)
    {
        using var file = Connect();
        file.Write(ProtocolCodec.Encode(new SendFile(size, name)));
        if (ProtocolCodec.ReadFrame(file) is var first and not FileAccepted) return first;
        FileChunks.Send(contents, file, _ => { });
        return ProtocolCodec.ReadFrame(file);
    }

    private T Wait<T>() where T : Message
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            var message = _heard.Take(patience.Token);
            if (message is T wanted) return wanted;
            if (message is CastStopped or Disconnected) throw new InvalidOperationException($"The PC said {message}");
        }
    }

    private SslStream Connect()
    {
        var tls = new SslStream(new TcpClient("127.0.0.1", ProtocolCodec.DefaultPort) { NoDelay = true }.GetStream());
        tls.AuthenticateAsClient(new SslClientAuthenticationOptions
        {
            TargetHost = "Mouse SAR", ClientCertificates = [_identity], EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
            RemoteCertificateValidationCallback = (_, _, _, _) => true, // the PC on this very machine
            LocalCertificateSelectionCallback = (_, _, _, _, _) => _identity,
        });
        return tls;
    }

    public void Dispose()
    {
        _heartbeat.Dispose();
        _video?.Dispose();
        _control.Dispose();
    }
}
