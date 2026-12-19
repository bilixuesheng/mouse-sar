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
    private volatile bool _popupsEnabled = true;

    /// <summary>Raised (on the calling thread) whenever <see cref="ConnectedDeviceCount"/> changes.</summary>
    public event Action? ConnectionsChanged;

    public int ConnectedDeviceCount
    {
        get { lock (_lock) return _connectedDeviceCount; }
    }

    /// <summary>电脑端 setting: when off, 弹窗消息 are not shown and the sender gets <see cref="PopupRejected"/>.</summary>
    public bool PopupsEnabled
    {
        get => _popupsEnabled;
        set => _popupsEnabled = value;
    }

    /// <summary>Starts tracking a new transport connection; it counts as connected after a valid handshake.</summary>
    /// <param name="deviceName">How the 手机端 is shown to the user, e.g. on 弹窗消息.</param>
    /// <param name="send">Delivers a message back to this 手机端; must not block.</param>
    public DeviceConnection Accept(string deviceName = "手机端", Action<Message>? send = null) =>
        new(this, deviceName, send ?? (_ => { }));

    internal void Handle(DeviceConnection device, Message message)
    {
        var countChanged = false;
        Message? reply = null;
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
                case PopupMessage p when _popupsEnabled:
                    desktop.ShowPopup(device.Name, p);
                    break;
                case PopupMessage:
                    reply = new PopupRejected();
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
        if (reply is not null) device.Send(reply);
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

    internal DeviceConnection(SessionCore session, string name, Action<Message> send)
    {
        _session = session;
        Name = name;
        Send = send;
    }

    public string Name { get; }

    internal Action<Message> Send { get; }

    internal bool HandshakeDone { get; set; }

    /// <summary>Keys this device pressed and has not released yet, in press order.</summary>
    internal List<int> HeldKeys { get; } = [];

    /// <summary>Handles one message; throws <see cref="ProtocolException"/> when the connection should be dropped.</summary>
    public void Receive(Message message) => _session.Handle(this, message);

    public void Close() => _session.Close(this);
}
