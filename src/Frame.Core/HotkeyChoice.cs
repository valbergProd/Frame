namespace Frame.Core;

// Which shortcuts FRAME may register globally (RegisterHotKey consumes the key system-wide, also in games and text fields).
// Single keys are allowed only where they do not take a normal key away: F1–F24, Pause, Scroll Lock, Print Screen.
// Mouse buttons can be shortcuts too (they are caught by FRAME's own mouse hook, see HotkeyMouse): the middle button and the side buttons (Mouse 4,
// Mouse 5) alone or with Ctrl/Alt/Shift/Win, and combinations of mouse buttons (one held while another is pressed, for example Right + Left).
public static class HotkeyChoice
{
    static bool IsModifierKey(uint k) => k is 16 or 17 or 18 or 91 or 92 or (>= 160 and <= 165);
    // Letters, digits, space, Enter, Tab, Backspace, navigation/editing keys, numpad and punctuation.
    public static bool IsTypingKey(uint k) => k is 8 or 9 or 13 or 32 or (>= 33 and <= 46) or (>= 48 and <= 57) or (>= 65 and <= 90) or (>= 96 and <= 111) or (>= 186 and <= 192) or (>= 219 and <= 223) or 226;
    // Print Screen (44) may be bound on its own when the user chooses to: it takes no typing key away. Windows may already use it for the Snipping Tool; then registration fails and the user is told.
    // F12 alone is allowed as well; Windows keeps it for debuggers, so on some PCs its registration can fail, and then the user is told the same way.
    public static bool SafeAlone(uint k) => k is (>= 112 and <= 135) || k is 19 or 145 or 44;
    // Combinations Windows or every app relies on (Alt+F4, Alt+Tab, Alt+Esc, Alt+Space, Ctrl+Esc, Ctrl+Shift+Esc, Ctrl+Alt+Del).
    static readonly (uint Modifiers, uint Key)[] Reserved = [(1, 115), (1, 9), (1, 27), (1, 32), (2, 27), (6, 27), (3, 46)];

    public static Hotkey Create(string action, uint modifiers, uint key, IEnumerable<Hotkey> others)
    {
        uint keyboard = modifiers & HotkeyMouse.KeyboardMask, held = modifiers & HotkeyMouse.HeldMask;
        if ((modifiers & ~(HotkeyMouse.KeyboardMask | HotkeyMouse.HeldMask)) != 0) throw new ArgumentException("Unsupported modifier.");
        if (HotkeyMouse.IsMouse(key))
        {
            if ((held & HotkeyMouse.Flag(key)) != 0) throw new ArgumentException("Press another mouse button.");
            if (key is HotkeyMouse.Left or HotkeyMouse.Right && held == 0)
                throw new ArgumentException("The left or right button on its own (also with Ctrl, Alt or Shift) is needed for normal clicking. Hold another mouse button and press it (for example Right + Left), or use the middle or a side button.");
        }
        else
        {
            if (held != 0) throw new ArgumentException("Hold mouse buttons only together with another mouse button.");
            if (key == 27) throw new ArgumentException("Esc cancels. Choose another key.");
            if (key is 0 or > 254 || IsModifierKey(key)) throw new ArgumentException("Press a key.");
            if (keyboard == 0 && !SafeAlone(key)) throw new ArgumentException("On its own this key would stop working in games and typing. Add Ctrl, Alt or Shift, or use an F key.");
            if (keyboard == 4 && IsTypingKey(key)) throw new ArgumentException("Shift + this key is needed for typing. Add Ctrl or Alt.");
            if (Reserved.Contains((keyboard, key))) throw new ArgumentException("Reserved by Windows. Choose another combination.");
        }
        if (others.Any(h => h.Modifiers == modifiers && h.Key == key)) throw new ArgumentException("Already used by another FRAME action.");
        return new(action, modifiers, key);
    }
}

/// <summary>
/// Mouse buttons as shortcuts. The button that triggers is stored as <see cref="Hotkey.Key"/> with its Windows virtual-key code (1 left, 2 right, 4 middle, 5 Mouse 4, 6 Mouse 5);
/// mouse buttons that must already be held down are stored as flags in <see cref="Hotkey.Modifiers"/> above the keyboard modifiers (Alt 1, Ctrl 2, Shift 4, Win 8).
/// Settings files of earlier versions never contain these values, so nothing changes for them.
/// </summary>
public static class HotkeyMouse
{
    public const uint Left = 1, Right = 2, Middle = 4, Side1 = 5, Side2 = 6;
    public const uint KeyboardMask = 0xF, HeldMask = 0x1F00;
    public static bool IsMouse(uint key) => key is Left or Right or Middle or Side1 or Side2;
    public static bool IsMouse(Hotkey h) => h.Key != 0 && IsMouse(h.Key);
    /// <summary>The "held" flag of a button (0 for a key that is not a mouse button).</summary>
    public static uint Flag(uint key) => key switch { Left => 0x100, Right => 0x200, Middle => 0x400, Side1 => 0x800, Side2 => 0x1000, _ => 0 };
    public static readonly uint[] Buttons = [Left, Right, Middle, Side1, Side2];
    public static string Label(uint key) => key switch { Left => "Left mouse", Right => "Right mouse", Middle => "Middle mouse", Side1 => "Mouse 4", Side2 => "Mouse 5", _ => "" };
    /// <summary>The held buttons as text, each followed by " + " (empty when none), in a fixed order.</summary>
    public static string HeldLabel(uint modifiers) => string.Concat(Buttons.Where(b => (modifiers & Flag(b)) != 0).Select(b => Label(b) + " + "));
}
