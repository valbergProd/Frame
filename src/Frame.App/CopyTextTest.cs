using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Frame.App;

// Diagnostics (--copy-text-test <json> --data <isolated folder>): Drag and copy text end to end with real mouse drags over three windows with known text:
// A) ordinary UI text (dragged while Ctrl+Shift are held down, like holding the shortcut), B) text inside a picture (a photo-like gradient with noise),
// C) a caption over a moving "video" background. The recognised text is compared word by word with the known text. The user's clipboard is never touched.
public partial class MainWindow
{
    async Task CopyTextTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool ok, object? detail = null) => results.Add(new { name, passed = ok, detail });
        static string[] Words(string s) => s.ToLowerInvariant().Split([' ', '\r', '\n', '\t', ',', '.', ':'], StringSplitOptions.RemoveEmptyEntries);
        static double Recall(string expected, string? found) { var f = Words(found ?? "").ToHashSet(); var e = Words(expected); return e.Length == 0 ? 0 : e.Count(w => f.Contains(w)) / (double)e.Length; }
        try
        {
            QuickCopyToClipboard = false;
            Check("Isolated data folder", args.Contains("--data"));
            Check("Windows has a text recognition language", TextCapture.Language != null, TextCapture.Language);
            Check("Drag and copy text is a Quick capture action with its own shortcut (not set by default)", QuickCaptureHotkeys.Implemented.Contains(QuickCaptureHotkeys.CopyText) && settings.Hotkeys.Any(h => h.Action == QuickCaptureHotkeys.CopyText && h.Key == 0));

            async Task<(string? Text, long Ms)> DragOver(Window target, bool holdKeys)
            {
                if (!GetWindowRect(new WindowInteropHelper(target).Handle, out var r)) throw new InvalidOperationException("Test window has no bounds.");
                int x0 = r.Left + 12, y0 = r.Top + 12, x1 = r.Right - 12, y1 = r.Bottom - 12;
                LastCopiedText = null; var watch = System.Diagnostics.Stopwatch.StartNew();
                if (holdKeys) { keybd_event(0x11, 0, 0, 0); keybd_event(0x10, 0, 0, 0); }   // Ctrl and Shift down, as if the shortcut is held
                try
                {
                    var flow = ViaDispatcher(QuickCaptureHotkeys.CopyText); await Task.Delay(1200);
                    SetCursorPos(x0, y0); await Task.Delay(150); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(100);
                    for (int i = 1; i <= 10; i++) { SetCursorPos(x0 + (x1 - x0) * i / 10, y0 + (y1 - y0) * i / 10); await Task.Delay(40); }
                    await Task.Delay(150); mouse_event(0x0004, 0, 0, 0, 0); watch.Restart();
                    await flow;
                }
                finally { if (holdKeys) { keybd_event(0x10, 0, 2, 0); keybd_event(0x11, 0, 2, 0); } }
                return (LastCopiedText, watch.ElapsedMilliseconds);
            }
            Window Show(string title, UIElement content, double w, double h)
            {
                var win = new Window { Title = title, Width = w, Height = h, Left = 160, Top = 160, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, Content = content };
                win.Show(); return win;
            }

            // A) ordinary text
            const string textA = "The quick brown fox jumps over the lazy dog 1234\nFRAME copies text from anything on the screen";
            var a = Show("Copy text test A", new TextBlock { Text = textA, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = Brushes.Black, Background = Brushes.White, Padding = new Thickness(20) }, 560, 110);
            await Task.Delay(600); var (gotA, msA) = await DragOver(a, holdKeys: true); a.Close();
            Check("A) ordinary text, dragged while Ctrl+Shift are held: at least 90 % of the words are read", Recall(textA, gotA) >= .9, new { recall = Math.Round(Recall(textA, gotA), 2), text = gotA, ms = msA });

            // B) text inside a picture: a photo-like gradient with grain and white lettering with a shadow
            const string textB = "Northern lights over the fjord tonight";
            int bw = 620, bh = 150; var visual = new DrawingVisual(); var noise = new Random(7);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(18, 40, 70), Color.FromRgb(40, 140, 110), 20), null, new Rect(0, 0, bw, bh));
                for (int i = 0; i < 2500; i++) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60, (byte)noise.Next(256), (byte)noise.Next(256), (byte)noise.Next(256))), null, new Rect(noise.Next(bw), noise.Next(bh), 2, 2));
                var face = new Typeface(new FontFamily("Georgia"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                var shadow = new FormattedText(textB, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 30, Brushes.Black, 1); dc.DrawText(shadow, new Point(32, 57));
                var letters = new FormattedText(textB, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 30, Brushes.White, 1); dc.DrawText(letters, new Point(30, 55));
            }
            var picture = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32); picture.Render(visual);
            var b = Show("Copy text test B", new Image { Source = picture, Stretch = Stretch.None }, bw, bh);
            await Task.Delay(600); var (gotB, msB) = await DragOver(b, holdKeys: false); b.Close();
            Check("B) text inside a picture: at least 80 % of the words are read", Recall(textB, gotB) >= .8, new { recall = Math.Round(Recall(textB, gotB), 2), text = gotB, ms = msB });

            // C) a caption over a moving "video"
            const string textC = "Live caption: welcome to the evening news";
            var stage = new Grid(); var moving = new Border { Background = Brushes.DarkRed }; stage.Children.Add(moving);
            stage.Children.Add(new TextBlock { Text = textC, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Yellow, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 26) });
            var colours = new[] { Color.FromRgb(120, 20, 30), Color.FromRgb(20, 70, 120), Color.FromRgb(30, 90, 40), Color.FromRgb(90, 60, 20) }; int tick = 0;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) => { tick++; moving.Background = new LinearGradientBrush(colours[tick % 4], colours[(tick + 1) % 4], tick * 17 % 360); };
            var c = Show("Copy text test C", stage, 640, 220); timer.Start();
            await Task.Delay(600); var (gotC, msC) = await DragOver(c, holdKeys: false); timer.Stop(); c.Close();
            Check("C) caption over a moving video picture: at least 80 % of the words are read", Recall(textC, gotC) >= .8, new { recall = Math.Round(Recall(textC, gotC), 2), text = gotC, ms = msC });

            // E) the held shortcut: Mouse 5 held at the start of the text, the pointer moved over it (no click), released -> copied
            SaveHotkey(HotkeyChoice.Create(QuickCaptureHotkeys.CopyText, 0, HotkeyMouse.Side2, settings.Hotkeys.Where(h => h.Action != QuickCaptureHotkeys.CopyText)));
            var e = Show("Copy text test E", new TextBlock { Text = textA, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = Brushes.Black, Background = Brushes.White, Padding = new Thickness(20) }, 560, 110);
            await Task.Delay(600);
            if (!GetWindowRect(new WindowInteropHelper(e).Handle, out var er)) throw new InvalidOperationException("no bounds");
            LastCopiedText = null; SetCursorPos(er.Left + 12, er.Top + 12); await Task.Delay(200);
            mouse_event(0x80, 0, 0, 2, 0); await Task.Delay(500);   // Mouse 5 down: the frame starts here
            for (int i = 1; i <= 10; i++) { SetCursorPos(er.Left + 12 + (er.Right - er.Left - 24) * i / 10, er.Top + 12 + (er.Bottom - er.Top - 24) * i / 10); await Task.Delay(50); }
            await Task.Delay(200); mouse_event(0x100, 0, 0, 2, 0);   // Mouse 5 up: copy
            for (int i = 0; i < 40 && LastCopiedText == null; i++) await Task.Delay(100);
            e.Close();
            Check("E) holding the shortcut (Mouse 5) and moving the mouse, then letting go, copies the text (no click)", Recall(textA, LastCopiedText) >= .9, new { recall = Math.Round(Recall(textA, LastCopiedText), 2), text = LastCopiedText });

            // an area without text
            var d = Show("Copy text test D", new Border { Background = new LinearGradientBrush(Colors.SteelBlue, Colors.MidnightBlue, 45) }, 300, 160);
            await Task.Delay(600); var (gotD, _) = await DragOver(d, holdKeys: false); d.Close();
            Check("An area without text gives no text (and nothing is copied)", string.IsNullOrEmpty(gotD), gotD);
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally
        {
            QuickCopyToClipboard = true;
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(r => (bool)r.GetType().GetProperty("passed")!.GetValue(r)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
