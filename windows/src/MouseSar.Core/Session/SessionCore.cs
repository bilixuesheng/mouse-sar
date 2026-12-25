using System.Security.Cryptography;
using MouseSar.Core.Cast;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Transfer;

namespace MouseSar.Core.Session;

/// <summary>Everything the 会话核心 needs from its host besides the 桌面端口.</summary>
public sealed class SessionOptions
{
    /// <summary>How 手机端 see this 电脑端.</summary>
    public string PcName { get; init; } = "电脑端";

    /// <summary>SHA-256 fingerprint (lowercase hex) of this 电脑端's TLS certificate; pairing proofs are bound to it.</summary>
    public string ServerFingerprint { get; init; } = new('0', 64);

    public IPairedDeviceStore PairedDeviceStore { get; init; } = new InMemoryPairedDeviceStore();

    /// <summary>Source of PINs and QR tokens; tests make it deterministic.</summary>
    public Func<int, byte[]> RandomBytes { get; init; } = RandomNumberGenerator.GetBytes;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Monotonic time for 独立光标 animations; tests use a fake clock.</summary>
    public Func<TimeSpan> Clock { get; init; } = DefaultClock;

    private static readonly System.Diagnostics.Stopwatch Stopwatch = System.Diagnostics.Stopwatch.StartNew();

    private static TimeSpan DefaultClock() => Stopwatch.Elapsed;

    /// <summary>投屏; null when this 电脑端 cannot cast.</summary>
    public IScreenCastPort? ScreenCast { get; init; }

    /// <summary>
    /// Whether the renderer can keep a 独立光标 out of a 投屏 of the whole display (<see cref="CursorVisual.LeftOut"/>);
    /// without it a 手机端 can only draw its own when it controls a window.
    /// </summary>
    public bool CursorsCanBeLeftOut { get; init; }

    /// <summary>单独控制窗口; null when this 电脑端 cannot do it.</summary>
    public IWindowPort? Windows { get; init; }

    /// <summary>剪贴板互传 and 文件互传; null when this 电脑端 offers neither.</summary>
    public ITransferPort? Transfers { get; init; }
}

/// <summary>The PIN and QR token a new 手机端 must prove it knows to pair. Both change after every pairing.</summary>
public sealed record PairingCode(string Pin, string Token);

/// <summary>A paired 手机端 that is connected right now. <see cref="Id"/> is unique for the life of the process.</summary>
public sealed record ConnectedDevice(int Id, string Name, string Fingerprint);

/// <summary>
/// 会话核心: pairs 手机端, tracks connected ones and turns their protocol messages into desktop port actions.
/// Thread-safe: each connection may deliver messages from its own thread.
/// </summary>
/// <remarks>
/// A connection must handshake first. A paired 手机端 (its certificate fingerprint is in the paired list) is then
/// ready for input. Any other 手机端 may only send a <see cref="PairRequest"/>: a correct QR token pairs it at
/// once (scanning the code on this screen is the confirmation); a correct PIN asks the user to allow it.
/// Input from a 手机端 that is not paired drops the connection.
/// </remarks>
public sealed partial class SessionCore
{
    /// <summary>Wrong codes allowed before the PIN and token are replaced, so they cannot be guessed.</summary>
    public const int MaxWrongCodes = 5;

    private const int MaxDeviceNameLength = 64;

    private readonly IDesktopPort _desktop;
    private readonly SessionOptions _options;
    private readonly Lock _lock = new();
    private readonly List<PairedDevice> _paired;
    private readonly List<DeviceConnection> _ready = [];
    private readonly List<DeviceConnection> _all = [];
    private readonly Dictionary<(int Device, int Contact), TouchPoint> _touches = [];
    private readonly CursorField _cursors;
    private const int MaxTouchPointers = 10;
    private int _wrongCodes;
    private PairingCode _code;
    private volatile bool _popupsEnabled = true;

    public SessionCore(IDesktopPort desktop, SessionOptions? options = null)
    {
        _desktop = desktop;
        _options = options ?? new SessionOptions();
        _cursors = new CursorField(desktop, _options.Clock);
        _paired = [.. _options.PairedDeviceStore.Load()];
        _code = NewCode();
        if (_options.ScreenCast is { } cast) cast.CastFailed += OnCastFailed;
        if (_options.Transfers is { } transfers) transfers.Outgoing += SendTo;
        if (_options.Windows is { } windows) windows.InputIgnored += OnInputIgnored;
    }

    /// <summary>Raised (on the calling thread) whenever <see cref="ConnectedDeviceCount"/> changes.</summary>
    public event Action? ConnectionsChanged;

    /// <summary>Raised (on the calling thread) whenever <see cref="CurrentPairingCode"/> changes.</summary>
    public event Action? PairingCodeChanged;

