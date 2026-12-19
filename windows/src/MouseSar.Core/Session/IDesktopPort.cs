using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>
/// 桌面端口: every system action the session core performs goes through here.
/// The real adapter calls Win32 (in MouseSar.App); tests use a recorder adapter.
/// </summary>
public interface IDesktopPort
{
    void MoveCursorBy(int dx, int dy);
    void PressButton(MouseButton button);
    void ReleaseButton(MouseButton button);

    /// <summary>Shows a 弹窗消息 centered and topmost, labelled with the sending 手机端's name. Must not block.</summary>
    void ShowPopup(string deviceName, PopupMessage popup);
    /// <summary>Wheel scroll in wheel units (120 = one notch); <paramref name="dy"/> &gt; 0 up, <paramref name="dx"/> &gt; 0 right.</summary>
    void ScrollWheel(int dx, int dy);

    /// <summary>Vertical wheel scroll with Ctrl held for its duration (zoom).</summary>
    void CtrlScrollWheel(int delta);
}
