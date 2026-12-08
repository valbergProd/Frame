using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Frame.App;

// Diagnostics (--mouse-hotkey-test <json> --data <isolated folder>): mouse-button shortcuts and F12 alone. Real (injected) mouse input over a test window:
// Mouse 4 alone fires its action and never reaches the window; Right + Left fires and the window gets neither the left press nor the right release (no context
// menu); a plain left click and an unassigned Mouse 5 reach the window and fire nothing; while a shortcut field listens, nothing fires. The shortcut field takes
// Mouse 4 and Right + Left like a key. F12 alone can be saved. Quick capture actions are observed (QuickObserver), nothing is captured.
public partial class MainWindow
{
    async Task MouseHotkeyTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool ok, object? detail = null) => results.Add(new { name, passed = ok, detail });
        const uint LeftDown = 0x02, LeftUp = 0x04, RightDown = 0x08, RightUp = 0x10, XDown = 0x80, XUp = 0x100;
        var fired = new List<string>(); QuickObserver = a => fired.Add(a);
        Window? target = null;
        try
        {
            Check("Isolated data folder", args.Contains("--data"));
            // the window under the pointer counts what reaches it
            var seen = new List<string>();
            var surface = new Border { Background = Brushes.DimGray };
            target = new Window { Title = "Mouse shortcut test", Width = 300, Height = 200, Left = 200, Top = 200, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Topmost = true, Content = surface };
            target.PreviewMouseDown += (_, e) => seen.Add(e.ChangedButton + " down"); target.PreviewMouseUp += (_, e) => seen.Add(e.ChangedButton + " up");
            target.Show(); await Task.Delay(500);
            if (!GetWindowRect(new WindowInteropHelper(target).Handle, out var r)) throw new InvalidOperationException("no bounds");
            SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2); await Task.Delay(200);
            async Task Input(params (uint Flags, int Data)[] steps) { foreach (var (f, d) in steps) { mouse_event(f, 0, 0, d, 0); await Task.Delay(60); } await Task.Delay(400); }

            // set the shortcuts the normal way (as the shortcut field does after a press)
            SaveHotkey(HotkeyChoice.Create(QuickCaptureHotkeys.Smart, 0, HotkeyMouse.Side1, settings.Hotkeys.Where(h => h.Action != QuickCaptureHotkeys.Smart)));
            SaveHotkey(HotkeyChoice.Create(QuickCaptureHotkeys.CopyText, HotkeyMouse.Flag(HotkeyMouse.Right), HotkeyMouse.Left, settings.Hotkeys.Where(h => h.Action != QuickCaptureHotkeys.CopyText)));
            Check("Mouse shortcuts are saved and shown by name", FormatHotkey(settings.Hotkeys.First(h => h.Action == QuickCaptureHotkeys.Smart)) == "Mouse 4" && FormatHotkey(settings.Hotkeys.First(h => h.Action == QuickCaptureHotkeys.CopyText)) == "Right mouse + Left mouse" && SettingsStore.Load(configPath).Hotkeys.Any(h => h.Action == QuickCaptureHotkeys.Smart && h.Key == HotkeyMouse.Side1) && mouseHotkeys?.Installed == true,
                settings.Hotkeys.Where(h => HotkeyMouse.IsMouse(h)).Select(h => h.Action + "=" + FormatHotkey(h)).ToArray());

            fired.Clear(); seen.Clear(); await Input((XDown, 1), (XUp, 1));
            Check("Mouse 4 fires its action, and the press never reaches the program under the pointer", fired.SequenceEqual([QuickCaptureHotkeys.Smart]) && !seen.Any(s => s.StartsWith("XButton1")), new { fired = fired.ToArray(), seen = seen.ToArray() });

            fired.Clear(); seen.Clear(); await Input((RightDown, 0), (LeftDown, 0), (LeftUp, 0), (RightUp, 0));
            Check("Right + Left fires; the left press and the right release do not reach the program (no context menu)", fired.SequenceEqual([QuickCaptureHotkeys.CopyText]) && !seen.Contains("Left down") && !seen.Contains("Right up"), new { fired = fired.ToArray(), seen = seen.ToArray() });

            fired.Clear(); seen.Clear(); await Input((LeftDown, 0), (LeftUp, 0), (XDown, 2), (XUp, 2), (RightDown, 0), (RightUp, 0));
            Check("A plain left click, an unassigned Mouse 5 and a plain right click reach the program and fire nothing", fired.Count == 0 && seen.Contains("Left down") && seen.Contains("Left up") && seen.Contains("XButton2 down") && seen.Contains("Right up"), new { fired = fired.ToArray(), seen = seen.ToArray() });

            hotkeyCaptureActive = true; fired.Clear(); seen.Clear(); await Input((XDown, 1), (XUp, 1)); hotkeyCaptureActive = false;
            Check("While a shortcut field listens, Mouse 4 fires nothing and reaches the window", fired.Count == 0 && seen.Contains("XButton1 down"), new { fired = fired.ToArray(), seen = seen.ToArray() });

            // the shortcut field: a click opens it, the next mouse press is taken like a key
            QuickClick(this, new RoutedEventArgs()); Show(); await Task.Delay(400);
            var box = QuickPage.Descendants<Button>().First(b => b.Tag is Hotkey h && h.Action == QuickCaptureHotkeys.DragStill);
            var note = ((StackPanel)box.Parent).Children.OfType<TextBlock>().First();
            BeginHotkeyEdit(box, note);
            HotkeyEditMouseDown(this, new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.XButton2) { RoutedEvent = PreviewMouseDownEvent });
            Check("The shortcut field takes Mouse 5 like a key", settings.Hotkeys.First(h => h.Action == QuickCaptureHotkeys.DragStill) is { Key: HotkeyMouse.Side2, Modifiers: 0 } && box.Content as string == "Mouse 5", box.Content);
            BeginHotkeyEdit(box, note);
            HotkeyEditMouseDown(this, new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = PreviewMouseDownEvent });
            bool waits = (box.Content as string)?.Contains("Right mouse + ") == true && settings.Hotkeys.First(h => h.Action == QuickCaptureHotkeys.DragStill).Key == HotkeyMouse.Side2;
            EndHotkeyEdit();
            Check("The right button alone waits for a second button and changes nothing", waits);

            // F12 alone
            string? f12 = null; try { SaveHotkey(HotkeyChoice.Create("Open", 0, 123, settings.Hotkeys.Where(h => h.Action != "Open"))); } catch (InvalidOperationException e) { f12 = e.Message; }
            Check("F12 alone can be chosen and saved", f12 == null && settings.Hotkeys.First(h => h.Action == "Open").Key == 123, f12 ?? FormatHotkey(settings.Hotkeys.First(h => h.Action == "Open")));
            // F12 pressed for real (injected): fires Open once (also when held: repeats are swallowed), and the key does not reach the window
            var opened = 0; var keysSeen = new List<string>(); target.PreviewKeyDown += (_, e) => keysSeen.Add(e.Key.ToString()); target.Activate(); await Task.Delay(300);
            QuickObserver = null; int before = hotkeyGate.GetHashCode(); fired.Clear();
            var openWatch = new System.Diagnostics.Stopwatch(); Activated += (_, _) => opened++;
            Hide(); await Task.Delay(300); target.Activate(); await Task.Delay(300);
            keybd_event(0x7B, 0, 0, 0); await Task.Delay(50); keybd_event(0x7B, 0, 0, 0); await Task.Delay(50); keybd_event(0x7B, 0, 2, 0); await Task.Delay(800);
            Check("Pressing F12 opens FRAME (the Open action) and the key does not reach the program in front", IsVisible && !keysSeen.Contains("F12"), new { visible = IsVisible, keys = keysSeen.ToArray() });
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally
        {
            QuickObserver = null; target?.Close();
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(x => (bool)x.GetType().GetProperty("passed")!.GetValue(x)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