    /// <summary>Raised (on the calling thread) whenever <see cref="PairedDevices"/> changes.</summary>
    public event Action? PairedDevicesChanged;

    /// <summary>
    /// Raised when a 手机端 that has a 独立光标 sent something: what <see cref="CursorFrame"/> returns may start to change,
    /// however long it has been the same.
    /// </summary>
    public event Action? CursorsStirred;

    public int ConnectedDeviceCount
    {
        get { lock (_lock) return _ready.Count; }
    }

    /// <summary>Paired 手机端 connected right now, in connection order.</summary>
    public IReadOnlyList<ConnectedDevice> ConnectedDevices
    {
        get { lock (_lock) return [.. _ready.Select(Shown)]; }
    }

    public PairingCode CurrentPairingCode
    {
        get { lock (_lock) return _code; }
    }

    public IReadOnlyList<PairedDevice> PairedDevices
    {
        get { lock (_lock) return [.. _paired]; }
    }

    public string PcName => _options.PcName;

    public string ServerFingerprint => _options.ServerFingerprint;

    /// <summary>电脑端 setting: when off, 弹窗消息 are not shown and the sender gets <see cref="PopupRejected"/>.</summary>
    public bool PopupsEnabled
    {
        get => _popupsEnabled;
        set => _popupsEnabled = value;
    }

    /// <summary>Starts tracking a new transport connection; it counts as connected once it is paired and handshaken.</summary>
    /// <param name="clientFingerprint">SHA-256 of the 手机端's TLS client certificate (lowercase hex); null if it sent none.</param>
    /// <param name="send">Delivers a message back to this 手机端; must not block.</param>
    /// <param name="drop">Closes the transport connection; the session core calls it to kick a 手机端. Must not block.</param>
    public DeviceConnection Accept(string? clientFingerprint, Action<Message>? send = null, Action? drop = null) =>
        new(this, clientFingerprint, send ?? (_ => { }), drop ?? (() => { }));

    /// <summary>Disconnects one connected 手机端; it may reconnect on its own.</summary>
    public void Disconnect(int deviceId)
    {
        DeviceConnection? device;
        lock (_lock) device = _ready.Find(d => d.Id == deviceId);
        if (device is not null) Kick(device, DisconnectReason.ByUser);
    }

    /// <summary>
    /// 一键断开: drops every 手机端 connection at once, releasing any keys and buttons they hold, and ignores
    /// whatever input they still had in flight.
    /// </summary>
    public void DisconnectAll()
    {
        List<DeviceConnection> all;
        lock (_lock) all = [.. _all];
        foreach (var device in all) Kick(device, DisconnectReason.All);
    }

    /// <summary>Forgets a paired 手机端 and drops it if connected: it has to pair again to get back in.</summary>
    public void RemovePairedDevice(string fingerprint)
    {
        List<DeviceConnection> connected;
        lock (_lock)
        {
            if (_paired.RemoveAll(p => p.Fingerprint == fingerprint) == 0) return;
            _options.PairedDeviceStore.Save([.. _paired]);
            connected = [.. _all.Where(d => d.Fingerprint == fingerprint)];
        }
        PairedDevicesChanged?.Invoke();
        foreach (var device in connected) Kick(device, DisconnectReason.Removed);
    }

    private void Kick(DeviceConnection device, DisconnectReason reason)
    {
        Close(device);
        device.Send(new Disconnected(reason));
        device.Drop();
    }

