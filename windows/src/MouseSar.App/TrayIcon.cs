using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>
/// System tray icon (WinUI 3 has none built in). Hooks a window's HWND for the icon's callback messages; the
/// <see cref="HiddenWindow"/>'s, so it works whether or not the main window exists. Menu: 打开主窗口 / 退出. <see cref="Notify"/> shows a notification.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 1; // WM_APP + 1
    private const uint WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_NULL = 0;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIF_INFO = 0x10, NIIF_USER = 4, NIN_BALLOONUSERCLICK = 0x405, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const uint MF_STRING = 0, MF_SEPARATOR = 0x800, TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 2, MSGFLT_ALLOW = 1;
    private const nuint CmdOpen = 1, CmdExit = 2, SubclassId = 0x4D534152;

    private readonly nint _hwnd;
    private readonly Action _open;
    private readonly Action _exit;
    private readonly SubclassProc _proc; // kept alive: native code holds a pointer to it
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly string _tooltip;
    private Action? _notificationClicked;

    /// <summary>Broadcast by a second launch of the app, asking the running instance to show its main window.</summary>
    private static readonly uint ShowRequest = RegisterWindowMessageW("MouseSar.ShowMainWindow");

    public TrayIcon(nint hwnd, string tooltip, Action open, Action exit)
    {
        _hwnd = hwnd;
        _open = open;
        _exit = exit;
        _tooltip = tooltip;
        _proc = WndProc;
        // The app runs elevated; let the (non-elevated) shell reach us.
        ChangeWindowMessageFilterEx(hwnd, CallbackMessage, MSGFLT_ALLOW, 0);
        ChangeWindowMessageFilterEx(hwnd, _taskbarCreated, MSGFLT_ALLOW, 0);
        ChangeWindowMessageFilterEx(hwnd, ShowRequest, MSGFLT_ALLOW, 0);
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
        Add();
    }

    public static void RequestRunningInstanceToShow()
    {
        AllowSetForegroundWindow(-1 /* ASFW_ANY */); // this one was just started by the user, so it may; the running one may not
        PostMessageW(0xFFFF /* HWND_BROADCAST */, ShowRequest, 0, 0);
    }

    private void Add()
    {
        var data = Data();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = AppIcon.LoadSmall();
        data.szTip = _tooltip;
        Shell_NotifyIconW(NIM_ADD, ref data);
    }

    /// <summary>Shows a Windows notification; <paramref name="clicked"/> runs when the user clicks on it. Call on the window's thread.</summary>
    public void Notify(string title, string text, Action clicked)
    {
        _notificationClicked = clicked;
        var data = Data();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = Shorten(title, 63);
        data.szInfo = Shorten(text, 255);
        data.dwInfoFlags = NIIF_USER;
        Shell_NotifyIconW(NIM_MODIFY, ref data);

        static string Shorten(string s, int length) => s.Length <= length ? s : s[..(length - 1)] + "…";
    }

    private NOTIFYICONDATAW Data() => new() { cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _hwnd, uID = 1 };

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
    {
        if (msg == CallbackMessage)
        {
            switch ((uint)lParam & 0xFFFF)
            {
                case WM_LBUTTONUP: _open(); break;
                case WM_RBUTTONUP: ShowMenu(); break;
                case NIN_BALLOONUSERCLICK: _notificationClicked?.Invoke(); break;
            }
            return 0;
        }
        if (msg == _taskbarCreated) Add(); // Explorer restarted
        if (msg == ShowRequest) _open();
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenuW(menu, MF_STRING, CmdOpen, "打开主窗口");
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        AppendMenuW(menu, MF_STRING, CmdExit, "退出");
        GetCursorPos(out var pt);
        SetForegroundWindow(_hwnd); // otherwise the menu does not close when clicking elsewhere
        var cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, 0, _hwnd, 0);
        PostMessageW(_hwnd, WM_NULL, 0, 0);
        DestroyMenu(menu);
        if (cmd == (int)CmdOpen) _open();
        else if (cmd == (int)CmdExit) _exit();
    }

    public void Dispose()
    {
        var data = Data();
        Shell_NotifyIconW(NIM_DELETE, ref data);
        RemoveWindowSubclass(_hwnd, _proc, SubclassId);
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint refData);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(nint hwnd, uint msg, uint action, nint changeFilterStruct);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint iconName);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}
