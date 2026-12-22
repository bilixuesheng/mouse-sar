using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>
/// A Win32 window that never shows, for what Windows only tells windows (the tray icon, the hotkey), so that this does
/// not need the main window. Top-level, because broadcasts reach only those. Belongs to the thread that makes it.
/// </summary>
internal sealed class HiddenWindow : IDisposable
{
    private const string ClassName = "MouseSarBackground";

    public HiddenWindow()
    {
        var instance = GetModuleHandleW(null);
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
            hInstance = instance, lpszClassName = ClassName,
        };
        RegisterClassExW(ref wc);
        Handle = CreateWindowExW(0x80 /* WS_EX_TOOLWINDOW */, ClassName, "", 0x80000000 /* WS_POPUP */, 0, 0, 0, 0, 0, 0, instance, 0);
        if (Handle == 0) throw new InvalidOperationException($"CreateWindowEx: {Marshal.GetLastPInvokeError()}");
    }

    public nint Handle { get; }

    public void Dispose() => DestroyWindow(Handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false)] private static extern nint GetProcAddress(nint module, string name);
}
