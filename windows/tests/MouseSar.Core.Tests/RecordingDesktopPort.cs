using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

/// <summary>Recorder adapter for the desktop port: records system actions instead of touching Windows.</summary>
public sealed class RecordingDesktopPort : IDesktopPort
{
    public List<DesktopAction> Actions { get; } = [];

    public void MoveCursorBy(int dx, int dy) => Actions.Add(new CursorMovedBy(dx, dy));
    public void PressButton(MouseButton button) => Actions.Add(new ButtonPressed(button));
    public void ReleaseButton(MouseButton button) => Actions.Add(new ButtonReleased(button));
    public void TypeText(string text) => Actions.Add(new TextTyped(text));
    public void PressKey(int key) => Actions.Add(new KeyPressed(key));
    public void ReleaseKey(int key) => Actions.Add(new KeyReleased(key));
    public void ShowPopup(string deviceName, PopupMessage popup) => Actions.Add(new PopupShown(deviceName, popup));
    public void ScrollWheel(int dx, int dy) => Actions.Add(new WheelScrolled(dx, dy));
    public void CtrlScrollWheel(int delta) => Actions.Add(new CtrlWheelScrolled(delta));

    /// <summary>Answers of pending <see cref="AskToPair"/> prompts, oldest first.</summary>
    public List<Action<bool>> PairingPrompts { get; } = [];

    public void InjectTouch(IReadOnlyList<TouchPoint> points) => Actions.Add(new TouchInjected([.. points]));

    /// <summary>Where the system cursor is; <see cref="SetCursorPosition"/> moves it, tests may too.</summary>
    public (int X, int Y) SystemCursor { get; set; } = (100, 100);

    public CursorStyle SystemCursorStyle { get; set; } = CursorStyle.Arrow;

    /// <summary>What <see cref="InferCursorStyle"/> answers; records every question in <see cref="Inferred"/>.</summary>
    public Func<int, int, CursorStyle> StyleAt { get; set; } = (_, _) => CursorStyle.Arrow;

    public List<(int X, int Y)> Inferred { get; } = [];

    public (int X, int Y) GetCursorPosition() => SystemCursor;

    public void SetCursorPosition(int x, int y)
    {
        SystemCursor = (x, y);
        Actions.Add(new CursorSetTo(x, y));
    }

    /// <summary>Whether the system cursor is showing, and what its position was whenever that changed.</summary>
    public bool SystemCursorVisible { get; private set; } = true;

    public List<(bool Visible, int X, int Y)> CursorVisibility { get; } = [];

    public void ShowSystemCursor(bool visible)
    {
        SystemCursorVisible = visible;
        CursorVisibility.Add((visible, SystemCursor.X, SystemCursor.Y));
    }

    public (int Left, int Top, int Width, int Height) VirtualScreen() => (0, 0, 1920, 1080);

    public CursorStyle GetSystemCursorStyle() => SystemCursorStyle;

    /// <summary>What the system cursor looks like; none until a test says so.</summary>
    public SystemCursorPicture? Picture { get; set; }

    public SystemCursorPicture? GetSystemCursorPicture() => Picture;

    public CursorStyle InferCursorStyle(int x, int y)
    {
        Inferred.Add((x, y));
        return StyleAt(x, y);
    }

    public void AskToPair(string deviceName, Action<bool> decide)
    {
        Actions.Add(new AskedToPair(deviceName));
        PairingPrompts.Add(decide);
    }
}

public abstract record DesktopAction;
public sealed record CursorMovedBy(int Dx, int Dy) : DesktopAction;
public sealed record ButtonPressed(MouseButton Button) : DesktopAction;
public sealed record ButtonReleased(MouseButton Button) : DesktopAction;
public sealed record TextTyped(string Text) : DesktopAction;
public sealed record KeyPressed(int Key) : DesktopAction;
public sealed record KeyReleased(int Key) : DesktopAction;
public sealed record PopupShown(string DeviceName, PopupMessage Popup) : DesktopAction;
public sealed record WheelScrolled(int Dx, int Dy) : DesktopAction;
public sealed record CtrlWheelScrolled(int Delta) : DesktopAction;
public sealed record AskedToPair(string DeviceName) : DesktopAction;
public sealed record CursorSetTo(int X, int Y) : DesktopAction;

public sealed record TouchInjected(IReadOnlyList<TouchPoint> Points) : DesktopAction
{
    public bool Equals(TouchInjected? other) => other is not null && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => Points.Count;
}
