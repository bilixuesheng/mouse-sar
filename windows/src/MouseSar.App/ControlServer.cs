using System.Net;
using System.Net.Sockets;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.App;

/// <summary>Plaintext TCP control connection listener (protocol v0). Each socket becomes one DeviceConnection.</summary>
internal sealed class ControlServer(SessionCore session, int port) : IDisposable
{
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
            _ = Task.Run(() => Serve(client));
        }
    }

    private void Serve(TcpClient client)
    {
        var stream = client.GetStream();
        var writeLock = new Lock();
        var device = session.Accept(
            (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "手机端",
            message =>
            {
                lock (writeLock)
                {
                    try { stream.Write(ProtocolCodec.Encode(message)); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                }
            });
        try
        {
            while (ProtocolCodec.ReadFrame(stream) is { } message)
                device.Receive(message);
        }
        catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or EndOfStreamException)
        {
            // Drop the connection; the 手机端 reconnects.
        }
        finally
        {
            device.Close();
            client.Dispose();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
