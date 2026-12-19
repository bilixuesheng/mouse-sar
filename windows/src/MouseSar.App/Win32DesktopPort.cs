using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.App;

/// <summary>Real desktop port adapter: injects mouse input with SendInput.</summary>
internal sealed partial class Win32DesktopPort : IDesktopPort
{
    private const uint InputMouse = 0;
    private const uint MouseEventMove = 0x0001;

    public void MoveCursorBy(int dx, int dy) => SendMouse(MouseEventMove, dx, dy);

    public void PressButton(MouseButton button) => SendMouse(button switch
    {
        MouseButton.Left => 0x0002u,
        MouseButton.Right => 0x0008u,
        _ => 0x0020u,
    });

    public void ReleaseButton(MouseButton button) => SendMouse(button switch
    {
        MouseButton.Left => 0x0004u,
        MouseButton.Right => 0x0010u,
        _ => 0x0040u,
    });

    private static void SendMouse(uint flags, int dx = 0, int dy = 0)
    {
        var input = new INPUT { type = InputMouse, mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = flags } };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi; // MOUSEINPUT is the largest union member, so the layout matches the Win32 INPUT.
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }
}
