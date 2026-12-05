// Ported from FRAME Advanced Capture 0.2.1 (src/AdvancedCapture.Core/HotkeyCombo.cs); namespace changed only.
namespace Frame.Core;

/// <summary>Modifier keys of a global shortcut. The values equal the Win32 MOD_* flags, so they can be passed to RegisterHotKey unchanged.</summary>
[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

/// <summary>The functions next to the screen selector that can have a global shortcut: smart screenshot, entire desktop, drag a still (screenshot of a dragged area) and drag a video (record a dragged area).</summary>
public enum ScreenshotAction { Smart, Desktop, DragStill, DragVideo }

/// <summary>
/// A global keyboard shortcut (modifiers + one key), stored as text such as "Ctrl+Shift+S". Supported keys: letters, digits, F1-F24, a few navigation keys, Print Screen and
/// the layout-dependent "OEM" keys (the keys that carry Å, Ø, Æ, ¨, + and similar on a Norwegian keyboard). An OEM key is stored under a fixed name (Oem1..Oem8, Oem102,
/// OemPlus, OemComma, OemMinus, OemPeriod) and shown with the character it has on the current layout (see <see cref="KeyDisplay"/>). A shortcut needs at least one modifier so ordinary typing is never hijacked, except F-keys and
/// Print Screen, which work alone. Contains no Windows calls.
/// </summary>
public sealed record HotkeyCombo(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const int PrintScreen = 0x2C;

    /// <summary>Set by the application: the character a virtual key has on the current keyboard layout (e.g. "Å" for the key right of P on a Norwegian keyboard), or null when unknown.</summary>
    public static Func<int, string?>? KeyDisplay { get; set; }

    /// <summary>True when the key is supported and the modifier rule is met.</summary>
    public bool IsValid => KeyName(VirtualKey) != null && (Modifiers != HotkeyModifiers.None || AllowedAlone(VirtualKey));

    static bool AllowedAlone(int vk) => vk is >= 0x70 and <= 0x87 or PrintScreen;

    /// <summary>Display name of a supported virtual-key code, or null when the key is not supported.</summary>
    public static string? KeyName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        0x20 => "Space", 0x0D => "Enter", 0x2D => "Insert", 0x2E => "Delete", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
        0xBA => "Oem1", 0xBB => "OemPlus", 0xBC => "OemComma", 0xBD => "OemMinus", 0xBE => "OemPeriod", 0xBF => "Oem2", 0xC0 => "Oem3",
        0xDB => "Oem4", 0xDC => "Oem5", 0xDD => "Oem6", 0xDE => "Oem7", 0xDF => "Oem8", 0xE2 => "Oem102",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x2C => "PrintScreen", 0x13 => "Pause",
        _ => null
    };

    /// <summary>"Ctrl+Alt+Shift+Win+Key" in that order, e.g. "Ctrl+Shift+S".</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey) ?? "?");
        return string.Join('+', parts);
    }

    /// <summary>The shortcut as the user reads it: like <see cref="ToString"/>, but an OEM key shows its character on the current layout, e.g. "Alt+Å".</summary>
    public string Display()
    {
        string key = KeyName(VirtualKey) ?? "?";
        if (VirtualKey is >= 0xBA and <= 0xE2 && KeyDisplay?.Invoke(VirtualKey) is { Length: > 0 } shown) key = shown;
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(key);
        return string.Join('+', parts);
    }

    /// <summary>Reads text such as "ctrl + shift + s" (any order of modifiers, any case). Returns null for empty, unknown or invalid shortcuts.</summary>
    public static HotkeyCombo? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tokens = text.Split('+', StringSplitOptions.TrimEntries);
        if (tokens.Length == 0 || tokens.Any(t => t.Length == 0)) return null;
        var modifiers = HotkeyModifiers.None;
        foreach (var token in tokens[..^1])
        {
            var flag = token.ToLowerInvariant() switch { "ctrl" or "control" => HotkeyModifiers.Control, "alt" => HotkeyModifiers.Alt, "shift" => HotkeyModifiers.Shift, "win" or "windows" => HotkeyModifiers.Windows, _ => HotkeyModifiers.None };
            if (flag == HotkeyModifiers.None || modifiers.HasFlag(flag)) return null;
            modifiers |= flag;
        }
        string key = tokens[^1]; int vk = -1;
        for (int code = 0; code < 256 && vk < 0; code++) if (KeyName(code) is { } name && name.Equals(key, StringComparison.OrdinalIgnoreCase)) vk = code;
        if (vk < 0) return null;
        var combo = new HotkeyCombo(modifiers, vk);
        return combo.IsValid ? combo : null;
    }
}
