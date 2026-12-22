using System.Runtime.InteropServices;
using MouseSar.Core.Settings;

namespace MouseSar.App;

/// <summary>
/// One system-wide hotkey (RegisterHotKey) delivered to a window's HWND: the <see cref="HiddenWindow"/>'s, so it works
/// whether or not the main window exists. Used for 一键断开.
/// </summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const uint WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int HotkeyId = 0x4D53;
    private const nuint SubclassId = 0x4D534B48;

    private readonly nint _hwnd;
    private readonly Action _pressed;
    private readonly SubclassProc _proc; // kept alive: native code holds a pointer to it
    private bool _registered;

    public GlobalHotkey(nint hwnd, Action pressed)
    {
        _hwnd = hwnd;
        _pressed = pressed;
        _proc = WndProc;
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
    }

    /// <summary>Registers <paramref name="hotkey"/>, replacing the previous one; false if another program owns it.</summary>
    public bool Register(Hotkey hotkey)
    {
        Unregister();
        _registered = RegisterHotKey(_hwnd, HotkeyId, (uint)hotkey.Modifiers | MOD_NOREPEAT, (uint)hotkey.Key);
        return _registered;
    }

    private void Unregister()
    {
        if (_registered) UnregisterHotKey(_hwnd, HotkeyId);
        _registered = false;
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
    {
        if (msg == WM_HOTKEY && wParam == HotkeyId)
        {
            _pressed();
            return 0;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        Unregister();
        RemoveWindowSubclass(_hwnd, _proc, SubclassId);
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData);

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint refData);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
}
