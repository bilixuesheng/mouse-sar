using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;
using MouseSar.Platform.Input;

namespace MouseSar.App;

/// <summary>Real desktop port adapter: injects mouse input with SendInput; shows windows on the UI thread.</summary>
internal sealed partial class Win32DesktopPort(DispatcherQueue ui) : IDesktopPort
{
    private readonly TouchInjector _touch = new();
    private readonly CursorStyleProbe _styles = new();
    private readonly SystemCursorCopier _copier = new();

    public void InjectTouch(IReadOnlyList<TouchPoint> points) => _touch.Inject(points);

    public (int X, int Y) GetCursorPosition() => SystemCursor.Position();

    public void SetCursorPosition(int x, int y) => SystemCursor.MoveTo(x, y);

    public void ShowSystemCursor(bool visible) => SystemCursor.Show(visible);

    public (int Left, int Top, int Width, int Height) VirtualScreen() => SystemCursor.VirtualScreen();

    public CursorStyle GetSystemCursorStyle() => SystemCursor.CurrentStyle();

    public SystemCursorPicture? GetSystemCursorPicture() => _copier.Current();

    /// <summary>鼠标换装: whether the system cursor looks like a 独立光标.</summary>
    public void DressMouse(bool dress)
    {
        if (dress == (_copier.Look is not null)) return;
        var before = _copier.Look;
        _copier.Look = dress ? new SystemCursorLook() : null;
        before?.Dispose();
    }

    public CursorStyle InferCursorStyle(int x, int y) => _styles.Infer(x, y);

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventWheel = 0x0800;
    private const uint MouseEventHWheel = 0x1000;
    private const uint KeyEventKeyUp = 0x0002;
    private const ushort VkControl = 0x11;

    public void MoveCursorBy(int dx, int dy) => Send(Mouse(MouseEventMove, dx, dy));

    public void PressButton(MouseButton button) => Send(Mouse(button switch
    {
        MouseButton.Left => 0x0002u,
        MouseButton.Right => 0x0008u,
        _ => 0x0020u,
    }));

    public void ReleaseButton(MouseButton button) => Send(Mouse(button switch
    {
        MouseButton.Left => 0x0004u,
        MouseButton.Right => 0x0010u,
        _ => 0x0040u,
    }));

    public void ShowPopup(string deviceName, PopupMessage popup) =>
        ui.TryEnqueue(() => new PopupWindow(deviceName, popup).Activate());

    public void AskToPair(string deviceName, Action<bool> decide)
    {
        if (!ui.TryEnqueue(() => new PairingConfirmWindow(deviceName, decide).Activate())) decide(false);
    }

    public void ScrollWheel(int dx, int dy)
    {
        if (dy != 0) Send(Mouse(MouseEventWheel, data: dy));
        if (dx != 0) Send(Mouse(MouseEventHWheel, data: dx));
    }

    public void CtrlScrollWheel(int delta) =>
        Send(Key(VkControl, 0), Mouse(MouseEventWheel, data: delta), Key(VkControl, KeyEventKeyUp));

    private static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new()
    {
        type = InputMouse,
        u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags } },
    };

    private static INPUT Key(ushort vk, uint flags) => new()
    {
        type = InputKeyboard,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    private static void Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    // MOUSEINPUT is the largest member we use; HARDWAREINPUT is smaller, so the size matches the Win32 union.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }
}