    internal void Handle(DeviceConnection device, Message message)
    {
        var events = new Events();
        Message? reply = null;
        string? askToPair = null;
        ConnectedDevice? transferFrom = null;
        bool stirs;
        // Looking at every window takes a while: not under the lock.
        var windows = message is RequestWindows && device.State == DeviceState.Ready ? _options.Windows?.GetWindows() ?? [] : null;
        lock (_lock)
        {
            KeepInFront(device, message);
            if (message is RelativeMove) device.Moves = (device.Moves + 1) & ushort.MaxValue;
            switch (message)
            {
                case Handshake h when device.State == DeviceState.New:
                    if (h.Version != ProtocolCodec.CurrentVersion)
                        throw new ProtocolException($"Unsupported protocol version {h.Version}");
                    var paired = FindPaired(device.Fingerprint);
                    if (paired is not null)
                    {
                        device.Name = paired.Name;
                        MakeReady(device, ref events);
                    }
                    else
                    {
                        device.State = DeviceState.Unpaired;
                    }
                    reply = new Welcome(paired is not null, _options.PcName);
                    break;
                case not Handshake when device.State == DeviceState.New:
                    throw new ProtocolException("Expected handshake first");
                case not Handshake when device.State == DeviceState.Closed:
                    throw new ProtocolException("Connection closed");
                case Heartbeat:
                    reply = new Heartbeat();
                    break;
                case PairRequest r when device.State == DeviceState.Unpaired:
                    reply = HandlePairRequest(device, r, ref events, out askToPair);
                    break;
                case PairRequest:
                    throw new ProtocolException("Unexpected pair request");
                case not Handshake when device.State != DeviceState.Ready:
                    throw new ProtocolException("This device is not paired");
                case UnknownMessage:
                    break; // from a newer 手机端
                case MovedAt m:
                    device.MovedAt = m.Millis;
                    break;
                case Ping p:
                    reply = new Pong(p.Id);
                    break;
                case ClipboardText or RequestClipboard or SetClipboardSync:
                    transferFrom = Shown(device);
                    break;
                case SetCursorMode m:
                    device.OwnCursor = m.Mode == CursorMode.Independent;
                    if (device.Window is not null) break; // on a controlled window it always has its own
                    LetGoOfPointed(device);
                    if (device.OwnCursor) _cursors.Add(device.Id, device.Name, device.Appearance, device.Label);
                    else _cursors.Remove(device.Id);
                    break;
                case SetDeviceName n:
                    Rename(device, CleanName(n.Name), ref events);
                    break;
                case CursorAppearance a:
                    device.Appearance = a;
                    _cursors.SetAppearance(device.Id, a);
                    break;
                case CursorLabel l:
                    device.Label = l;
                    _cursors.SetLabel(device.Id, l);
                    break;
                case RequestWindows:
                    reply = new WindowList(windows ?? []);
                    break;
                case StartWindowCast c:
                    reply = StartWindow(device, c, ref events);
                    break;
                case SetWindowInFront f:
                    PutInFront(device, f.On);
                    break;
                case not null when device.Window is { InFront: false } w && InBackground(device, w, message):
                    break;
                case not null when _backgroundClicks && device.Window is null && _cursors.Has(device.Id) && WhereItPoints(device, message):
                    break;
                case RelativeMove m when _cursors.Has(device.Id):
                    _cursors.MoveBy(device.Id, m.Dx, m.Dy, device.MovedAt);
                    break;
                case ButtonDown d when _cursors.Has(device.Id):
                    _cursors.Press(device.Id, d.Button);
                    break;
                case ButtonUp u when _cursors.Has(device.Id):
                    _cursors.Release(device.Id, u.Button);
                    break;
                case Scroll sc when _cursors.Has(device.Id):
                    _cursors.Wheel(device.Id, () => _desktop.ScrollWheel(sc.Dx, sc.Dy));
                    break;
                case Zoom z when _cursors.Has(device.Id):
                    _cursors.Wheel(device.Id, () => _desktop.CtrlScrollWheel(z.Delta));
                    break;
                case RelativeMove m:
                    _desktop.MoveCursorBy(m.Dx, m.Dy);
                    _systemCursorMoved = _options.Clock();
                    break;
                case ButtonDown d:
                    _desktop.PressButton(d.Button);
                    if (!device.HeldButtons.Contains(d.Button)) device.HeldButtons.Add(d.Button);
                    break;
                case ButtonUp u:
                    _desktop.ReleaseButton(u.Button);
                    device.HeldButtons.Remove(u.Button);
                    break;
                case TextInput t:
                    _desktop.TypeText(t.Text);
                    break;
                case KeyDown k:
                    _desktop.PressKey(k.Key);
                    if (!device.HeldKeys.Contains(k.Key)) device.HeldKeys.Add(k.Key);
                    break;
                case KeyUp k:
                    _desktop.ReleaseKey(k.Key);
                    device.HeldKeys.Remove(k.Key);
                    break;
                case PopupMessage p when _popupsEnabled:
                    _desktop.ShowPopup(device.Name, p);
                    break;
                case PopupMessage:
                    reply = new PopupRejected();
                    break;
                case RequestDisplays:
                    reply = new DisplayList([.. (_options.ScreenCast?.GetDisplays() ?? []).Select(d => d.Info)]);
                    break;
                case TouchFrame t:
                    Touch(device, t);
                    break;
                case StartCast c:
                    LeaveWindow(device, ref events);
                    reply = StartCast(device, c);
                    break;
                case FollowCursor f:
                    device.FollowsCursor = f.On;
                    device.LastPosition = null;
                    break;
                case DrawOwnCursor d:
                    device.DrawsOwnCursor = d.On;
                    device.LastOwnCursor = null;
                    break;
                case DrawSystemCursor d:
                    device.DrawsSystemCursor = d.On;
                    // It may have forgotten the looks since the last cast.
                    device.LastSystemCursor = null;
                    device.SystemCursors.Clear();
                    break;
                case StopCast:
                    if (device.Casting) _options.ScreenCast?.StopCast(device.Id);
                    device.Casting = false;
                    LeaveWindow(device, ref events);
                    break;
                case Scroll sc:
                    _desktop.ScrollWheel(sc.Dx, sc.Dy);
                    break;
                case Zoom z:
                    _desktop.CtrlScrollWheel(z.Delta);
                    break;
                default:
                    throw new ProtocolException($"Unexpected message {message}");
            }
            if (message is RelativeMove) device.MovedAt = null;
            if (message is not (RelativeMove or MovedAt or Heartbeat or Ping)) DecideSystemCursor(device);
            stirs = _cursors.Has(device.Id) && message is not (MovedAt or Heartbeat or Ping);
        }
        if (stirs) CursorsStirred?.Invoke();
        if (reply is not null) device.Send(reply);
        if (transferFrom is not null) _options.Transfers?.Handle(transferFrom, message);
        if (askToPair is not null) _desktop.AskToPair(askToPair, allowed => Decide(device, allowed));
        events.Raise(this);
    }

