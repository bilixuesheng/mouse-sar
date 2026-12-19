using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>Keyboard half of the real desktop port adapter: virtual keys and KEYEVENTF_UNICODE text via SendInput.</summary>
internal sealed partial class Win32DesktopPort
{
    private const uint KeyEventExtendedKey = 0x0001;
    private const uint KeyEventUnicode = 0x0004;
    private const ushort VkReturn = 0x0D;

    // Keys whose scan code needs the E0 prefix: arrows, Insert/Delete/Home/End/PageUp/PageDown, Win, Apps, etc.
    private static readonly HashSet<int> ExtendedKeys =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E,
        0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5,
    ];

    public void TypeText(string text)
    {
        var inputs = new List<INPUT>();
        foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (c == '\n')
            {
                inputs.Add(VirtualKey(VkReturn, keyUp: false));
                inputs.Add(VirtualKey(VkReturn, keyUp: true));
                continue;
            }
            // Each UTF-16 code unit (surrogate halves included) goes as its own Unicode key stroke.
            inputs.Add(Key(0, c, KeyEventUnicode));
            inputs.Add(Key(0, c, KeyEventUnicode | KeyEventKeyUp));
        }
        if (inputs.Count > 0) Send(inputs.ToArray());
    }

    public void PressKey(int key) => Send(VirtualKey((ushort)key, keyUp: false));

    public void ReleaseKey(int key) => Send(VirtualKey((ushort)key, keyUp: true));

    private static INPUT VirtualKey(ushort key, bool keyUp)
    {
        var flags = (ExtendedKeys.Contains(key) ? KeyEventExtendedKey : 0) | (keyUp ? KeyEventKeyUp : 0);
        return Key(key, (ushort)MapVirtualKey(key, 0), flags);
    }

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = InputKeyboard,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } },
    };

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);
}
