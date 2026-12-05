using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Frame.App;

// --stone-size-test <json> (isolated --data): is the lit stone smaller than the unlit one? Renders the stone at a fixed turn angle (art layers set directly) on black and measures the visible
// area (a pixel counts when its brightest channel is above a threshold) of: each layer alone, the idle combination and the active combination, for three thresholds.
public partial class MainWindow
{
    async Task StoneSizeTest(string report)
    {
        var rows = new List<string>();
        try
        {
            Left = -20000; Top = 100; Show(); await Task.Delay(800);
            ApplyMode(VisualMode.Original, persist: false); ShowPage(HomePage, "Capture", ""); await Task.Delay(1000);
            timer.Stop(); loadingTimer.Stop();
            if (activeLayout is not CinematicCaptureLayout layout) { rows.Add("not the Cinematic layout"); return; }
            var stone = layout.Stone;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            UIElement L(string n) => (UIElement)typeof(CinematicStone).GetField(n, flags)!.GetValue(stone)!;
            var names = new[] { "off", "on", "emberOff", "emberOn", "rimOff", "rimOn", "bounce" };
            var turn = (RotateTransform)typeof(CinematicStone).GetField("turn", flags)!.GetValue(stone)!;
            (double Diameter, double Left, double Top, double Right, double Bottom) Measure(int threshold)
            {
                int w = (int)Math.Ceiling(stone.ActualWidth * 2), h = (int)Math.Ceiling(stone.ActualHeight * 2);
                var sheet = new DrawingVisual(); using (var dc = sheet.RenderOpen()) { dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, stone.ActualWidth, stone.ActualHeight)); dc.DrawRectangle(new VisualBrush(stone), null, new Rect(0, 0, stone.ActualWidth, stone.ActualHeight)); }
                var bmp = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); bmp.Render(sheet);
                var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0);
                int count = 0, x0 = w, y0 = h, x1 = -1, y1 = -1;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; if (Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) > threshold) { count++; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); } }
                return (Math.Sqrt(count / 4.0 * 4 / Math.PI), x0 / 2.0, y0 / 2.0, x1 / 2.0, y1 / 2.0);
            }
            async Task Case(string label, Dictionary<string, double> opacity)
            {
                foreach (var n in names) { var e = L(n); e.Opacity = opacity.GetValueOrDefault(n, 0); e.Visibility = e.Opacity > 0 ? Visibility.Visible : Visibility.Hidden; }
                turn.Angle = 0; await Task.Yield();
                foreach (int th in new[] { 20, 50, 100 }) { var m = Measure(th); rows.Add($"{label,-28} thr {th,3}: equivalent diameter {m.Diameter:0.0} DIP, box {m.Left:0.#},{m.Top:0.#} - {m.Right:0.#},{m.Bottom:0.#}"); }
            }
            (double W, double H, double Cx, double Cy) AlphaBox()
            {
                int w = (int)Math.Ceiling(stone.ActualWidth * 2), h = (int)Math.Ceiling(stone.ActualHeight * 2);
                var sheet = new DrawingVisual(); using (var dc = sheet.RenderOpen()) dc.DrawRectangle(new VisualBrush(stone), null, new Rect(0, 0, stone.ActualWidth, stone.ActualHeight));
                var bmp = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); bmp.Render(sheet); var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0);
                int x0 = w, y0 = h, x1 = -1, y1 = -1; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 40) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                return ((x1 - x0 + 1) / 2.0, (y1 - y0 + 1) / 2.0, (x0 + x1) / 4.0, (y0 + y1) / 4.0);
            }
            rows.Add($"stone element {stone.ActualWidth:0.#} x {stone.ActualHeight:0.#} DIP");
            foreach (var only in names)
            {
                foreach (var n in names) { var e = L(n); e.Opacity = n == only ? 1 : 0; e.Visibility = n == only ? Visibility.Visible : Visibility.Hidden; }
                turn.Angle = 0; await Task.Yield(); var ab = AlphaBox(); rows.Add($"ALPHA {only,-9}: {ab.W:0.#} x {ab.H:0.#} DIP, centre {ab.Cx:0.##},{ab.Cy:0.##}");
            }
            await Case("off only", new() { ["off"] = 1 });
            await Case("on only", new() { ["on"] = 1 });
            await Case("idle (off+ember+rim+bounce)", new() { ["off"] = 1, ["emberOff"] = .34, ["rimOff"] = .365, ["bounce"] = .14 });
            await Case("active (on+ember+rim+bounce)", new() { ["on"] = 1, ["emberOn"] = .9, ["rimOn"] = .98, ["bounce"] = .7 });
            await Case("active without bounce", new() { ["on"] = 1, ["emberOn"] = .9, ["rimOn"] = .98 });
            await Case("idle without bounce", new() { ["off"] = 1, ["emberOff"] = .34, ["rimOff"] = .365 });
        }
        catch (Exception e) { rows.Add(e.ToString()); }
        finally { await File.WriteAllTextAsync(report, string.Join(Environment.NewLine, rows)); }
    }
}
