using System.Runtime.InteropServices;

namespace Frame.App;

/// <summary>
/// Mouse-button shortcuts (HotkeyMouse in Frame.Core): Windows' RegisterHotKey knows keyboard keys only, so the mouse buttons are watched with a low-level mouse hook.
/// The hook runs on its own thread with its own message loop, so a busy FRAME window can never make the mouse lag; it exists only while at least one mouse shortcut is set.
/// It keeps track of which buttons are down. When a button goes down and the buttons already held plus Ctrl/Alt/Shift/Win match a shortcut, that press and its release (and the
/// release of the held buttons, so a held right button does not open a context menu afterwards) are not passed on to the program under the pointer, and the action is fired.
/// Every other mouse event goes on unchanged. Paused while a shortcut is being edited in FRAME.
/// F12 is handled here too (a low-level keyboard hook): Windows keeps F12 for debuggers and refuses to register it as a hotkey (error 1409), so a shortcut with F12
/// is watched like a mouse button. Its press (and its repeats and release) are then not passed on; every other key goes on unchanged.
/// </summary>
sealed class MouseHotkeys : IDisposable
{
    delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern int GetMessage(out Msg msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MouseHook { public int X, Y; public uint Data, Flags, Time; public nint Extra; }
    const int MouseLL = 14, KeyboardLL = 13; const uint WmQuit = 0x12, F12 = 0x7B;
    [StructLayout(LayoutKind.Sequential)] struct KeyHook { public uint VkCode, ScanCode, Flags, Time; public nint Extra; }
    /// <summary>Shortcuts watched by these hooks instead of RegisterHotKey: mouse buttons, and F12.</summary>
    public static bool Hooked(Hotkey h) => HotkeyMouse.IsMouse(h) || h.Key == F12;

    readonly Action<string> fire; readonly Func<bool> paused;
    readonly HookProc proc, keyProc;   // kept in fields so the delegates are not collected while hooked
    Thread? thread; uint threadId; nint hook, keyHook;
    volatile Hotkey[] watched = [];
    uint down, swallowUp, trigger;   // used on the hook thread only
    bool f12Down;
    /// <summary>True from the press of a hooked shortcut until its trigger (the button or F12) is let go: Drag and copy text (OCR) follows the pointer while it is held.</summary>
    public volatile bool TriggerHeld;

    /// <param name="fire">Called on the hook thread with the action; it must only post the work (it may not block the mouse).</param>
    public MouseHotkeys(Action<string> fire, Func<bool> paused) { this.fire = fire; this.paused = paused; proc = Proc; keyProc = KeyProc; }

    public bool Installed => hook != 0 || keyHook != 0;

    /// <summary>The shortcuts to watch (keyboard ones are ignored). The hook is installed when there is at least one mouse shortcut and removed when there is none.</summary>
    public void Update(IEnumerable<Hotkey> hotkeys)
    {
        var next = hotkeys.Where(Hooked).ToArray();
        bool restart = thread != null && next.Any(h => h.Key == F12) != watched.Any(h => h.Key == F12) || next.Any(HotkeyMouse.IsMouse) != watched.Any(HotkeyMouse.IsMouse);
        if (restart) Stop();
        watched = next;
        if (watched.Length > 0 && thread == null) Start();
        else if (watched.Length == 0 && thread != null) Stop();
    }

    void Start()
    {
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            if (watched.Any(HotkeyMouse.IsMouse)) { hook = SetWindowsHookEx(MouseLL, proc, GetModuleHandle(null), 0); if (hook == 0) DiagnosticLog.Warning("hotkeys", "The mouse shortcut hook could not be installed (error " + Marshal.GetLastWin32Error() + ")."); }
            if (watched.Any(h => h.Key == F12)) { keyHook = SetWindowsHookEx(KeyboardLL, keyProc, GetModuleHandle(null), 0); if (keyHook == 0) DiagnosticLog.Warning("hotkeys", "The F12 shortcut hook could not be installed (error " + Marshal.GetLastWin32Error() + ")."); }
            ready.Set();
            while (GetMessage(out _, 0, 0, 0) > 0) { }   // the hook needs a message loop on its thread
            if (hook != 0) UnhookWindowsHookEx(hook); hook = 0;
            if (keyHook != 0) UnhookWindowsHookEx(keyHook); keyHook = 0;
        }) { IsBackground = true, Name = "FRAME mouse shortcuts" };
        thread.Start(); ready.Wait(2000);
    }

    void Stop()
    {
        var running = thread; thread = null; if (running == null) return;
        PostThreadMessage(threadId, WmQuit, 0, 0); running.Join(2000);
    }

    static uint KeyboardModifiers() =>
        (GetAsyncKeyState(0x12) < 0 ? 1u : 0) | (GetAsyncKeyState(0x11) < 0 ? 2u : 0) | (GetAsyncKeyState(0x10) < 0 ? 4u : 0) | (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0 ? 8u : 0);

    nint Proc(int code, nint wParam, nint lParam)
    {
        if (code < 0) return CallNextHookEx(hook, code, wParam, lParam);
        uint message = (uint)wParam, button = 0; bool isDown = false;
        switch (message)
        {
            case 0x201: button = HotkeyMouse.Left; isDown = true; break;   case 0x202: button = HotkeyMouse.Left; break;
            case 0x204: button = HotkeyMouse.Right; isDown = true; break;  case 0x205: button = HotkeyMouse.Right; break;
            case 0x207: button = HotkeyMouse.Middle; isDown = true; break; case 0x208: button = HotkeyMouse.Middle; break;
            case 0x20B: case 0x20C:
                var data = Marshal.PtrToStructure<MouseHook>(lParam).Data >> 16;
                button = data == 1 ? HotkeyMouse.Side1 : data == 2 ? HotkeyMouse.Side2 : 0; isDown = message == 0x20B; break;
        }
        if (button == 0) return CallNextHookEx(hook, code, wParam, lParam);   // moves and wheel: straight on
        uint flag = HotkeyMouse.Flag(button);
        if (isDown)
        {
            uint held = down & ~flag; down |= flag;
            if (!paused())
            {
                uint keyboard = KeyboardModifiers();
                foreach (var h in watched)
                    if (h.Key == button && (h.Modifiers & HotkeyMouse.KeyboardMask) == keyboard && (h.Modifiers & HotkeyMouse.HeldMask) == held)
                    { swallowUp |= flag | held; trigger = flag; TriggerHeld = true; fire(h.Action); return 1; }
            }
        }
        else
        {
            down &= ~flag;
            if (flag == trigger) { trigger = 0; TriggerHeld = false; }
            if ((swallowUp & flag) != 0) { swallowUp &= ~flag; return 1; }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    nint KeyProc(int code, nint wParam, nint lParam)
    {
        if (code < 0) return CallNextHookEx(keyHook, code, wParam, lParam);
        var key = Marshal.PtrToStructure<KeyHook>(lParam);
        if (key.VkCode != F12) return CallNextHookEx(keyHook, code, wParam, lParam);
        uint message = (uint)wParam; bool isDown = message is 0x100 or 0x104;
        if (isDown)
        {
            if (f12Down) return 1;   // a held key repeats: swallowed, fired once
            if (!paused())
            {
                uint keyboard = KeyboardModifiers();
                foreach (var h in watched) if (h.Key == F12 && h.Modifiers == keyboard) { f12Down = true; TriggerHeld = true; fire(h.Action); return 1; }
            }
        }
        else if (f12Down) { f12Down = false; TriggerHeld = false; return 1; }
        return CallNextHookEx(keyHook, code, wParam, lParam);
    }

    public void Dispose() => Stop();
}
