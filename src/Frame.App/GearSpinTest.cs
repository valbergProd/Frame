using System.Text.Json;

namespace Frame.App;

// --gear-test <json> (isolated --data): the Settings gear turns in Original GUI, stands still in Dark until Settings is open, and stops when FRAME is hidden (tray).
public partial class MainWindow
{
    async Task GearTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool ok, object? detail = null) => results.Add(new { name, passed = ok, detail });
        async Task<double> Turned(int ms) { double a = GearSpin.Angle; await Task.Delay(ms); double b = GearSpin.Angle; return ((b - a) % 360 + 360) % 360; }
        try
        {
            Left = -20000; Top = 100; Show(); await Task.Delay(500);
            ApplyMode(VisualMode.Original, persist: false); await Task.Delay(800);
            double original = await Turned(1500);
            Check("Original GUI: the gear turns (about 24 degrees per second)", original is > 20 and < 60, new { degrees = original });
            if (activeLayout is CinematicCaptureLayout stoneLayout)
            {
                ShowPage(HomePage, "Capture", ""); await Task.Delay(500); int u0 = stoneLayout.Light.Updates, f0 = atmosphere.Frames, s0 = atmosphere.Updates; await Task.Delay(3000); double perSecond = (stoneLayout.Light.Updates - u0) / 3.0, frames = (atmosphere.Frames - f0) / 3.0, slow = (atmosphere.Updates - s0) / 3.0;
                Check("The obsidian stone's light and rotation are updated about 60 times per second (60-72 on a 60-144 Hz display), not 30", perSecond is >= 55 and <= 85, new { stoneUpdatesPerSecond = perSecond, compositionCallbacksPerSecond = frames, slowClockUpdatesPerSecond = slow });
            }
            else Check("Original GUI uses the Cinematic layout (needed for the stone rate check)", false, activeLayout?.GetType().Name);
            ApplyMode(VisualMode.Dark, persist: false); ShowPage(HomePage, "Capture", ""); await Task.Delay(800);
            double dark = await Turned(1500);
            Check("Dark: no decorative clock, the gear stands still on the Capture page", dark < 0.01, new { degrees = dark, running = atmosphere.Running });
            ShowPage(SettingsPage, "Settings", ""); await Task.Delay(800);
            double inSettings = await Turned(1500);
            Check("Dark: the gear turns while Settings is open", inSettings is > 20 and < 60, new { degrees = inSettings });
            ShowPage(HomePage, "Capture", ""); await Task.Delay(800);
            double leftSettings = await Turned(1000);
            Check("Dark: it stops again when Settings is left", leftSettings < 0.01 && !atmosphere.Running, new { degrees = leftSettings });
            ApplyMode(VisualMode.Original, persist: false); await Task.Delay(800); Hide(); await Task.Delay(600);
            double hidden = await Turned(1500);
            Check("Hidden in the tray: the gear does not move and the clock is stopped", hidden < 0.01 && !atmosphere.Running, new { degrees = hidden, running = atmosphere.Running });
            // the gear is locked to its place: the pixel centroid of the rendered gear does not move when it is turned (a turn about a wrong centre would orbit)
            ShowPage(HomePage, "Capture", ""); UpdateLayout();
            (double X, double Y) Centroid(double angle)
            {
                GearSpin.Angle = angle; GearGlyph.UpdateLayout();
                var size = new System.Windows.Size(Math.Ceiling(GearGlyph.ActualWidth) + 40, Math.Ceiling(GearGlyph.ActualHeight) + 40);
                var host = new System.Windows.Controls.Grid { Width = size.Width, Height = size.Height, Background = System.Windows.Media.Brushes.Transparent };
                var copy = new System.Windows.Shapes.Rectangle { Width = 1, Height = 1 }; host.Children.Add(copy);
                var visual = new System.Windows.Controls.Border { Width = size.Width, Height = size.Height, Child = new System.Windows.Controls.TextBlock { Text = "⚙", FontSize = GearGlyph.FontSize, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center, RenderTransform = new System.Windows.Media.RotateTransform(angle, GearSpin.CenterX, GearSpin.CenterY) } };
                // the same glyph and the same transform as the real gear, in a neutral host
                visual.Measure(size); visual.Arrange(new System.Windows.Rect(size)); visual.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width * 4, (int)size.Height * 4, 384, 384, System.Windows.Media.PixelFormats.Pbgra32); bitmap.Render(visual);
                var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                double sx = 0, sy = 0, n = 0; for (int y = 0; y < bitmap.PixelHeight; y++) for (int x = 0; x < bitmap.PixelWidth; x++) { byte a = pixels[(y * bitmap.PixelWidth + x) * 4 + 3]; if (a > 40) { sx += x; sy += y; n++; } }
                return (sx / n / 4, sy / n / 4);
            }
            var c0 = Centroid(0); var c1 = Centroid(37); var c2 = Centroid(90); var c3 = Centroid(213);
            double drift = new[] { c1, c2, c3 }.Max(c => Math.Max(Math.Abs(c.X - c0.X), Math.Abs(c.Y - c0.Y)));
            Check("The gear is locked to its place: turned to 37, 90 and 213 degrees its centre moves less than 0.3 DIP (no orbit)", drift < 0.3, new { drift, c0, c1, c2, c3, centreX = GearSpin.CenterX, centreY = GearSpin.CenterY });
            GearSpin.Angle = 0;
            string reportText = BuildReportText(withCrash: true); // clipboard not touched
            Check("Copy report text: version, system, displays, FFmpeg, crash section; no user or computer name", reportText.Contains("FRAME report") && reportText.Contains("System") && reportText.Contains("Displays") && reportText.Contains("FFmpeg") && reportText.StartsWith("Crash") && !reportText.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && !reportText.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase), reportText.Length);
            Check("The navigation entry shows only the gear (no text) and keeps its accessible name", SettingsNav.Content is System.Windows.Controls.TextBlock { Text: "⚙" } && System.Windows.Automation.AutomationProperties.GetName(SettingsNav) == "Settings");
            BuildSettings(); var note = SettingsPage.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault(t => t.Tag as string == "PageNote");
            Check("Settings starts with a note that the settings are for Shadow Recording, not Advanced capture", note != null && note.Text.Contains("not for Advanced capture") && SettingsPage.Children.IndexOf(note) == 0, note?.Text);
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally { await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(x => (bool)x.GetType().GetProperty("passed")!.GetValue(x)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true })); }
    }
}
