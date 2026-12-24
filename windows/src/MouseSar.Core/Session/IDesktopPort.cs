using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>The standard Windows cursor shapes (IDC_*), plus "a program's own" and "cannot tell".</summary>
public enum CursorStyle
{
    Arrow,
    IBeam,
    Wait,
    Cross,
    UpArrow,
    SizeNWSE,
    SizeNESW,
    SizeWE,
    SizeNS,
    SizeAll,
    No,
    Hand,
    AppStarting,
    Help,
    Pin,
    Person,
    Custom,
    Unknown,
}

/// <summary>One touch contact to inject, in virtual-desktop pixels.</summary>
public sealed record TouchPoint(int PointerId, TouchPhase Phase, int X, int Y);

/// <summary>
/// 桌面端口: every system action the session core performs goes through here.
/// The real adapter calls Win32 (in MouseSar.App); tests use a recorder adapter.
/// </summary>
public interface IDesktopPort
{
    void MoveCursorBy(int dx, int dy);
    void PressButton(MouseButton button);
    void ReleaseButton(MouseButton button);

    /// <summary>Enters text as Unicode characters, bypassing the 电脑端 input method.</summary>
    void TypeText(string text);

    /// <summary>Presses a keyboard key; <paramref name="key"/> is a Windows virtual-key code (VK_*).</summary>
    void PressKey(int key);

    /// <summary>Releases a keyboard key; <paramref name="key"/> is a Windows virtual-key code (VK_*).</summary>
    void ReleaseKey(int key);

    /// <summary>Shows a 弹窗消息 centered and topmost, labelled with the sending 手机端's name. Must not block.</summary>
    void ShowPopup(string deviceName, PopupMessage popup);
    /// <summary>Wheel scroll in wheel units (120 = one notch); <paramref name="dy"/> &gt; 0 up, <paramref name="dx"/> &gt; 0 right.</summary>
    void ScrollWheel(int dx, int dy);

    /// <summary>Vertical wheel scroll with Ctrl held for its duration (zoom).</summary>
    void CtrlScrollWheel(int delta);

    /// <summary>
    /// Asks the user whether the named 手机端 may pair (it entered the right PIN). Must not block: call
    /// <paramref name="decide"/> once with the answer, from any thread.
    /// </summary>
    void AskToPair(string deviceName, Action<bool> decide);

    /// <summary>
    /// 触屏输入: injects one frame of touch input. <paramref name="points"/> holds every contact touching right now
    /// (plus the ones just lifted), in virtual-desktop pixels, each with a pointer id 0..9 unique across 手机端.
    /// </summary>
    void InjectTouch(IReadOnlyList<TouchPoint> points);

    /// <summary>Where the system cursor is, in virtual-desktop pixels.</summary>
    (int X, int Y) GetCursorPosition();

    /// <summary>Puts the system cursor at an absolute virtual-desktop position (瞬移点击).</summary>
    void SetCursorPosition(int x, int y);

    /// <summary>Hides the system cursor everywhere, or shows it again (瞬移点击 hides it while it is away).</summary>
    void ShowSystemCursor(bool visible);

    /// <summary>The virtual desktop (all displays) in pixels: left, top, width, height.</summary>
    (int Left, int Top, int Width, int Height) VirtualScreen();

    /// <summary>The system cursor's current shape; <see cref="CursorStyle.Custom"/> when a program set its own.</summary>
    CursorStyle GetSystemCursorStyle();

    /// <summary>
    /// What the system cursor looks like right now, or null while there is none to see (a program hid it, or somebody
    /// touches the screen). Asked about 30 times a second while a 手机端 draws it; an animated one is another each time.
    /// </summary>
    SystemCursorPicture? GetSystemCursorPicture();

    /// <summary>
    /// The cursor the system would show at a point (UI Automation and hit testing), without moving the mouse;
    /// <see cref="CursorStyle.Unknown"/> when it cannot tell. May take a few milliseconds.
    /// </summary>
    CursorStyle InferCursorStyle(int x, int y);
}
