using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Frame.App;

// --stone-test <json> (isolated --data): measures the obsidian stone while FRAME goes from inactive to active (the same presentation call as a real start): every ~50 ms the stone is rendered
// and its visible bounding box (alpha > 40) and centroid are recorded. A smooth transition changes neither the size nor the place of the stone (apart from the slow turn of the art).
public partial class MainWindow
{
    async Task StoneTest(string report)
    {
        var rows = new List<object>(); string note = ""; bool ok = false;
        try
        {
            Left = -20000; Top = 100; Show(); await Task.Delay(800);
            ApplyMode(VisualMode.Original, persist: false); ShowPage(HomePage, "Capture", ""); await Task.Delay(1200);
            if (activeLayout is not CinematicCaptureLayout layout) { note = "not the Cinematic layout"; return; }
            var stone = layout.Stone;
            (double X, double Y, double W, double H, double Cx, double Cy) Measure()
            {
                int w = (int)Math.Ceiling(stone.ActualWidth * 2), h = (int)Math.Ceiling(stone.ActualHeight * 2);
                var bmp = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); bmp.Render(stone);
                var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0);
                int x0 = w, y0 = h, x1 = -1, y1 = -1; double sx = 0, sy = 0, n = 0;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 40) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); sx += x; sy += y; n++; }
                return (x0 / 2.0, y0 / 2.0, (x1 - x0 + 1) / 2.0, (y1 - y0 + 1) / 2.0, sx / n / 2, sy / n / 2);
            }
            var origin = stone.TranslatePoint(new Point(), this);
            async Task Sample(string phase, int ms)
            {
                for (int t = 0; t < ms; t += 50)
                {
                    var m = Measure(); var at = stone.TranslatePoint(new Point(), this);
                    if (phase == "activating" && t is 250 or 300 or 350 or 400 or 450 or 550)
                    {
                        int w = (int)Math.Ceiling(stone.ActualWidth * 2), h = (int)Math.Ceiling(stone.ActualHeight * 2);
                        var shot = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); var back = new System.Windows.Controls.Border { Width = stone.ActualWidth, Height = stone.ActualHeight, Background = Brushes.Black }; // dark backdrop like the scene
                        var sheet = new DrawingVisual(); using (var dc = sheet.RenderOpen()) { dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, stone.ActualWidth, stone.ActualHeight)); dc.DrawRectangle(new VisualBrush(stone), null, new Rect(0, 0, stone.ActualWidth, stone.ActualHeight)); }
                        shot.Render(sheet); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot)); using var fs = File.Create(Path.ChangeExtension(report, null) + "-" + t + ".png"); enc.Save(fs);
                    }
                    var layers = new Dictionary<string, string>();
                    foreach (var name in new[] { "off", "on", "emberOff", "emberOn", "rimOff", "rimOn", "bounce" }) { var field = typeof(CinematicStone).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); if (field?.GetValue(stone) is UIElement e) layers[name] = $"{e.Opacity:0.000}{(e.Visibility == Visibility.Visible ? "" : "H")}"; }
                    rows.Add(new { layers = string.Join(" ", layers.Select(l => l.Key + "=" + l.Value)), phase, t, bboxW = m.W, bboxH = m.H, bboxX = m.X, bboxY = m.Y, centroidX = Math.Round(m.Cx, 2), centroidY = Math.Round(m.Cy, 2), stoneAtX = Math.Round(at.X, 2), stoneAtY = Math.Round(at.Y, 2), stoneActual = stone.ActualWidth, opacity = stone.Opacity });
                    await Task.Delay(50);
                }
            }
            timer.Stop(); loadingTimer.Stop(); // the real state ticks would push "inactive" over the test state
            // cadence of the stone's light/rotation updates (the 60 Hz client) while inactive and while active: intervals between updates seen from the render callbacks
            var cadence = new List<string>(); var cadenceRates = new Dictionary<string, double>();
            async Task Cadence(string label, int ms)
            {
                var stamps = new List<double>(); int seen = layout.Light.Updates; var clock = System.Diagnostics.Stopwatch.StartNew();
                void OnRender(object? s, EventArgs e) { int now = layout.Light.Updates; if (now != seen) { for (int k = seen; k < now; k++) stamps.Add(clock.Elapsed.TotalMilliseconds); seen = now; } }
                CompositionTarget.Rendering += OnRender; await Task.Delay(ms); CompositionTarget.Rendering -= OnRender;
                var gaps = stamps.Zip(stamps.Skip(1), (x, y) => y - x).OrderBy(g => g).ToArray();
                double rate = stamps.Count / (ms / 1000.0); cadenceRates[label] = rate;
                cadence.Add($"{label,-9} {rate:0.0} updates/s, interval mean {gaps.Average():0.0} ms, median {gaps[gaps.Length / 2]:0.0}, 95th {gaps[(int)(gaps.Length * .95)]:0.0}, max {gaps.Max():0.0} ms, gaps over 25 ms: {gaps.Count(g => g > 25)}");
            }
            await Cadence("inactive", 3000);
            layout.Update(CaptureSnapshot() with { ShadowTitle = "Stop shadow recording", ShadowActive = true, ShadowEnabled = true, SaveEnabled = true }); // what a confirmed start pushes
            await Sample("activating", 1500);
            await Task.Delay(1500); await Cadence("active", 3000);
            File.WriteAllText(Path.ChangeExtension(report, null) + "-cadence.txt", string.Join(Environment.NewLine, cadence));
            // click-like sequence on the stone: hovered, disabled while "Starting…", enabled again when active: smooth opacity, no shrinking
            var press = (ScaleTransform)typeof(CinematicStone).GetField("press", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(stone)!;
            var stage = (UIElement)typeof(CinematicStone).GetField("stage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(stone)!;
            var idleView = CaptureSnapshot() with { ShadowTitle = "Start shadow recording", ShadowActive = false, ShadowEnabled = true, SaveEnabled = false };
            layout.Update(idleView); await Task.Delay(700); stone.Hint(true); await Task.Delay(500);
            var seq = new List<(string Phase, double Opacity, double Scale)>();
            async Task Watch(string phase, int ms) { for (int k = 0; k < ms; k += 40) { seq.Add((phase, stage.Opacity, press.ScaleX)); await Task.Delay(40); } }
            seq.Add(("hovered", stage.Opacity, press.ScaleX));
            layout.Update(idleView with { ShadowTitle = "Starting…", ShadowEnabled = false }); await Watch("disabled", 800);
            layout.Update(idleView with { ShadowTitle = "Stop shadow recording", ShadowActive = true, ShadowEnabled = true, SaveEnabled = true }); await Watch("enabled", 800);
            stone.Hint(false); await Watch("left", 400);
            double Step(string phase) { var l = seq.Where(s => s.Phase == phase).ToList(); double max = 0; for (int k = 1; k < l.Count; k++) max = Math.Max(max, Math.Abs(l[k].Opacity - l[k - 1].Opacity)); return max; }
            rows.Add(new { layers = "SCALE/OPACITY", phase = "sequence", t = 0, bboxW = seq.Where(s => s.Phase == "disabled").Min(s => s.Scale), bboxH = seq.Where(s => s.Phase == "enabled").Min(s => s.Scale), bboxX = Step("disabled"), bboxY = Step("enabled"), centroidX = seq.First(s => s.Phase == "hovered").Scale, centroidY = seq.Last().Scale, stoneAtX = seq.Where(s => s.Phase == "disabled").Min(s => s.Opacity), stoneAtY = seq.Where(s => s.Phase == "disabled").Last().Opacity, stoneActual = 0.0, opacity = 0.0 });
            var act = rows.Where(r => (string)r.GetType().GetProperty("phase")!.GetValue(r)! == "activating").ToList(); double D(object r, string n) => Convert.ToDouble(r.GetType().GetProperty(n)!.GetValue(r)!);
            double jump = 0; for (int k = 1; k < act.Count; k++) jump = Math.Max(jump, Math.Max(Math.Abs(D(act[k], "bboxW") - D(act[k - 1], "bboxW")), Math.Abs(D(act[k], "bboxH") - D(act[k - 1], "bboxH"))));
            double drift = Math.Max(Math.Abs(D(act[^1], "bboxW") - D(act[0], "bboxW")), Math.Abs(D(act[^1], "bboxH") - D(act[0], "bboxH")));
            bool sizeOk = jump <= 3 && drift <= 4; cadence.Add($"size: largest change between two samples {jump:0.0} DIP, change over the activation {drift:0.0} DIP (alpha box of the rendered stone)");
            File.WriteAllText(Path.ChangeExtension(report, null) + "-cadence.txt", string.Join(Environment.NewLine, cadence));
            ok = sizeOk && cadenceRates.Values.All(r => r >= 55) && Math.Abs(cadenceRates["active"] - cadenceRates["inactive"]) < 8 && seq.Where(s => s.Phase is "disabled" or "enabled").All(s => s.Scale >= 1.015) && Step("disabled") <= .15 && Step("enabled") <= .15 && seq.Where(s => s.Phase == "disabled").Min(s => s.Opacity) is > .6 and < .65;
            note = $"smooth dim/undim and no shrinking: {(ok ? "yes" : "NO")}; largest opacity step per 40 ms: disabled {Step("disabled"):0.000}, enabled {Step("enabled"):0.000}; scale while disabled/enabled never below 1.015 (hover lift kept)";
            File.WriteAllText(Path.ChangeExtension(report, null) + "-sequence.txt", string.Join(Environment.NewLine, seq.Select(s => $"{s.Phase,-9} opacity {s.Opacity:0.000} scale {s.Scale:0.0000}")));
            // per-layer extent at full opacity (others hidden): which layer is larger than which
            var names = new[] { "off", "on", "emberOff", "emberOn", "rimOff", "rimOn", "bounce" };
            UIElement L(string n) => (UIElement)typeof(CinematicStone).GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(stone)!;
            layout.Update(CaptureSnapshot() with { ShadowTitle = "Start shadow recording", ShadowActive = false }); await Task.Delay(200);
            foreach (var only in names)
            {
                foreach (var n in names) { var e = L(n); e.Visibility = n == only ? Visibility.Visible : Visibility.Hidden; e.Opacity = 1; }
                await Task.Delay(120); var m = Measure(); rows.Add(new { layers = "ONLY " + only, phase = "layer", t = 0, bboxW = m.W, bboxH = m.H, bboxX = m.X, bboxY = m.Y, centroidX = Math.Round(m.Cx, 2), centroidY = Math.Round(m.Cy, 2), stoneAtX = 0.0, stoneAtY = 0.0, stoneActual = stone.ActualWidth, opacity = 1.0 });
            }
        }
        catch (Exception e) { note = e.ToString(); }
        finally { await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { note, passed = ok, rows }, new JsonSerializerOptions { WriteIndented = true })); }
    }
}