    private void SendTo(int deviceId, Message message)
    {
        DeviceConnection? device;
        lock (_lock) device = _ready.Find(d => d.Id == deviceId);
        device?.Send(message);
    }

    private static ConnectedDevice Shown(DeviceConnection device) => new(device.Id, device.Name, device.Fingerprint!);

    private Message StartCast(DeviceConnection device, StartCast request)
    {
        if (_options.ScreenCast is not { } cast) return new CastStopped("这台电脑不支持投屏");
        var found = cast.GetDisplays().FirstOrDefault(d => d.Info.Id == request.DisplayId);
        if (found?.Info is not { } display) return new CastStopped("找不到这块显示器，可能已经拔掉了");
        if (request.Fps is < 1 or > 120) throw new ProtocolException($"Bad frame rate {request.Fps}");
        cast.StartCast(device.Id, new DisplayTarget(display), new CastSettings(request.MaxHeight, request.BitrateKbps, request.Fps));
        device.Casting = true;
        device.CastArea = AreaOf(found);
        device.LastPosition = null;
        return new CastStarted(display.Id, display.Width, display.Height);
    }

    /// <summary>A cast broke down on this side: the 手机端 shows the reason instead of a black picture.</summary>
    private void OnCastFailed(int deviceId, string reason)
    {
        var events = new Events();
        DeviceConnection? device;
        lock (_lock)
        {
            device = _ready.Find(d => d.Id == deviceId);
            if (device is null) return;
            device.Casting = false;
            LeaveWindow(device, ref events);
            DecideSystemCursor(device);
        }
        device.Send(new CastStopped(reason));
        events.Raise(this);
    }

    private static WindowPlace AreaOf(CastDisplay display) =>
        new(display.Left, display.Top, display.Info.Width, display.Info.Height, Minimized: false);

    /// <summary>
    /// 触屏输入: maps the 手机端's contacts onto the display (or the controlled window, in front) and injects one frame holding every contact touching
    /// now, this device's and other devices'. Each finger gets a pointer id no other finger is using.
    /// </summary>
    private void Touch(DeviceConnection device, TouchFrame frame)
    {
        var area = device.Window?.Place
            ?? (_options.ScreenCast?.GetDisplays().FirstOrDefault(d => d.Info.Id == frame.DisplayId) is { } display ? AreaOf(display) : null);
        if (area is null) return;
        var points = new List<TouchPoint>();
        foreach (var contact in frame.Contacts)
        {
            var key = (device.Id, contact.Id);
            var known = _touches.TryGetValue(key, out var touch);
            if (!known && contact.Phase != TouchPhase.Down) continue; // a finger we never saw land
            if (!known)
            {
                var free = Enumerable.Range(0, MaxTouchPointers).Where(id => _touches.Values.All(t => t.PointerId != id)).ToList();
                if (free.Count == 0) continue;
                touch = new TouchPoint(free[0], TouchPhase.Down, 0, 0);
            }
            var x = area.Left + (int)Math.Round(contact.X / 65535.0 * (area.Width - 1));
            var y = area.Top + (int)Math.Round(contact.Y / 65535.0 * (area.Height - 1));
            var phase = known && contact.Phase == TouchPhase.Down ? TouchPhase.Move : contact.Phase;
            var point = new TouchPoint(touch!.PointerId, phase, x, y);
            points.Add(point);
            // An 独立光标 flies to where a finger lands (the touch itself does not wait for it), then goes along with it.
            if (phase == TouchPhase.Down)
            {
                device.CursorFinger = contact.Id;
                _cursors.FlyTo(device.Id, x, y);
            }
            else if (contact.Id == device.CursorFinger)
            {
                _cursors.FollowTo(device.Id, x, y);
            }
            if (_cursors.Has(device.Id)) _cursors.Touching(point.PointerId, x, y);
            if (phase == TouchPhase.Up)
            {
                _touches.Remove(key);
                _cursors.Lifted(point.PointerId);
            }
            else _touches[key] = point with { Phase = TouchPhase.Move };
        }
        if (points.Count == 0) return;
        // Windows wants every contact in each frame: add the fingers that did not change.
        var changed = points.Select(p => p.PointerId).ToHashSet();
        points.AddRange(_touches.Values.Where(t => !changed.Contains(t.PointerId)));
        _desktop.InjectTouch(points);
    }

