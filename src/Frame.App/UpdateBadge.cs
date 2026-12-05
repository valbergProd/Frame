using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Frame.App;

// "Update available" in the sidebar, just above the gear: shown only while a newer FRAME release is known (after the startup check or Check for updates), so an update is hard to
// miss. The text glows like an ember: a soft halo in the accent colour that breathes and flickers a little. In the moods with the decorative clock (Original GUI, Pink, Emo) the glow is
// a client of that clock, so it only moves while FRAME is on screen and Windows animations are on; Dark and Light have no clock, there a slow WPF animation breathes instead (20 frames/s,
// only while FRAME is on screen). Clicking it opens Settings › General at the update.
sealed class UpdateGlowClient(DropShadowEffect glow, Func<bool> wants, Action<double>? alongside = null) : IDecorativeClient
{
    double time, flicker, flickerTarget, untilNext;
    readonly Random random = new();
    public bool WantsFrames => wants();
    public bool FullRate => false;
    public void Advance(double dt)
    {
        time += dt; untilNext -= dt;
        if (untilNext <= 0) { flickerTarget = random.NextDouble(); untilNext = .08 + random.NextDouble() * .22; }   // a flame does not breathe evenly
        flicker += (flickerTarget - flicker) * Math.Min(1, dt * 9);
        double breath = .5 + .5 * Math.Sin(time * 2 * Math.PI / 2.4);
        glow.Opacity = Math.Min(1, .6 + .3 * breath + .15 * flicker);
        glow.BlurRadius = 12 + 12 * breath + 5 * flicker;
        alongside?.Invoke(dt);   // the small flames of Original GUI
    }
    public void Present() { }
}

public partial class MainWindow
{
    DropShadowEffect? updateGlow; UpdateGlowClient? updateGlowClient; UpdateFlames? updateFlames; bool updateGlowAnimating;
    bool UpdateBadgeShown => UpdateBadge.Visibility == Visibility.Visible;

    void InitUpdateBadge()
    {
        updateGlow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 18, Opacity = .85, Color = GlowColour() };
        UpdateBadgeText.Effect = updateGlow;
        updateFlames = new UpdateFlames(UpdateFlames, UpdateBadgeText);
        updateGlowClient = new UpdateGlowClient(updateGlow, () => UpdateBadgeShown && mode is not (VisualMode.Dark or VisualMode.Light), dt => updateFlames.Advance(dt, mode == VisualMode.Original));
        atmosphere.Attach(updateGlowClient);
        IsVisibleChanged += (_, _) => UpdateGlowFallback(); StateChanged += (_, _) => UpdateGlowFallback();
    }

    static readonly Brush BurningText = Frozen(new LinearGradientBrush(Color.FromRgb(0xFF, 0xD2, 0x7A), Color.FromRgb(0xFF, 0x6A, 0x1F), 90));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    Color GlowColour() => mode == VisualMode.Original ? Color.FromRgb(0xFF, 0x7A, 0x22) : TryFindResource("Accent") is SolidColorBrush accent ? accent.Color : Color.FromRgb(0xFF, 0x8A, 0x3D);

    /// <summary>Shows or hides the note to match the known update (RefreshUpdates calls it), and keeps the glow in the colour of the current mood.</summary>
    void UpdateBadgeRefresh()
    {
        if (updateGlow == null) return;
        bool show = availableUpdate != null && !quitRequested;
        UpdateBadge.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            string words = downloadedUpdate != null ? "Update ready" : "Update available";
            UpdateBadgeText.Text = mode == VisualMode.Pink ? "♥  " + words + "  ♥" : "✦  " + words;   // Pink: a heart on each side
            UpdateBadgeTagline.Visibility = mode == VisualMode.Pink ? Visibility.Visible : Visibility.Collapsed;
            UpdateBadgeVersion.Text = "FRAME " + availableUpdate!.Version + (downloadedUpdate != null ? " · install now" : "");
            updateGlow.Color = GlowColour();
            // Original GUI (the desert): the text itself burns, gold at the top to ember at the bottom; the other moods use their accent colour.
            if (mode == VisualMode.Original) UpdateBadgeText.Foreground = BurningText;
            else UpdateBadgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Accent");
        }
        if (mode != VisualMode.Original || !show) updateFlames?.Clear();
        updateGlowClient?.Let(c => atmosphere.Refresh());
        UpdateGlowFallback();
    }

    // Dark and Light: no decorative clock. A gentle WPF breath on the glow instead, only while the note is shown and FRAME is on screen.
    void UpdateGlowFallback()
    {
        if (updateGlow == null) return;
        bool run = mode is (VisualMode.Dark or VisualMode.Light) && UpdateBadgeShown && IsVisible && WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;
        if (run == updateGlowAnimating) return; updateGlowAnimating = run;
        if (run)
        {
            var breath = new DoubleAnimation(.5, 1, TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
            Timeline.SetDesiredFrameRate(breath, 20); updateGlow.BeginAnimation(DropShadowEffect.OpacityProperty, breath);
        }
        else { updateGlow.BeginAnimation(DropShadowEffect.OpacityProperty, null); updateGlow.Opacity = .85; }
    }

    // Opens Settings with General expanded and brings the update buttons into view.
    async void UpdateBadgeClick(object sender, RoutedEventArgs e)
    {
        openSettingsSections ??= []; openSettingsSections.Add("General");
        BuildSettings(); ShowPage(SettingsPage, "Tuned to you.", "PREFERENCES");
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        (installUpdateButton is { IsVisible: true } ? installUpdateButton : downloadUpdateButton is { IsVisible: true } ? downloadUpdateButton : (FrameworkElement?)updateStatus)?.BringIntoView();
    }
}

