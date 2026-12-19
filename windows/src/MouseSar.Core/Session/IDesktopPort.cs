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
}
