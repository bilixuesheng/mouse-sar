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
                case TextInput t:
                    desktop.TypeText(t.Text);
                    break;
                case KeyDown k:
                    desktop.PressKey(k.Key);
                    if (!device.HeldKeys.Contains(k.Key)) device.HeldKeys.Add(k.Key);
                    break;
                case KeyUp k:
                    desktop.ReleaseKey(k.Key);
                    device.HeldKeys.Remove(k.Key);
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
            // A dropped 手机端 must not leave keys (e.g. a locked Ctrl) stuck down on the 电脑端.
            for (var i = device.HeldKeys.Count - 1; i >= 0; i--) desktop.ReleaseKey(device.HeldKeys[i]);
            device.HeldKeys.Clear();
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

    /// <summary>Keys this device pressed and has not released yet, in press order.</summary>
    internal List<int> HeldKeys { get; } = [];

    /// <summary>Handles one message; throws <see cref="ProtocolException"/> when the connection should be dropped.</summary>
    public void Receive(Message message) => _session.Handle(this, message);

    public void Close() => _session.Close(this);
}