// Original GUI: the words "Update available" burn. A small fire simulation (the classic heat-diffusion fire): heat is fed along the top edge of the actual letters (measured from
// the rendered text), rises one cell per step, mixes with its neighbours and is cooled by a smooth noise field that itself moves upward, which breaks the heat into tongues that
// split, lick and die out like real flames. The heat is coloured like glowing matter (dark red, orange, yellow, nearly white where hottest). Right at the letters the fire is
// transparent and it fades in over the first few pixels above them, so the words stay clear and the flames seem to come out of them. A few sparks drift up as well. One cell per
// DIP (about 150 x 50 cells, a few thousand operations a step), one small bitmap written per frame, no allocation per frame. Driven by the decorative clock through
// UpdateGlowClient, so nothing runs while FRAME is not on screen; in every other mood the fire is hidden and not computed.
sealed class UpdateFlames
{
    const int Above = 30;            // room for the fire above the text (DIP)
    const int Pad = 3;               // free columns at each side of the words
    const double Step = 1 / 40.0;    // one simulation step: the heat rises one cell (40 cells/s)
    const int NoiseSize = 64;

    readonly System.Windows.Controls.Canvas canvas; readonly FrameworkElement text; readonly Random random = new();
    readonly System.Windows.Controls.Image image = new() { IsHitTestVisible = false, Stretch = Stretch.Fill };
    System.Windows.Media.Imaging.WriteableBitmap? bitmap;
    int w, h; float[] heat = [], next = []; int[] top = []; bool[] ink = []; byte[] pixels = [];
    readonly float[] noise = new float[NoiseSize * NoiseSize];
    double time, carry, scroll, laidOutWidth = -1; string laidOutText = "";
    static readonly (byte B, byte G, byte R, byte A)[] Palette = BuildPalette();

