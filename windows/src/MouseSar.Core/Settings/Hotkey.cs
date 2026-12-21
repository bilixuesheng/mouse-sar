namespace MouseSar.Core.Settings;

/// <summary>Modifier keys of a global hotkey. Values match RegisterHotKey's MOD_* flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A global hotkey such as 一键断开's default Ctrl+Alt+Shift+D: at least one modifier other than Shift alone, plus
/// one ordinary key (Windows virtual-key code). Written as text like "Ctrl+Alt+Shift+D" in the settings file.
/// </summary>
public sealed record Hotkey(HotkeyModifiers Modifiers, int Key)
{
    public static readonly Hotkey DisconnectAllDefault = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 'D');

    private static readonly (HotkeyModifiers Flag, string Name)[] ModifierNames =
        [(HotkeyModifiers.Ctrl, "Ctrl"), (HotkeyModifiers.Alt, "Alt"), (HotkeyModifiers.Shift, "Shift"), (HotkeyModifiers.Win, "Win")];

    private static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Tab"] = 0x09, ["Backspace"] = 0x08,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Pause"] = 0x13,
    };

    /// <summary>Builds a hotkey from a key press; null when it cannot be a hotkey (no modifier, Shift only, a modifier key).</summary>
    public static Hotkey? FromKeyPress(HotkeyModifiers modifiers, int key)
    {
        var hotkey = new Hotkey(modifiers, key);
        return hotkey.IsValid ? hotkey : null;
    }

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = DisconnectAllDefault;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            var modifier = ModifierNames.FirstOrDefault(m => m.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (modifier.Name is not null)
            {
                modifiers |= modifier.Flag;
                continue;
            }
            if (key is not null) return false;
            key = KeyCode(part);
            if (key is null) return false;
        }
        var parsed = new Hotkey(modifiers, key ?? 0);
        if (!parsed.IsValid) return false;
        hotkey = parsed;
        return true;
    }

    private bool IsValid =>
        Modifiers != HotkeyModifiers.None && Modifiers != HotkeyModifiers.Shift && KeyName(Key) is not null;

    public override string ToString() =>
        string.Join('+', ModifierNames.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Name).Append(KeyName(Key) ?? $"0x{Key:X2}"));

    private static int? KeyCode(string name)
    {
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24)
            return 0x70 + f - 1;
        return NamedKeys.TryGetValue(name, out var vk) ? vk : null;
    }

    private static string? KeyName(int key) => key switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
        >= 0x70 and <= 0x87 => $"F{key - 0x70 + 1}",
        _ => NamedKeys.FirstOrDefault(kv => kv.Value == key).Key,
    };
}
