using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>A window under 单独控制 by one 手机端, for whoever shows that on the 电脑端.</summary>
public sealed record WindowControl(int DeviceId, string DeviceName, uint Window, string Title);

/// <summary>What the 会话核心 keeps about the window a 手机端 controls alone.</summary>
internal sealed class ControlledWindow(uint id, string title, WindowPlace place, TimeSpan since)
{
    public uint Id { get; } = id;
    public string Title { get; } = title;
    public TimeSpan Since { get; } = since;
    public WindowPlace Place { get; set; } = place;

    /// <summary>Whether it is in front and gets real input, instead of input in the background.</summary>
    public bool InFront { get; set; }

    public bool IgnoresInput { get; set; }

    /// <summary>What the 手机端 was told last.</summary>
    public WindowCondition Told { get; set; } = WindowCondition.Normal;

    public WindowTouch Touch { get; } = new();
    public List<MouseButton> HeldButtons { get; } = [];
    public List<int> HeldKeys { get; } = [];
}

/// <summary>
/// 单独控制窗口 (ADR 0003): a 手机端 casts one window, and all its input goes to that window alone, normally in the
/// background. Whatever its 光标模式, it then has a cursor of its own, which stays on the window.
/// </summary>
public sealed partial class SessionCore
{
    /// <summary>How long a window that was minimized may take to come back before the 手机端 hears that it is minimized.</summary>
    private static readonly TimeSpan RestoreTime = TimeSpan.FromSeconds(1.5);

    /// <summary>Raised (on the calling thread) whenever <see cref="ControlledWindows"/> changes.</summary>
    public event Action? ControlledWindowsChanged;

    /// <summary>Which 手机端 controls which window right now.</summary>
    public IReadOnlyList<WindowControl> ControlledWindows
    {
        get
        {
            lock (_lock)
            {
                return [.. _ready.Where(d => d.Window is not null).Select(d => new WindowControl(d.Id, d.Name, d.Window!.Id, d.Window.Title))];
            }
        }
    }

    /// <summary>The person at the PC ends a 手机端's 单独控制; the 手机端 hears about it.</summary>
    public void StopControllingWindow(int deviceId) => EndControl(deviceId, "电脑上结束了单独控制");

    private volatile bool _backgroundClicks;

    /// <summary>
    /// 后台点击, a 电脑端 setting: 独立光标 give their clicks to the window under them in the background where that works,
    /// so the system cursor need not go there (ADR 0001). Such a click does not bring the window to the front.
    /// </summary>
    public bool BackgroundClicks
    {
        get => _backgroundClicks;
        set => _backgroundClicks = value;
    }

    /// <summary>后台点击 for one message of an 独立光标. False when it has to be done with real input.</summary>
    private bool WhereItPoints(DeviceConnection device, Message message)
    {
        if (_options.Windows is not { } port || _cursors.Position(device.Id) is not { } at) return false;
        switch (message)
        {
            case ButtonDown or Scroll or Zoom when device.Pointed is not { HeldButtons.Count: > 0 }:
                var id = port.TakesInputAt((int)Math.Round(at.X), (int)Math.Round(at.Y));
                if (device.Pointed?.Id != id)
                {
                    if (message is not ButtonDown)
                    {
                        // The wheel turns whatever is under the cursor; typing stays where the last click was.
                        return id is { } over && port.Locate(over) is { } where && InBackground(device, new ControlledWindow(over, "", where, default), message);
                    }
                    LetGoOfPointed(device);
                    if (id is { } hit && port.Locate(hit) is { } place) device.Pointed = new ControlledWindow(hit, "", place, _options.Clock());
                }
                break;
            case RelativeMove when device.Pointed is not { HeldButtons.Count: > 0 }:
                return false;
            case TextInput or KeyDown when device.Pointed is { } typing && (port.IsInFront(typing.Id) || port.Locate(typing.Id) is null):
                return false; // real typing goes there anyway, or it is closed
            case TouchFrame:
                return false;
        }
        return device.Pointed is { } window && InBackground(device, window, message);
    }

    private void LetGoOfPointed(DeviceConnection device)
    {
        if (device.Pointed is { } window) ReleaseHeld(window);
        device.Pointed = null;
    }