    sealed class Ember { public System.Windows.Shapes.Ellipse Dot = null!; public TranslateTransform Move = new(); public double X, Y, Age, Life, Vx, Vy; public bool Alive; }
    readonly Ember[] embers = new Ember[8]; double untilEmber;
    static readonly Brush Spark = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x70)));
    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public UpdateFlames(System.Windows.Controls.Canvas canvas, FrameworkElement text)
    {
        this.canvas = canvas; this.text = text;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
        canvas.Children.Add(image);
        for (int i = 0; i < noise.Length; i++) noise[i] = (float)random.NextDouble();
        for (int i = 0; i < embers.Length; i++)
        {
            var e = new Ember(); e.Dot = new System.Windows.Shapes.Ellipse { Width = 1.6, Height = 1.6, Fill = Spark, Opacity = 0, RenderTransform = e.Move, IsHitTestVisible = false };
            canvas.Children.Add(e.Dot); embers[i] = e;
        }
    }

    // Glowing matter: transparent when cold, then dark red, orange, yellow and nearly white. Premultiplied BGRA for the bitmap.
    static (byte, byte, byte, byte)[] BuildPalette()
    {
        var stops = new (double V, double R, double G, double B)[] { (0, .25, 0, 0), (.25, .55, .06, .01), (.45, .95, .32, .04), (.65, 1, .62, .14), (.85, 1, .86, .45), (1, 1, .97, .82) };
        var result = new (byte, byte, byte, byte)[256];
        for (int i = 0; i < 256; i++)
        {
            double v = i / 255.0; int k = 0; while (k < stops.Length - 2 && v > stops[k + 1].V) k++;
            var (a, b) = (stops[k], stops[k + 1]); double t = Math.Clamp((v - a.V) / (b.V - a.V), 0, 1);
            double r = a.R + (b.R - a.R) * t, g = a.G + (b.G - a.G) * t, bl = a.B + (b.B - a.B) * t;
            double alpha = Math.Pow(Math.Clamp((v - .06) / .5, 0, 1), 1.3) * .95;
            result[i] = ((byte)(bl * alpha * 255), (byte)(g * alpha * 255), (byte)(r * alpha * 255), (byte)(alpha * 255));
        }
        return result;
    }

    // Smooth noise (bilinear over a tiling random grid), 0..1.
    float Noise(double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); float fx = (float)(x - x0), fy = (float)(y - y0);
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        int xa = x0 & (NoiseSize - 1), xb = (x0 + 1) & (NoiseSize - 1), ya = (y0 & (NoiseSize - 1)) * NoiseSize, yb = ((y0 + 1) & (NoiseSize - 1)) * NoiseSize;
        float top = noise[ya + xa] + (noise[ya + xb] - noise[ya + xa]) * fx, bottom = noise[yb + xa] + (noise[yb + xb] - noise[yb + xa]) * fx;
        return top + (bottom - top) * fy;
    }

    // Measures where each column of the words has its first ink (the letters drawn without their glow), and sizes the fire to the words.
    void LayOut()
    {
        int textW = Math.Max(1, (int)Math.Ceiling(text.ActualWidth)), textH = Math.Max(1, (int)Math.Ceiling(text.ActualHeight));
        var effect = text.Effect; text.Effect = null;
        var mask = new System.Windows.Media.Imaging.RenderTargetBitmap(textW, textH, 96, 96, PixelFormats.Pbgra32); mask.Render(text);
        text.Effect = effect;
        var alpha = new byte[textW * textH * 4]; mask.CopyPixels(alpha, textW * 4, 0);
        w = textW + 2 * Pad; h = Above + textH;
        heat = new float[w * h]; next = new float[w * h]; top = new int[w]; ink = new bool[w]; pixels = new byte[w * h * 4];
        int lowest = Above + textH * 6 / 10;
        for (int x = 0; x < w; x++)
        {
            int tx = x - Pad; top[x] = lowest; if (tx < 0 || tx >= textW) continue;
            for (int y = 0; y < textH; y++) if (alpha[(y * textW + tx) * 4 + 3] > 110) { top[x] = Above + y; ink[x] = true; break; }
        }
        // Only the words burn, not the mark in front of them: the first run of ink followed by a gap of four or more empty columns is the mark.
        int firstInk = Array.IndexOf(ink, true), gapEnd = -1;
        if (firstInk >= 0) { int run = 0; for (int x = firstInk; x < w; x++) { if (!ink[x]) run++; else { if (run >= 4) { gapEnd = x; break; } run = 0; } } }
        if (gapEnd > 0) for (int x = 0; x < gapEnd; x++) { ink[x] = false; top[x] = lowest; }
        // Columns without ink (spaces, the gaps in letters) take the edge of their nearest neighbour, so the fade line is continuous.
        for (int x = 0; x < w; x++) if (!ink[x])
        {
            for (int d = 1; d < 6; d++)
            {
                if (x - d >= 0 && ink[x - d]) { top[x] = top[x - d]; break; }
                if (x + d < w && ink[x + d]) { top[x] = top[x + d]; break; }
            }
        }
        bitmap = new System.Windows.Media.Imaging.WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        image.Source = bitmap; image.Width = w; image.Height = h;
        System.Windows.Controls.Canvas.SetLeft(image, -Pad); System.Windows.Controls.Canvas.SetTop(image, -Above);
        laidOutWidth = text.ActualWidth; laidOutText = (text as System.Windows.Controls.TextBlock)?.Text ?? "";
    }

    public void Clear()
    {
        Array.Clear(heat); image.Visibility = Visibility.Collapsed;
        foreach (var e in embers) { e.Alive = false; e.Dot.Opacity = 0; }
    }

    void Simulate(double wind)
    {
        // Feed: heat along the top of the letters. A slow noise along the words makes some places burn harder than others (the roots of the tongues).
        for (int x = 0; x < w; x++)
        {
            if (!ink[x]) continue;
            float feed = (float)(.62 + .38 * Noise(x * .22 + 7, time * 2.2) + .1 * (random.NextDouble() - .5));
            for (int y = top[x] + 1; y <= Math.Min(h - 1, top[x] + 2); y++) heat[y * w + x] = feed;
        }
        // Rise: each cell takes the heat of the cells below it, leaning with the draught, minus a cooling that comes from noise moving up with the flames.
        float lean = (float)Math.Clamp(wind, -.6, .6), left = 1 + lean, right = 1 - lean;
        for (int y = 0; y < h - 2; y++)
        {
            int row = y * w, below = row + w, below2 = below + w;
            for (int x = 1; x < w - 1; x++)
            {
                if (y > top[x]) { next[row + x] = heat[row + x]; continue; }   // inside the letters: only the feed lives there
                float sum = heat[below + x - 1] * left + heat[below + x] * 2 + heat[below + x + 1] * right + heat[below2 + x];
                float cool = (float)(.032 * (.3 + 1.5 * Noise(x * .2 + 31, (y + scroll) * .19)));
                float v = sum / 5 - cool; next[row + x] = v > 0 ? v : 0;
            }
        }
        for (int y = h - 2; y < h; y++) for (int x = 0; x < w; x++) next[y * w + x] = heat[y * w + x];
        (heat, next) = (next, heat);
    }

    void Draw()
    {
        for (int y = 0; y < h; y++)
        {
            float edge = y < 4 ? y / 4f : 1;   // the top of the room
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, p = i * 4;
                int distance = top[x] - y;   // cells above the letters
                if (distance <= 0) { pixels[p] = pixels[p + 1] = pixels[p + 2] = pixels[p + 3] = 0; continue; }
                float v = heat[i]; if (v <= .02f) { pixels[p] = pixels[p + 1] = pixels[p + 2] = pixels[p + 3] = 0; continue; }
                // Transparent at the letters, fully there 8 pixels above them (smoothstep).
                float f = Math.Min(1, (distance - 1) / 8f); f = f * f * (3 - 2 * f) * edge;
                var c = Palette[Math.Min(255, (int)(v * 255))];
                pixels[p] = (byte)(c.B * f); pixels[p + 1] = (byte)(c.G * f); pixels[p + 2] = (byte)(c.R * f); pixels[p + 3] = (byte)(c.A * f);
            }
        }
        bitmap!.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
    }

    public void Advance(double dt, bool active)
    {
        if (!active) { if (image.Visibility == Visibility.Visible || embers.Any(e => e.Alive)) Clear(); return; }
        if (text.ActualWidth < 20) return;
        string current = (text as System.Windows.Controls.TextBlock)?.Text ?? "";
        if (bitmap == null || Math.Abs(text.ActualWidth - laidOutWidth) > .5 || current != laidOutText) LayOut();
        image.Visibility = Visibility.Visible;
        time += dt; carry += Math.Min(dt, .2);
        double wind = .35 * Math.Sin(time * .8) + .18 * Math.Sin(time * 2.1 + 1);   // a draught that comes and goes
        while (carry >= Step) { carry -= Step; scroll += 1; Simulate(wind); }
        Draw();
        // Sparks: two or three a second, from where the fire is hottest, drifting up and twinkling as they cool.
        untilEmber -= dt;
        if (untilEmber <= 0)
        {
            untilEmber = .3 + random.NextDouble() * .5;
            if (embers.FirstOrDefault(e => !e.Alive) is { } e)
            {
                int x = Pad + random.Next(Math.Max(1, w - 2 * Pad));
                e.Alive = true; e.Age = 0; e.Life = .7 + random.NextDouble() * .7; e.X = x - Pad; e.Y = top[x] - Above - 6 - random.NextDouble() * 6;
                e.Vx = (random.NextDouble() - .5) * 10 + wind * 12; e.Vy = -(18 + random.NextDouble() * 14);
            }
        }
        foreach (var e in embers)
        {
            if (!e.Alive) continue;
            e.Age += dt; double k = e.Age / e.Life;
            if (k >= 1) { e.Alive = false; e.Dot.Opacity = 0; continue; }
            e.X += (e.Vx + 6 * Math.Sin(time * 5 + e.Life * 10)) * dt; e.Y += e.Vy * dt; e.Vy *= 1 - .6 * dt;
            e.Move.X = e.X; e.Move.Y = e.Y; e.Dot.Opacity = .9 * (1 - k) * (.75 + .25 * Math.Sin(time * 30 + e.Life * 7));
        }
    }
}

