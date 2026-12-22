using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>Where a window is on the virtual desktop: its visible frame, in pixels.</summary>
public sealed record WindowPlace(int Left, int Top, int Width, int Height, bool Minimized)
{
    public bool Contains(double x, double y) => x >= Left && x < Left + Width && y >= Top && y < Top + Height;
}

/// <summary>
/// 窗口端口, for 单独控制窗口: gives input to one window without moving the system cursor, activating the window or caring
/// what covers it (ADR 0003). Positions are virtual-desktop pixels. Input methods return at once and take effect in
/// order; the program may still ignore them, which <see cref="InputIgnored"/> reports when it can be told.
/// </summary>
public interface IWindowPort
{
    /// <summary>The windows a user would call open, front to back.</summary>
    IReadOnlyList<WindowInfo> GetWindows();

    /// <summary>Where the window is now; null once it is closed. Quick enough to call dozens of times a second.</summary>
    WindowPlace? Locate(uint window);

    /// <summary>Brings a minimized window back, behind the others and without activating it. Other windows stay as they are.</summary>
    void Restore(uint window);

    /// <summary>Makes it the foreground window, if it is not; real mouse and keyboard input reaches it when this returns.</summary>
    void BringToFront(uint window);

    bool IsInFront(uint window);

    /// <summary>
    /// The window on top at this point, if everything a click there may turn into can be done in the background; null for
    /// what only real input does (title bars, games, controls without a window of their own).
    /// </summary>
    uint? TakesInputAt(int x, int y);

    /// <summary>The cursor is over the window here now; a drag while a button is held.</summary>
    void MoveTo(uint window, int x, int y);

    void Press(uint window, MouseButton button, int x, int y);

    void Release(uint window, MouseButton button, int x, int y);

    /// <summary>Wheel units as in <see cref="IDesktopPort.ScrollWheel"/>.</summary>
    void ScrollWheel(uint window, int dx, int dy, int x, int y);

    void CtrlScrollWheel(uint window, int delta, int x, int y);

    void TypeText(uint window, string text);

    void PressKey(uint window, int key);

    void ReleaseKey(uint window, int key);

    /// <summary>Like <see cref="IDesktopPort.InferCursorStyle"/>, for a spot in the window that others may cover.</summary>
    CursorStyle InferCursorStyle(uint window, int x, int y);

    /// <summary>A click had no way to reach the program in the background. Raised on any thread.</summary>
    event Action<uint>? InputIgnored;
}
