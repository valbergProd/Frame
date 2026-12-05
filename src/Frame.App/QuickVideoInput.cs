using System.Runtime.InteropServices;
using D = System.Drawing;

namespace Frame.App;

/// <summary>
/// Input while "Drag and capture video" records: a right click inside the recorded frame, or Enter, ends and saves the recording, Esc cancels it (the recording is discarded).
/// Both are caught with low-level mouse and keyboard hooks, because the recorded program (not FRAME) has the focus. A caught click (down and up) and a caught Esc are not passed on, so they
/// do not also click or close something in the recorded program. The hooks exist only while the recording runs and are removed by <see cref="Dispose"/>. They run on the thread that created them
/// (the window thread) and only post to the callbacks; nothing heavy happens inside a hook.
/// </summary>
sealed class RecordingInputHook : IDisposable
{
    delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
    [StructLayout(LayoutKind.Sequential)] struct MouseHook { public int X, Y; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyHook { public uint VkCode, ScanCode, Flags, Time; public nint Extra; }

    const int KeyboardLL = 13, MouseLL = 14, WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105, WmRButtonDown = 0x204, WmRButtonUp = 0x205, VkEscape = 0x1B, VkReturn = 0x0D;
    /// <summary>Clicks this soon after the recording started are ignored: the button release that ended the drag must never stop it at once.</summary>
    public const int GraceMs = 600;

    readonly D.Rectangle area; readonly Action click, cancel; readonly long armedAt;
    readonly HookProc mouseProc, keyProc;   // kept in fields so the delegates are not collected while hooked
    nint mouseHook, keyHook;
    bool clickDown, escDown, enterDown, fired;

    /// <summary>The areas in screen pixels (the same coordinates as the red frame); <paramref name="click"/> and <paramref name="cancel"/> are called once, from inside the hook, and must only post work.</summary>
    public RecordingInputHook(D.Rectangle area, Action click, Action cancel)
    {
        this.area = area; this.click = click; this.cancel = cancel; armedAt = Environment.TickCount64 + GraceMs;
        mouseProc = Mouse; keyProc = Key;
        nint module = GetModuleHandle(null);
        mouseHook = SetWindowsHookEx(MouseLL, mouseProc, module, 0); keyHook = SetWindowsHookEx(KeyboardLL, keyProc, module, 0);
        Installed = mouseHook != 0 && keyHook != 0;
        if (!Installed) DiagnosticLog.Warning("advanced-video", "The click/Esc hooks for the recording could not be installed (error " + Marshal.GetLastWin32Error() + "); stop with the chip, the button or the shortcut");
    }
    public bool Installed { get; }

    nint Mouse(int code, nint wParam, nint lParam)
    {
        try
        {
            if (code >= 0)
            {
                int message = (int)wParam;
                if (message == WmRButtonDown && !fired)
                {
                    var info = Marshal.PtrToStructure<MouseHook>(lParam);
                    if (Environment.TickCount64 >= armedAt && area.Contains(info.X, info.Y)) { clickDown = true; fired = true; click(); return 1; }
                }
                else if (message == WmRButtonUp && clickDown) { clickDown = false; return 1; }   // the release of the click that stopped the recording
            }
        }
        catch (Exception e) when (e is AccessViolationException or InvalidOperationException or ArgumentException) { }
        return CallNextHookEx(mouseHook, code, wParam, lParam);
    }

    nint Key(int code, nint wParam, nint lParam)
    {
        try
        {
            if (code >= 0)
            {
                int message = (int)wParam; var info = Marshal.PtrToStructure<KeyHook>(lParam);
                if (info.VkCode == VkReturn)
                {
                    if (message is WmKeyDown or WmSysKeyDown) { if (!fired && Environment.TickCount64 >= armedAt) { fired = true; enterDown = true; click(); return 1; } if (enterDown) return 1; }
                    else if (message is WmKeyUp or WmSysKeyUp && enterDown) { enterDown = false; return 1; }
                }
                else if (info.VkCode == VkEscape)
                {
                    if (message is WmKeyDown or WmSysKeyDown) { if (!fired) { fired = true; escDown = true; cancel(); return 1; } if (escDown) return 1; }
                    else if (message is WmKeyUp or WmSysKeyUp && escDown) { escDown = false; return 1; }
                }
            }
        }
        catch (Exception e) when (e is AccessViolationException or InvalidOperationException or ArgumentException) { }
        return CallNextHookEx(keyHook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (mouseHook != 0) { UnhookWindowsHookEx(mouseHook); mouseHook = 0; }
        if (keyHook != 0) { UnhookWindowsHookEx(keyHook); keyHook = 0; }
    }
}
