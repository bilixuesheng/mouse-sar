using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>
/// 会话核心: tracks connected 手机端 and turns their protocol messages into desktop port actions.
/// Thread-safe: each connection may deliver messages from its own thread.
/// </summary>
public sealed class SessionCore(IDesktopPort desktop)
{
    private readonly Lock _lock = new();
    private int _connectedDeviceCount;

    /// <summary>Raised (on the calling thread) whenever <see cref="ConnectedDeviceCount"/> changes.</summary>
    public event Action? ConnectionsChanged;

    public int ConnectedDeviceCount
    {
        get { lock (_lock) return _connectedDeviceCount; }
    }

    /// <summary>Starts tracking a new transport connection; it counts as connected after a valid handshake.</summary>
    public DeviceConnection Accept() => new(this);

    internal void Handle(DeviceConnection device, Message message)
    {
        var countChanged = false;
        lock (_lock)
        {
            switch (message)
            {
                case Handshake h when !device.HandshakeDone:
                    if (h.Version != ProtocolCodec.CurrentVersion)
                        throw new ProtocolException($"Unsupported protocol version {h.Version}");
                    device.HandshakeDone = true;
                    _connectedDeviceCount++;
                    countChanged = true;
                    break;
                case not Handshake when !device.HandshakeDone:
                    throw new ProtocolException("Expected handshake first");
                case RelativeMove m:
                    desktop.MoveCursorBy(m.Dx, m.Dy);
                    break;
                case ButtonDown d:
                    desktop.PressButton(d.Button);
                    break;
                case ButtonUp u:
                    desktop.ReleaseButton(u.Button);
                    break;
                case Scroll sc:
                    desktop.ScrollWheel(sc.Dx, sc.Dy);
                    break;
                case Zoom z:
                    desktop.CtrlScrollWheel(z.Delta);
                    break;
                default:
                    throw new ProtocolException($"Unexpected message {message}");
            }
        }
        if (countChanged) ConnectionsChanged?.Invoke();
    }

    internal void Close(DeviceConnection device)
    {
        lock (_lock)
        {
            if (!device.HandshakeDone) return;
            device.HandshakeDone = false;
            _connectedDeviceCount--;
        }
        ConnectionsChanged?.Invoke();
    }
}

/// <summary>One 手机端 transport connection as seen by the session core.</summary>
public sealed class DeviceConnection
{
    private readonly SessionCore _session;

    internal DeviceConnection(SessionCore session) => _session = session;

    internal bool HandshakeDone { get; set; }

    /// <summary>Handles one message; throws <see cref="ProtocolException"/> when the connection should be dropped.</summary>
    public void Receive(Message message) => _session.Handle(this, message);

    public void Close() => _session.Close(this);
}