    private Message StartWindow(DeviceConnection device, StartWindowCast request, ref Events events)
    {
        if (request.Fps is < 1 or > 120) throw new ProtocolException($"Bad frame rate {request.Fps}");
        if (_options is not { ScreenCast: { } cast, Windows: { } windows }) return new CastStopped("这台电脑不支持单独控制窗口");
        var found = windows.GetWindows().FirstOrDefault(w => w.Id == request.WindowId);
        if (found is null || windows.Locate(found.Id) is not { } place) return new CastStopped("这个窗口已经关闭了");
        if (place.Minimized)
        {
            windows.Restore(found.Id);
            place = place with { Width = found.Width, Height = found.Height };
        }
        var (width, height) = (Math.Max(2, place.Width), Math.Max(2, place.Height));

        LiftTouches(device);
        LetGoOfPointed(device);
        // Starting the same one again (other settings, or after it was minimized) leaves the cursor and InFront as they are.
        var again = device.Window?.Id == found.Id ? device.Window : null;
        if (again is not null) ReleaseHeld(again);
        else LeaveWindow(device, ref events);
        device.Window = new ControlledWindow(found.Id, found.Title, place, _options.Clock());
        _cursors.Add(device.Id, device.Name, device.Appearance, device.Label);
        _cursors.KeepOn(device.Id, found.Id, place);
        PutInFront(device, again is { InFront: true });

        cast.StartCast(device.Id, new WindowTarget(found.Id, found.Title, width, height), new CastSettings(request.MaxHeight, request.BitrateKbps, request.Fps));
        device.Casting = true;
        device.CastArea = place;
        device.LastPosition = null;
        events.Windows = true;
        return new WindowCastStarted(found.Id, width, height, found.Title);
    }

    private void PutInFront(DeviceConnection device, bool inFront)
    {
        if (device.Window is not { } window || window.InFront == inFront) return;
        ReleaseHeld(window);
        window.InFront = inFront;
        window.IgnoresInput = false;
        if (inFront) _options.Windows?.BringToFront(window.Id);
    }

    /// <summary>
    /// Real input goes to whatever is on top: before any for a window in front, see that it still is (the person at the PC
    /// may have clicked elsewhere).
    /// </summary>
    private void KeepInFront(DeviceConnection device, Message message)
    {
        if (device.Window is not { InFront: true } window) return;
        if (message is ButtonDown or Scroll or Zoom or TextInput or KeyDown || message is TouchFrame t && t.Contacts.Any(c => c.Phase == TouchPhase.Down))
            _options.Windows?.BringToFront(window.Id);
    }

    /// <summary>Ends the device's 单独控制, if any. Its 投屏 is the caller's business.</summary>
    private void LeaveWindow(DeviceConnection device, ref Events events)
    {
        if (device.Window is not { } window) return;
        ReleaseHeld(window);
        device.Window = null;
        if (device.OwnCursor) _cursors.LetGo(device.Id);
        else _cursors.Remove(device.Id);
        events.Windows = true;
    }

    private void ReleaseHeld(ControlledWindow window)
    {
        if (_options.Windows is not { } port) return;
        for (var i = window.HeldKeys.Count - 1; i >= 0; i--) port.ReleaseKey(window.Id, window.HeldKeys[i]);
        foreach (var button in window.HeldButtons)
            port.Release(window.Id, button, window.Place.Left + window.Place.Width / 2, window.Place.Top + window.Place.Height / 2);
        window.HeldKeys.Clear();
        window.HeldButtons.Clear();
    }