    /// <summary>Lifts every finger a departing device still has down.</summary>
    private void LiftTouches(DeviceConnection device)
    {
        var mine = _touches.Where(t => t.Key.Device == device.Id).ToList();
        if (mine.Count == 0) return;
        foreach (var t in mine)
        {
            _touches.Remove(t.Key);
            _cursors.Lifted(t.Value.PointerId);
        }
        _desktop.InjectTouch([.. mine.Select(t => t.Value with { Phase = TouchPhase.Up }), .. _touches.Values]);
    }

    /// <summary>What to draw for every 独立光标 right now (positions mid-animation included).</summary>
    public IReadOnlyList<CursorVisual> CursorFrame()
    {
        lock (_lock)
        {
            var frame = _cursors.Frame();
            if (!_ready.Exists(d => d.DrawsOwnCursor)) return frame;
            return [.. frame.Select(v => _ready.Find(d => d.Id == v.DeviceId) is { } device && LeavesOut(device) ? v with { LeftOut = true } : v)];
        }
    }

    /// <summary>
    /// Whether this 手机端's 独立光标 stays out of the picture because it draws it itself. Not while somebody else
    /// watches the same: they would not see it at all.
    /// </summary>
    private bool LeavesOut(DeviceConnection device) =>
        device is { DrawsOwnCursor: true, Casting: true } && _cursors.Has(device.Id)
        && (device.Window is not null || _options.CursorsCanBeLeftOut)
        && !_ready.Exists(d => d != device && d.Casting && d.Window?.Id == device.Window?.Id);

    private OwnCursor OwnCursorOf(DeviceConnection device, WindowPlace area)
    {
        var nothing = new OwnCursor(0, 0, Pixels(area.Width), Pixels(area.Height), 0, OwnCursor.NothingToDraw);
        if (!LeavesOut(device) || _cursors.Position(device.Id) is not var (x, y) || !area.Contains(x, y)) return nothing;
        return nothing with { X = Pixels(x - area.Left), Y = Pixels(y - area.Top), Moves = device.Moves, Style = (int)_cursors.Style(device.Id) };
    }

    /// <summary>
    /// Whether this 手机端 draws the system cursor itself, which is then not in its picture: in 接管光标, when it asked to.
    /// Call whenever that may have changed, with the lock held.
    /// </summary>
    private void DecideSystemCursor(DeviceConnection device)
    {
        var leftOut = device is { DrawsSystemCursor: true, Casting: true, Window: null } && !_cursors.Has(device.Id);
        if (leftOut == device.SystemCursorLeftOut) return;
        device.SystemCursorLeftOut = leftOut;
        _options.ScreenCast?.ShowSystemCursor(device.Id, !leftOut);
    }

    private SystemCursorAt SystemCursorOf(DeviceConnection device, WindowPlace area, SystemCursorPicture? picture, ref List<(DeviceConnection, Message)>? news)
    {
        var nothing = new SystemCursorAt(0, 0, Pixels(area.Width), Pixels(area.Height), 0, 0);
        var (x, y) = _desktop.GetCursorPosition();
        if (picture is null || !device.SystemCursorLeftOut || !area.Contains(x, y)) return nothing;
        var known = device.SystemCursors.Find(c => c.Picture == picture);
        if (known.Picture is null)
        {
            // The 手机端 forgets the oldest at the same time.
            if (device.SystemCursors.Count == SystemCursorShape.Kept) device.SystemCursors.RemoveAt(0);
            device.LastShape = device.LastShape % ushort.MaxValue + 1;
            device.SystemCursors.Add(known = (picture, device.LastShape));
            (news ??= []).Add((device, picture.As(known.Id)));
        }
        return nothing with { X = Pixels(x - area.Left), Y = Pixels(y - area.Top), Moves = device.Moves, Shape = known.Id };
    }

    private static int Pixels(double value) => (int)Math.Clamp(Math.Round(value), 0, ushort.MaxValue);