public partial class MainWindow
{
    // Diagnostics (--render <png> --render-update-badge --render-update-flames <folder>): two seconds of the update note at 30 frames a second, as PNG frames of the sidebar
    // corner around it. The window is off screen in --render, so the decorative clock does not run; the glow and the flames are advanced by hand, exactly as the clock does.
    async Task RenderUpdateFlames(string folder)
    {
        Directory.CreateDirectory(folder);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var dpi = VisualTreeHelper.GetDpi(this);
        var corner = UpdateBadge.TransformToAncestor(this).TransformBounds(new Rect(0, 0, UpdateBadge.ActualWidth, UpdateBadge.ActualHeight));
        var area = new Int32Rect((int)Math.Max(0, (corner.X - 16) * dpi.DpiScaleX), (int)Math.Max(0, (corner.Y - 40) * dpi.DpiScaleY), (int)((corner.Width + 32) * dpi.DpiScaleX), (int)((corner.Height + 56) * dpi.DpiScaleY));
        for (int i = 0; i < 60; i++)
        {
            updateGlowClient?.Advance(1 / 30.0); UpdateLayout();
            var whole = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ActualWidth * dpi.DpiScaleX), (int)(ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            whole.Render(this);
            var frame = new System.Windows.Media.Imaging.CroppedBitmap(whole, area);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
            using var file = File.Create(Path.Combine(folder, $"frame-{i:000}.png")); encoder.Save(file);
        }
    }
}