    /// <summary>Input for a window in the background. False when the message is none, or is dealt with like any other.</summary>
    private bool InBackground(DeviceConnection device, ControlledWindow window, Message message)
    {
        if (_options.Windows is not { } port) return false;
        var (cursorX, cursorY) = _cursors.Position(device.Id) ?? (window.Place.Left, window.Place.Top);
        var (x, y) = ((int)Math.Round(cursorX), (int)Math.Round(cursorY));
        switch (message)
        {
            case RelativeMove m:
                _cursors.MoveBy(device.Id, m.Dx, m.Dy, device.MovedAt);
                if (_cursors.Position(device.Id) is { } to) port.MoveTo(window.Id, (int)Math.Round(to.X), (int)Math.Round(to.Y));
                return true;
            case ButtonDown d:
                _cursors.ShowClick(device.Id);
                port.Press(window.Id, d.Button, x, y);
                if (!window.HeldButtons.Contains(d.Button)) window.HeldButtons.Add(d.Button);
                return true;
            case ButtonUp u:
                if (!window.HeldButtons.Remove(u.Button)) return false;
                port.Release(window.Id, u.Button, x, y);
                return true;
            case Scroll s:
                port.ScrollWheel(window.Id, s.Dx, s.Dy, x, y);
                return true;
            case Zoom z:
                port.CtrlScrollWheel(window.Id, z.Delta, x, y);
                return true;
            case TextInput t:
                port.TypeText(window.Id, t.Text);
                return true;
            case KeyDown k:
                port.PressKey(window.Id, k.Key);
                if (!window.HeldKeys.Contains(k.Key)) window.HeldKeys.Add(k.Key);
                return true;
            case KeyUp k:
                if (!window.HeldKeys.Remove(k.Key)) return false; // pressed before this control began, so not in the window
                port.ReleaseKey(window.Id, k.Key);
                return true;
            case TouchFrame t:
                foreach (var gesture in window.Touch.Handle(t, window.Place, _options.Clock())) Carry(device, window, port, gesture);
                return true;
            default:
                return false;
        }
    }

    private void Carry(DeviceConnection device, ControlledWindow window, IWindowPort port, WindowGesture gesture)
    {
        switch (gesture)
        {
            case WindowGesture.Land:
                _cursors.FlyTo(device.Id, gesture.X, gesture.Y);
                break;
            case WindowGesture.Follow:
                _cursors.FollowTo(device.Id, gesture.X, gesture.Y);
                break;
            case WindowGesture.Click click:
                port.MoveTo(window.Id, click.X, click.Y);
                port.Press(window.Id, click.Button, click.X, click.Y);
                port.Release(window.Id, click.Button, click.X, click.Y);
                break;
            case WindowGesture.Wheel wheel:
                port.ScrollWheel(window.Id, wheel.Dx, wheel.Dy, wheel.X, wheel.Y);
                break;
        }
    }

    /// <summary>Notices controlled windows that moved, were minimized or were closed.</summary>
    private void WatchWindows()
    {
        if (_options.Windows is not { } windows) return;
        List<(DeviceConnection Device, Message News)>? news = null;
        List<int>? closed = null;
        lock (_lock)
        {
            foreach (var device in _ready)
            {
                if (device.Window is not { } window) continue;
                if (windows.Locate(window.Id) is not { } place)
                {
                    (closed ??= []).Add(device.Id);
                    continue;
                }
                if (!place.Minimized && place != window.Place)
                {
                    window.Place = place;
                    device.CastArea = place;
                    _cursors.KeepOn(device.Id, window.Id, place);
                }
                var condition = place.Minimized && _options.Clock() - window.Since > RestoreTime ? WindowCondition.Minimized
                    : window.IgnoresInput ? WindowCondition.IgnoresInput
                    : WindowCondition.Normal;
                if (condition == window.Told) continue;
                window.Told = condition;
                (news ??= []).Add((device, new WindowState(condition)));
            }
        }
        foreach (var (device, message) in news ?? []) device.Send(message);
        foreach (var id in closed ?? []) EndControl(id, "这个窗口已经关闭了");
    }

    private void EndControl(int deviceId, string reason)
    {
        var events = new Events();
        DeviceConnection? device;
        lock (_lock)
        {
            device = _ready.Find(d => d.Id == deviceId);
            if (device?.Window is null) return;
            if (device.Casting) _options.ScreenCast?.StopCast(device.Id);
            device.Casting = false;
            LeaveWindow(device, ref events);
        }
        device.Send(new CastStopped(reason));
        events.Raise(this);
    }

    private void OnInputIgnored(uint window)
    {
        lock (_lock)
        {
            foreach (var device in _ready)
                if (device.Window is { InFront: false } controlled && controlled.Id == window) controlled.IgnoresInput = true;
        }
    }
}