    /// <summary>
    /// Windows moves its cursor a moment after it is told to. A report in between would count a move that is not in the
    /// position yet, and the cursor on the 手机端 would twitch: waits for a gap between two moves, if there is one soon.
    /// </summary>
    private void AwaitSystemCursor()
    {
        for (var tries = 0; tries < 5; tries++)
        {
            lock (_lock)
            {
                if (_options.Clock() - _systemCursorMoved >= SystemCursorSettles || !_ready.Exists(d => d.SystemCursorLeftOut)) return;
            }
            Thread.Sleep(1);
        }
    }

    private static readonly TimeSpan SystemCursorSettles = TimeSpan.FromMilliseconds(2);
    private TimeSpan _systemCursorMoved = -SystemCursorSettles;

    /// <summary>
    /// Tells every 手机端 that follows or draws its cursor where that is now, if it has moved, and brings the system
    /// cursor back from a touch. Call about 30 times a second: the 手机端 smooths the way between.
    /// </summary>
    public void ReportCursors()
    {
        WatchWindows();
        List<(DeviceConnection Device, Message News)>? news = null;
        bool drawn;
        lock (_lock) drawn = _ready.Exists(d => d.SystemCursorLeftOut);
        // Not under the lock: a new one takes a moment to copy.
        var picture = drawn ? _desktop.GetSystemCursorPicture() : null;
        if (drawn) AwaitSystemCursor();
        lock (_lock)
        {
            _cursors.BringMouseBack();
            foreach (var device in _ready)
            {
                if (!device.Casting || device.CastArea is not { } area) continue;
                if (device.DrawsOwnCursor && OwnCursorOf(device, area) is var own && own != device.LastOwnCursor)
                {
                    device.LastOwnCursor = own;
                    (news ??= []).Add((device, own));
                }
                if (device.DrawsSystemCursor && SystemCursorOf(device, area, picture, ref news) is var system && system != device.LastSystemCursor)
                {
                    device.LastSystemCursor = system;
                    (news ??= []).Add((device, system));
                }
                if (!device.FollowsCursor) continue;
                var (x, y) = _cursors.Position(device.Id) ?? _desktop.GetCursorPosition();
                var position = new CursorPosition(Fraction(x - area.Left, area.Width), Fraction(y - area.Top, area.Height));
                if (position == device.LastPosition) continue;
                device.LastPosition = position;
                (news ??= []).Add((device, position));
            }
        }
        foreach (var (device, message) in news ?? []) device.Send(message);

        // On another display: the nearest edge of this one.
        static int Fraction(double at, int size) => (int)Math.Round(Math.Clamp(at / Math.Max(1, size - 1), 0, 1) * 65535);
    }

    /// <summary>
    /// Works out the style under 独立光标 that came to rest. Call a few times a second, off the UI thread. The (slow)
    /// inference runs outside the lock, so input is never held up by it.
    /// </summary>
    public void InferCursorStyles()
    {
        IReadOnlyList<(int DeviceId, uint Window, double X, double Y)> todo;
        lock (_lock) todo = _cursors.StylesToInfer();
        foreach (var (deviceId, window, x, y) in todo)
        {
            var (atX, atY) = ((int)Math.Round(x), (int)Math.Round(y));
            var style = window != 0 && _options.Windows is { } windows ? windows.InferCursorStyle(window, atX, atY) : _desktop.InferCursorStyle(atX, atY);
            lock (_lock) _cursors.ApplyInferredStyle(deviceId, x, y, style);
        }
    }

    /// <summary>
    /// Whose 投屏 a new video connection belongs to: the connected, paired 手机端 with this certificate that has
    /// started a cast. Null means the video connection must be closed.
    /// </summary>
    public int? AuthorizeVideo(string? fingerprint)
    {
        if (fingerprint is null) return null;
        lock (_lock) return _ready.LastOrDefault(d => d.Fingerprint == fingerprint && d.Casting)?.Id;
    }

    /// <summary>
    /// Whose a new file connection is: the connected, paired 手机端 with this certificate. Null means the file
    /// connection must be closed.
    /// </summary>
    public ConnectedDevice? AuthorizeTransfer(string? fingerprint)
    {
        if (fingerprint is null) return null;
        lock (_lock) return _ready.LastOrDefault(d => d.Fingerprint == fingerprint) is { } device ? Shown(device) : null;
    }

