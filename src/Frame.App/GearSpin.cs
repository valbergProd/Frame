using System.Windows;

namespace Frame.App;

// The gear of the Settings navigation entry turns slowly. It is a client of the decorative clock (CaptureAtmosphere), so it only moves while FRAME is on screen (not in the tray,
// minimized, cloaked, locked) and when Windows animations are on. Dark and Light run no decorative clock at all, so the gear does not start one there: it turns only while the mouse is
// over it or Settings is open.
sealed class GearSpinClient(System.Windows.Media.RotateTransform transform, Func<bool> wants) : IDecorativeClient
{
    const double DegreesPerSecond = 24;
    public bool WantsFrames => wants();
    public bool FullRate => false;
    public void Advance(double dt) => transform.Angle = (transform.Angle + dt * DegreesPerSecond) % 360;
    public void Present() { }
    public void Changed(CaptureAtmosphere atmosphere) => atmosphere.Refresh();
}

public partial class MainWindow
{
    GearSpinClient? gearSpin;
    void InitGearSpin()
    {
        gearSpin = new GearSpinClient(GearSpin, () => mode is not (VisualMode.Dark or VisualMode.Light));
        atmosphere.Attach(gearSpin);
        // The glyph turns about the centre of its own ink (the layout box of a symbol glyph is not centred on it: turning about the box centre would carry the gear along a small orbit).
        void Centre() { if (NavCorners.InkBounds(GearGlyph) is { } ink) { GearSpin.CenterX = ink.X + ink.Width / 2; GearSpin.CenterY = ink.Y + ink.Height / 2; } }
        GearGlyph.Loaded += (_, _) => Centre(); GearGlyph.SizeChanged += (_, _) => Centre(); Centre();
        SettingsNav.MouseEnter += (_, _) => UpdateGearFallback(); SettingsNav.MouseLeave += (_, _) => UpdateGearFallback();
        IsVisibleChanged += (_, _) => UpdateGearFallback(); StateChanged += (_, _) => UpdateGearFallback();
    }
    // Dark and Light: no decorative clock exists, so the gear uses a small, rate-limited WPF animation, only while the mouse is over it or Settings is open and FRAME is on screen.
    bool gearAnimating;
    internal void UpdateGearFallback()
    {
        bool dim = mode is VisualMode.Dark or VisualMode.Light;
        bool run = dim && IsVisible && WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation && (currentPage == SettingsPage || SettingsNav.IsMouseOver);
        if (run == gearAnimating) return; gearAnimating = run;
        if (run)
        {
            var spin = new System.Windows.Media.Animation.DoubleAnimation(GearSpin.Angle, GearSpin.Angle + 360, TimeSpan.FromSeconds(15)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(spin, 20); GearSpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, spin);
        }
        else { double now = GearSpin.Angle; GearSpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null); GearSpin.Angle = now % 360; }
    }
    internal void GearChanged() { gearSpin?.Changed(atmosphere); UpdateGearFallback(); }
}
