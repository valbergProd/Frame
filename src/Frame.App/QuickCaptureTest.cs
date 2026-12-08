using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using D = System.Drawing;

namespace Frame.App;

// --quick-capture-test <json> (isolated --data, optional --quick-import <advanced-settings.json>): validates Quick capture phase 2 against the real
// desktop: shortcuts set through the normal SaveHotkey path and pressed for real (SendInput-style key events through RegisterHotKey/WM_HOTKEY) while FRAME is
// hidden in the tray; the real smart screenshot overlay with a real mouse click on a test card (ported from Advanced's --smart-test, then run through the
// whole TakeQuickScreenshot path: hide/restore of FRAME's window, save as PNG); entire desktop; drag and capture still with a real mouse drag; cancel with
// Esc; the busy gate; the one-time import. No audio. The clipboard and the Windows Snipping Tool are not touched (switches); pictures go to the isolated
// stills folder. Takes over the mouse pointer for a few seconds, so keep the desktop idle.
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, nuint extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);

    // Like a shortcut press: a dispatcher operation. The overlays are modal, so the call must not run inside the test method itself.
    Task ViaDispatcher(string action) => Dispatcher.InvokeAsync(() => RunQuick(action)).Task.Unwrap();

    async Task QuickCaptureTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool ok, object? detail = null) => results.Add(new { name, passed = ok, detail });
        nint handle = new WindowInteropHelper(this).Handle;
        async Task Chord(byte[] modifiers, byte key, int waitMs = 400)
        {
            foreach (var m in modifiers) keybd_event(m, 0, 0, 0); keybd_event(key, 0, 0, 0); keybd_event(key, 0, 2, 0);
            foreach (var m in modifiers.Reverse()) keybd_event(m, 0, 2, 0);
            await Task.Delay(waitMs);
        }
        byte[] cas = [0x11, 0x12, 0x10]; // Ctrl+Alt+Shift
        var seen = new List<string>(); QuickObserver = a => seen.Add(a);
        async Task<bool> Pressed(byte key, string action)
        {
            int before = seen.Count; await Chord(cas, key);
            for (int i = 0; i < 40 && seen.Count == before; i++) await Task.Delay(50);
            return seen.Count == before + 1 && seen[^1] == action;
        }
        string stills = settings.EffectiveQuickStills;
        try
        {
            Check("Isolated data folder, stills folder inside it", Path.GetFullPath(configPath).StartsWith(Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(stills).StartsWith(Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase), new { data, stills });
            QuickCopyToClipboard = false; OpenSnippingToolAfterScreenshot = false;
            Left = 100; Top = 100; Width = 1280; Height = 800; ShowInTaskbar = true; Show(); await Task.Delay(400);

            // --- settings and the one-time import
            if (Array.IndexOf(args, "--quick-import") >= 0)
            {
                Check("Import ran once from the given file (flag set, notes recorded)", settings.QuickCaptureImported && QuickImportNotes.Count > 0, QuickImportNotes);
                Check("Imported folders and shortcuts are in the settings and in the saved file", SettingsStore.Load(configPath) is { } saved && saved.QuickCaptureImported && saved.QuickVideosDirectory == settings.QuickVideosDirectory && saved.Hotkeys.Any(h => h.Action == QuickCaptureHotkeys.Smart && h.Key != 0), new { settings.QuickVideosDirectory, settings.QuickStillsDirectory, hotkeys = settings.Hotkeys.Where(h => QuickCaptureHotkeys.IsQuick(h.Action)) });
                Check("Imported shortcuts are registered (incl. Advanced's old drag-video key)", hotkeys.ContainsValue(QuickCaptureHotkeys.Smart) && hotkeys.ContainsValue(QuickCaptureHotkeys.DragVideo), hotkeys);
                Check("Advanced's video settings were imported as Advanced capture's own, Shadow's untouched", settings.QuickCaptureVideoImported && settings.Fps == new Settings().Fps && settings.AdvancedFps == 30 && settings.AdvancedBitrateMbps == 12 && !settings.AdvancedRecordAudio);
            }
            else
            {
                Check("Without --quick-import nothing was imported and the real Advanced settings file was not read", !settings.QuickCaptureImported && QuickImportNotes.Count == 0);
                Check("Quick capture shortcuts default to not set", QuickCaptureHotkeys.Actions.All(a => settings.Hotkeys.Any(h => h.Action == a && h.Key == 0)));
            }

            // --- shortcuts: set through SaveHotkey (register first, persist), pressed for real while FRAME is hidden in the tray
            var smartKey = new Hotkey(QuickCaptureHotkeys.Smart, 7, 0x78); var desktopKey = new Hotkey(QuickCaptureHotkeys.Desktop, 7, 0x79); var dragKey = new Hotkey(QuickCaptureHotkeys.DragStill, 7, 0x77);
            foreach (var k in new[] { smartKey, desktopKey, dragKey }) SaveHotkey(k);
            Check("Shortcuts saved, registered and persisted (Ctrl+Alt+Shift+F9/F10/F8)", hotkeys.ContainsValue(QuickCaptureHotkeys.Smart) && hotkeys.ContainsValue(QuickCaptureHotkeys.Desktop) && hotkeys.ContainsValue(QuickCaptureHotkeys.DragStill)
                && SettingsStore.Load(configPath).Hotkeys.Where(h => QuickCaptureHotkeys.IsQuick(h.Action) && h.Key != 0).Count() >= 3, hotkeys);
            Check("Drag video is registered only when it has a shortcut", Array.IndexOf(args, "--quick-import") >= 0 ? hotkeys.ContainsValue(QuickCaptureHotkeys.DragVideo) : !hotkeys.ContainsValue(QuickCaptureHotkeys.DragVideo));
            string? duplicate = null; try { HotkeyChoice.Create(QuickCaptureHotkeys.DragStill, 7, 0x78, settings.Hotkeys.Where(h => h.Action != QuickCaptureHotkeys.DragStill)); } catch (ArgumentException e) { duplicate = e.Message; }
            Check("The same shortcut for two functions is refused", duplicate != null && duplicate.Contains("Already used"), duplicate);
            var blocker = (Mods: 7u, Key: 0x7Bu + 1); // Ctrl+Alt+Shift+F12 owned by another registration
            bool blockerOk = Native.RegisterHotKey(handle, 0x4AEE, blocker.Mods | 0x4000, blocker.Key); string? taken = null;
            try { SaveHotkey(new Hotkey(QuickCaptureHotkeys.Desktop, blocker.Mods, blocker.Key)); } catch (InvalidOperationException e) { taken = e.Message; }
            Native.UnregisterHotKey(handle, 0x4AEE);
            Check("A shortcut owned by another program is refused and the previous one kept", blockerOk && taken != null && settings.Hotkeys.Single(h => h.Action == QuickCaptureHotkeys.Desktop) == desktopKey && hotkeys.ContainsValue(QuickCaptureHotkeys.Desktop), taken);
            Hide(); await Task.Delay(300); bool hidden = !IsVisible;
            Check("Smart screenshot shortcut works while FRAME is hidden in the tray", hidden && await Pressed(0x78, QuickCaptureHotkeys.Smart), seen);
            Check("Entire desktop shortcut works while hidden", await Pressed(0x79, QuickCaptureHotkeys.Desktop), seen);
            Check("Drag and capture still shortcut works while hidden", await Pressed(0x77, QuickCaptureHotkeys.DragStill), seen);
            hotkeyCaptureActive = true; var handleCopy = handle; foreach (int id in hotkeys.Keys) Native.UnregisterHotKey(handleCopy, id); hotkeys.Clear(); int paused = seen.Count; await Chord(cas, 0x78, 700); bool quiet = seen.Count == paused;
            hotkeyCaptureActive = false; RegisterKeys(); Check("While a shortcut box is being edited nothing is triggered, and they register again afterwards", quiet && hotkeys.ContainsValue(QuickCaptureHotkeys.Smart) && await Pressed(0x78, QuickCaptureHotkeys.Smart));
            SaveHotkey(new Hotkey(QuickCaptureHotkeys.Smart, 7, 0xDD)); // an OEM key (Å on a Norwegian keyboard)
            Check("An OEM key shortcut (Ctrl+Alt+Shift+OEM6) triggers Smart screenshot; label: " + FormatHotkey(new Hotkey(QuickCaptureHotkeys.Smart, 7, 0xDD)), await Pressed(0xDD, QuickCaptureHotkeys.Smart));
            QuickObserver = null;

            // --- real smart screenshot: a topmost test card, the real overlay, a real mouse click, the whole flow
            var card = new Border { Width = 400, Height = 220, Background = new SolidColorBrush(Color.FromRgb(34, 34, 34)), BorderBrush = new SolidColorBrush(Color.FromRgb(62, 62, 62)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            var inside = new Canvas(); card.Child = inside;
            var title = new TextBlock { Text = "Available physical RAM", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 14 }; inside.Children.Add(title); Canvas.SetLeft(title, 16); Canvas.SetTop(title, 16);
            var bar = new System.Windows.Shapes.Rectangle { Width = 240, Height = 10, Fill = Brushes.Orange }; inside.Children.Add(bar); Canvas.SetLeft(bar, 16); Canvas.SetTop(bar, 60);
            var page = new Canvas { Background = new SolidColorBrush(Color.FromRgb(13, 13, 13)) }; page.Children.Add(card); Canvas.SetLeft(card, 80); Canvas.SetTop(card, 60);
            var testWindow = new Window { Title = "FRAME quick capture test card", Width = 640, Height = 420, Left = 200, Top = 150, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow, Topmost = true, Content = page, ShowActivated = false };
            testWindow.Show(); await Task.Delay(700);
            var topLeft = card.PointToScreen(new System.Windows.Point(0, 0)); double dpi = VisualTreeHelper.GetDpi(card).DpiScaleX;
            var cardBox = new Box((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), (int)Math.Round(400 * dpi), (int)Math.Round(220 * dpi));
            var spot = card.PointToScreen(new System.Windows.Point(300 * dpi, 150 * dpi));
            bool Close(Box? b, Box t, int tol = 4) => b != null && Math.Abs(b.X - t.X) <= tol && Math.Abs(b.Y - t.Y) <= tol && Math.Abs(b.Right - t.Right) <= tol && Math.Abs(b.Bottom - t.Bottom) <= tol;
            string[] Files() => Directory.Exists(stills) ? Directory.GetFiles(stills, "*.png") : [];
            (int W, int H) Size(string file) { using var img = D.Image.FromFile(file); return (img.Width, img.Height); }
            async Task Click(Task capture, int x, int y, int delay = 1200) { await Task.Delay(delay); SetCursorPos(x, y); await Task.Delay(100); SetCursorPos(x + 1, y); await Task.Delay(150); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(80); mouse_event(0x0004, 0, 0, 0, 0); await capture; }

            // overlay detail (ported from Advanced's --smart-test)
            SetCursorPos((int)spot.X, (int)spot.Y); await Task.Delay(300);
            var build = Stopwatch.StartNew(); using (var quick = new SelectionOverlay([])) { build.Stop(); Check("The overlay is ready quickly without waiting for the accessibility lookup", build.ElapsedMilliseconds < 500 && quick.Frames.Count > 0, new { ms = build.ElapsedMilliseconds }); }
            Candidate[] accessible = []; try { accessible = await Task.Run(() => QuickCaptureNative.Candidates((int)spot.X, (int)spot.Y)).WaitAsync(TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
            using (var overlay = new SelectionOverlay(accessible))
            {
                var frames = overlay.Frames.Select(f => new { f.Bounds, f.Source }).ToArray();
                Check("With the pointer on the card the highlighted region is the card (not the page or the window)", overlay.Frames.Count > 0 && Close(overlay.Frames[0].Bounds, cardBox), new { cardBox, frames });
                Check("A larger frame is available for Tab", overlay.Frames.Count >= 2 && overlay.Frames[1].Bounds.Area > overlay.Frames[0].Bounds.Area, frames);
            }

            // whole flow, FRAME hidden in the tray (as with a shortcut): real click captures the card
            int before = Files().Length; Hide(); await Task.Delay(300); SetCursorPos((int)spot.X, (int)spot.Y); await Task.Delay(200);
            var flow = ViaDispatcher(QuickCaptureHotkeys.Smart); await Click(flow, (int)spot.X, (int)spot.Y);
            var f1 = Files().OrderBy(File.GetCreationTimeUtc).LastOrDefault();
            Check("Smart screenshot from the tray: a left click saves the card as a PNG in the stills folder, FRAME stays hidden", Files().Length == before + 1 && f1 != null && Size(f1) is var s1 && Math.Abs(s1.W - cardBox.Width) <= 6 && Math.Abs(s1.H - cardBox.Height) <= 6 && !IsVisible, new { cardBox, file = f1, size = f1 == null ? (object?)null : Size(f1) });
            Check("The note names the stills folder; clipboard and Snipping Tool switches were off", Message.Text.Contains("Screenshot saved to") && LastQuickScreenshot == f1, Message.Text);

            // whole flow, FRAME visible and active (a button click): window hides, picture does not contain FRAME, window comes back with the focus
            Show(); Activate(); await Task.Delay(500); bool wasActive = IsActive; before = Files().Length;
            var flow2 = ViaDispatcher(QuickCaptureHotkeys.Smart); await Task.Delay(400); bool hiddenDuring = !IsVisible; await Click(flow2, (int)spot.X, (int)spot.Y, 900);
            Check("Smart screenshot with FRAME open: the window is hidden during the capture and comes back, active as before", wasActive && hiddenDuring && IsVisible && IsActive && Files().Length == before + 1, new { wasActive, hiddenDuring, IsVisible, IsActive });

            // Esc cancels: nothing saved, no error
            before = Files().Length; var cancelFlow = ViaDispatcher(QuickCaptureHotkeys.Smart); await Task.Delay(1200); await Chord([], 0x1B, 300); await cancelFlow;
            Check("Esc cancels the smart screenshot: nothing saved, FRAME back", Files().Length == before && IsVisible, new { files = Files().Length });

            // busy gate
            await quickGate.WaitAsync(); await ViaDispatcher(QuickCaptureHotkeys.Desktop); bool refused = Message.Text.Contains("already in progress"); quickGate.Release();
            Check("A second capture while one is running is refused with a message", refused && Files().Length == before, Message.Text);

            // entire desktop
            before = Files().Length; await ViaDispatcher(QuickCaptureHotkeys.Desktop);
            var all = Box.Union(Native.Displays().Select(d => d.Bounds)); var f2 = Files().OrderBy(File.GetCreationTimeUtc).LastOrDefault();
            Check("Entire desktop: one PNG with the size of all screens together", Files().Length == before + 1 && f2 != null && Size(f2) == (all.Width, all.Height), new { all, size = f2 == null ? (object?)null : Size(f2) });

            // drag and capture still: real mouse drag over the picker
            before = Files().Length; int dx = (int)spot.X - 120, dy = (int)spot.Y - 60, dw = 240, dh = 140;
            var drag = ViaDispatcher(QuickCaptureHotkeys.DragStill); await Task.Delay(1200);
            SetCursorPos(dx, dy); await Task.Delay(150); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(100);
            for (int i = 1; i <= 8; i++) { SetCursorPos(dx + dw * i / 8, dy + dh * i / 8); await Task.Delay(40); }
            await Task.Delay(150); mouse_event(0x0004, 0, 0, 0, 0); await drag;
            var f3 = Files().OrderBy(File.GetCreationTimeUtc).LastOrDefault();
            Check("Drag and capture still: the dragged rectangle is saved with its size", Files().Length == before + 1 && f3 != null && Size(f3) is var s3 && Math.Abs(s3.W - dw) <= 3 && Math.Abs(s3.H - dh) <= 3, new { expected = (dw, dh), size = f3 == null ? (object?)null : Size(f3) });

            // a too-small drag saves nothing
            before = Files().Length; var tiny = ViaDispatcher(QuickCaptureHotkeys.DragStill); await Task.Delay(1200);
            SetCursorPos(dx, dy); await Task.Delay(100); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(80); SetCursorPos(dx + 6, dy + 6); await Task.Delay(80); mouse_event(0x0004, 0, 0, 0, 0); await Task.Delay(300);
            if (!tiny.IsCompleted) { await Chord([], 0x1B, 300); }
            await tiny; Check("A tiny drag saves nothing", Files().Length == before);
            testWindow.Close();

            // the Quick capture page and the tray menu
            QuickClick(this, new RoutedEventArgs()); await Task.Delay(300);
            var buttons = QuickPage.Descendants<Button>().ToArray();
            Check("The Advanced capture page shows five working buttons, five shortcut boxes, no disabled button", QuickNav.Tag as string == "Selected" && QuickPage.Visibility == Visibility.Visible && buttons.Count(b => b.IsEnabled && b.Tag is Hotkey) == 5 && buttons.Count(b => b.Content is StackPanel) == 5 && buttons.Where(b => b.Content is StackPanel).All(b => b.IsEnabled) && PageTitle.Text == "Advanced capture" && LibraryNav.Content as string == "▧   Shadow library", new { selected = QuickNav.Tag, visible = QuickPage.Visibility.ToString(), hotkeyBoxes = buttons.Count(b => b.IsEnabled && b.Tag is Hotkey), big = buttons.Count(b => b.Content is StackPanel), bigEnabled = buttons.Where(b => b.Content is StackPanel).Count(b => b.IsEnabled), title = PageTitle.Text, library = LibraryNav.Content });
            Check("The tray menu lists the five Advanced capture functions", tray?.ContextMenuStrip?.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text).Intersect(["Smart screenshot", "Entire desktop", "Drag and capture still", "Drag and capture video", "Drag and copy text (OCR)"]).Count() == 5, tray?.ContextMenuStrip?.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text));
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally
        {
            QuickObserver = null; ShowInTaskbar = true;
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(x => (bool)x.GetType().GetProperty("passed")!.GetValue(x)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}

static class VisualExtensions
{
    public static IEnumerable<T> Descendants<T>(this DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in child.Descendants<T>()) yield return deeper;
        }
    }
}