    private Message? HandlePairRequest(DeviceConnection device, PairRequest request, ref Events events, out string? askToPair)
    {
        askToPair = null;
        if (device.Fingerprint is null) return new PairResult(PairOutcome.Rejected);
        var secret = request.Method == PairMethod.QrCode
            ? Convert.FromHexString(_code.Token)
            : PairingCrypto.PinSecret(_code.Pin);
        var expected = PairingCrypto.Proof(secret, device.Fingerprint, _options.ServerFingerprint);
        if (!PairingCrypto.ProofsEqual(expected, request.Proof))
        {
            if (++_wrongCodes >= MaxWrongCodes) RotateCode(ref events);
            return new PairResult(PairOutcome.WrongCode);
        }
        var name = CleanName(request.DeviceName);
        RotateCode(ref events);
        if (request.Method == PairMethod.QrCode)
        {
            Trust(device, name, ref events);
            return new PairResult(PairOutcome.Accepted);
        }
        device.State = DeviceState.AwaitingConfirmation;
        device.Name = name;
        askToPair = name;
        return null;
    }

    /// <summary>The user's answer to <see cref="IDesktopPort.AskToPair"/>; ignored if the device has gone meanwhile.</summary>
    private void Decide(DeviceConnection device, bool allowed)
    {
        var events = new Events();
        lock (_lock)
        {
            if (device.State != DeviceState.AwaitingConfirmation) return;
            if (allowed) Trust(device, device.Name, ref events);
            else device.State = DeviceState.Unpaired;
        }
        device.Send(new PairResult(allowed ? PairOutcome.Accepted : PairOutcome.Rejected));
        events.Raise(this);
    }

    private void Trust(DeviceConnection device, string name, ref Events events)
    {
        _paired.RemoveAll(p => p.Fingerprint == device.Fingerprint);
        _paired.Add(new PairedDevice(device.Fingerprint!, name, _options.Time.GetUtcNow()));
        _options.PairedDeviceStore.Save([.. _paired]);
        device.Name = name;
        events.PairedDevices = true;
        MakeReady(device, ref events);
    }

    /// <summary>The phone chose a new name: lists, the paired record and the cursor label all follow.</summary>
    private void Rename(DeviceConnection device, string name, ref Events events)
    {
        if (device.Name == name) return;
        device.Name = name;
        _cursors.Rename(device.Id, name);
        events.Connections = true;
        var index = _paired.FindIndex(p => p.Fingerprint == device.Fingerprint);
        if (index < 0 || _paired[index].Name == name) return;
        _paired[index] = _paired[index] with { Name = name };
        _options.PairedDeviceStore.Save([.. _paired]);
        events.PairedDevices = true;
    }

    private void MakeReady(DeviceConnection device, ref Events events)
    {
        device.State = DeviceState.Ready;
        _ready.Add(device);
        events.Connections = true;
    }

    private PairedDevice? FindPaired(string? fingerprint) =>
        fingerprint is null ? null : _paired.Find(p => p.Fingerprint == fingerprint);

    private void RotateCode(ref Events events)
    {
        _code = NewCode();
        _wrongCodes = 0;
        events.PairingCode = true;
    }

    private PairingCode NewCode()
    {
        var pin = (BitConverter.ToUInt32(_options.RandomBytes(4)) % 1_000_000).ToString("D6");
        return new PairingCode(pin, Convert.ToHexStringLower(_options.RandomBytes(16)));
    }

    private static string CleanName(string name)
    {
        var trimmed = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (trimmed.Length > MaxDeviceNameLength) trimmed = trimmed[..MaxDeviceNameLength];
        return trimmed.Length == 0 ? "手机端" : trimmed;
    }

    internal void Register(DeviceConnection device)
    {
        lock (_lock) _all.Add(device);
    }

    internal void Close(DeviceConnection device)
    {
        var events = new Events { Connections = true };
        lock (_lock)
        {
            _all.Remove(device);
            var wasReady = device.State == DeviceState.Ready;
            device.State = DeviceState.Closed;
            if (!wasReady) return;
            _ready.Remove(device);
            if (device.Casting) _options.ScreenCast?.StopCast(device.Id);
            device.Casting = false;
            DecideSystemCursor(device);
            LiftTouches(device);
            LeaveWindow(device, ref events);
            LetGoOfPointed(device);
            _cursors.Remove(device.Id);
            if (_ready.Count == 0) _cursors.BringMouseBack(now: true);
            // A dropped 手机端 must not leave keys (e.g. a locked Ctrl) or buttons (a drag) stuck down on the 电脑端.
            for (var i = device.HeldKeys.Count - 1; i >= 0; i--) _desktop.ReleaseKey(device.HeldKeys[i]);
            device.HeldKeys.Clear();
            foreach (var button in device.HeldButtons) _desktop.ReleaseButton(button);
            device.HeldButtons.Clear();
        }
        _options.Transfers?.Gone(device.Id);
        events.Raise(this);
    }

