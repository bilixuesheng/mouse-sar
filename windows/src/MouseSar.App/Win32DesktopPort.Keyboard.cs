using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>Keyboard half of the real desktop port adapter: virtual keys and KEYEVENTF_UNICODE text via SendInput.</summary>
internal sealed partial class Win32DesktopPort
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventExtendedKey = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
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
        var inputs = new List<KeyboardInput>();
        foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (c == '\n')
            {
                inputs.Add(VirtualKey(VkReturn, keyUp: false));
                inputs.Add(VirtualKey(VkReturn, keyUp: true));
                continue;
            }
            // Each UTF-16 code unit (surrogate halves included) goes as its own Unicode key stroke.
            inputs.Add(new KeyboardInput { type = InputKeyboard, ki = new KEYBDINPUT { wScan = c, dwFlags = KeyEventUnicode } });
            inputs.Add(new KeyboardInput { type = InputKeyboard, ki = new KEYBDINPUT { wScan = c, dwFlags = KeyEventUnicode | KeyEventKeyUp } });
        }
        Send(inputs.ToArray());
    }

    public void PressKey(int key) => Send([VirtualKey((ushort)key, keyUp: false)]);

    public void ReleaseKey(int key) => Send([VirtualKey((ushort)key, keyUp: true)]);

    private static KeyboardInput VirtualKey(ushort key, bool keyUp)
    {
        var flags = (ExtendedKeys.Contains(key) ? KeyEventExtendedKey : 0) | (keyUp ? KeyEventKeyUp : 0);
        return new KeyboardInput
        {
            type = InputKeyboard,
            ki = new KEYBDINPUT { wVk = key, wScan = (ushort)MapVirtualKey(key, 0), dwFlags = flags },
        };
    }

    private static void Send(KeyboardInput[] inputs)
    {
        Debug.Assert(Marshal.SizeOf<KeyboardInput>() == Marshal.SizeOf<INPUT>());
        if (inputs.Length > 0) SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<KeyboardInput>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, KeyboardInput[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    /// <summary>
    /// A Win32 INPUT carrying a KEYBDINPUT. The two trailing uints pad it to the size of the union's largest member
    /// (MOUSEINPUT is 8 bytes larger than KEYBDINPUT on both 32- and 64-bit), so cbSize equals sizeof(INPUT).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public uint type;
        public KEYBDINPUT ki;
        private uint _pad1;
        private uint _pad2;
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