    /// <summary>Which change events to raise once the lock is released.</summary>
    private struct Events
    {
        public bool Connections;
        public bool PairingCode;
        public bool PairedDevices;
        public bool Windows;

        public readonly void Raise(SessionCore session)
        {
            if (PairedDevices) session.PairedDevicesChanged?.Invoke();
            if (PairingCode) session.PairingCodeChanged?.Invoke();
            if (Connections) session.ConnectionsChanged?.Invoke();
            if (Windows) session.ControlledWindowsChanged?.Invoke();
        }
    }
}

internal enum DeviceState
{
    /// <summary>Waiting for the handshake.</summary>
    New,

    /// <summary>Handshaken but not paired: only a pair request is allowed.</summary>
    Unpaired,

    /// <summary>Sent the right PIN; waiting for the user to allow it on the 电脑端.</summary>
    AwaitingConfirmation,

    /// <summary>Paired and handshaken: its input reaches the desktop.</summary>
    Ready,

    Closed,
}

/// <summary>One 手机端 transport connection as seen by the session core.</summary>
public sealed class DeviceConnection
{
    private static int _nextId;
    private readonly SessionCore _session;

    internal DeviceConnection(SessionCore session, string? fingerprint, Action<Message> send, Action drop)
    {
        _session = session;
        Fingerprint = fingerprint;
        Send = send;
        Drop = drop;
        session.Register(this);
    }

    public int Id { get; } = Interlocked.Increment(ref _nextId);

    /// <summary>How the user sees this 手机端: its paired name, or "手机端" until it is paired.</summary>
    public string Name { get; internal set; } = "手机端";

    /// <summary>SHA-256 of the 手机端's TLS client certificate, or null if it presented none.</summary>
    public string? Fingerprint { get; }

    internal Action<Message> Send { get; }

    internal Action Drop { get; }

    internal DeviceState State { get; set; }

    /// <summary>Keys this device pressed and has not released yet, in press order.</summary>
    internal List<int> HeldKeys { get; } = [];

    /// <summary>The 独立光标 look this device asked for (kept while it is in 接管光标 too).</summary>
    internal CursorAppearance Appearance { get; set; } = CursorAppearance.Default;
    internal CursorLabel? Label { get; set; }

    /// <summary>Whether this device has a 投屏 going.</summary>
    internal bool Casting { get; set; }

    /// <summary>Where on the virtual desktop what it watches (or last watched) is.</summary>
    internal WindowPlace? CastArea { get; set; }

    /// <summary>光标模式: whether it wants an 独立光标 of its own when it controls the whole desktop.</summary>
    internal bool OwnCursor { get; set; }

    /// <summary>The window it controls alone, if any.</summary>
    internal ControlledWindow? Window { get; set; }

    /// <summary>后台点击: the window its 独立光标 clicked last, when that click was given to it in the background.</summary>
    internal ControlledWindow? Pointed { get; set; }

    /// <summary>Whether it wants to know where its cursor is during 投屏, and what it was told last.</summary>
    internal bool FollowsCursor { get; set; }
    internal CursorPosition? LastPosition { get; set; }

    /// <summary>During 投屏: whether it draws its 独立光标 itself, and what it was told about it last.</summary>
    internal bool DrawsOwnCursor { get; set; }
    internal OwnCursor? LastOwnCursor { get; set; }

    /// <summary>Whether it draws the system cursor itself in 接管光标, and whether that is so now, for what it casts.</summary>
    internal bool DrawsSystemCursor { get; set; }
    internal bool SystemCursorLeftOut { get; set; }

    /// <summary>What it was told about the system cursor last, and the looks of it that it knows, by their number.</summary>
    internal SystemCursorAt? LastSystemCursor { get; set; }
    internal List<(SystemCursorPicture Picture, int Id)> SystemCursors { get; } = [];
    internal int LastShape { get; set; }

    /// <summary>How many <see cref="RelativeMove"/> it has sent, modulo 65536: it counts along to know which are in <see cref="LastOwnCursor"/>.</summary>
    internal int Moves { get; set; }

    /// <summary>When the finger made the <see cref="RelativeMove"/> that comes next, if this 手机端 says so.</summary>
    internal uint? MovedAt { get; set; }

    /// <summary>触屏输入: the finger (contact id) the 独立光标 goes along with: the one that landed last.</summary>
    internal int CursorFinger { get; set; }

    /// <summary>Mouse buttons this device pressed and has not released yet.</summary>
    internal List<MouseButton> HeldButtons { get; } = [];

    /// <summary>Handles one message; throws <see cref="ProtocolException"/> when the connection should be dropped.</summary>
    public void Receive(Message message) => _session.Handle(this, message);

    public void Close() => _session.Close(this);
}
