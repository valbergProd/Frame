using D = System.Drawing;
using F = System.Windows.Forms;

namespace Frame.App;

// Ported from FRAME Advanced Capture 0.2.1 (C:\dev\AdvancedCapture, state 2026-11-28): SelectionOverlay (Engine/Screenshot.cs) and RegionFrame +
// RegionPicker (DragCapture.cs). Bodies unchanged except namespaces and Native.Candidates -> QuickCaptureNative. RecordingChip (DragCapture.cs) added with drag video (phase 3).
// All windows set SetWindowDisplayAffinity(0x11): they are never part of a screenshot or a recording.

internal sealed class SelectionOverlay : F.Form
{
    readonly D.Bitmap snapshot;
    readonly D.Rectangle desktop;
    Candidate[] accessible;   // what the accessibility tree and the windows said at the start (kept as a fallback)
    Candidate[] candidates = [];       // frames found around the pointer on the picture, then those; the pointer moving makes a new list
    readonly byte[] pixels; readonly int stride;
    D.Point lastTarget;
    D.Point start, cursor;
    D.Rectangle selection;
    bool dragging; D.Rectangle beforeDrag;
    int candidate;
    public Box? Selection { get; private set; }
    internal IReadOnlyList<Candidate> Frames => candidates;   // diagnostics (--smart-test)
    public SelectionOverlay(Candidate[] accessible)
    {
        this.accessible = accessible; desktop = F.SystemInformation.VirtualScreen;
        snapshot = Screenshot.Grab(new(desktop.X, desktop.Y, desktop.Width, desktop.Height));
        var data = snapshot.LockBits(new D.Rectangle(0, 0, snapshot.Width, snapshot.Height), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppArgb);
        try { stride = data.Stride; pixels = new byte[Math.Abs(stride) * snapshot.Height]; System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); } finally { snapshot.UnlockBits(data); }
        FormBorderStyle = F.FormBorderStyle.None; StartPosition = F.FormStartPosition.Manual; Bounds = desktop;
        TopMost = true; ShowInTaskbar = false; DoubleBuffered = true; KeyPreview = true; Cursor = F.Cursors.Cross;
        Retarget(F.Cursor.Position);
    }

    /// <summary>Adds what the accessibility tree and the windows said (found after the overlay opened). Keeps the choice the user is on when they have already used Tab.</summary>
    internal void SetAccessible(Candidate[] found) { accessible = found; if (candidate == 0 && !dragging) Retarget(lastTarget); }

    /// <summary>
    /// Finds what is under <paramref name="point"/> (screen pixels): the visible frames around it on the picture (a card, a panel, an image area), smallest first, then what the accessibility tree and
    /// the windows said. The smallest is highlighted; Tab steps to larger ones, Shift+Tab back.
    /// </summary>
    void Retarget(D.Point point)
    {
        lastTarget = point;
        var monitor = F.Screen.FromPoint(point).Bounds; var limit = new Box(monitor.X - desktop.X, monitor.Y - desktop.Y, monitor.Width, monitor.Height);
        IReadOnlyList<Box> frames = []; try { frames = ScreenRegions.Enclosing(pixels, snapshot.Width, snapshot.Height, stride, point.X - desktop.X, point.Y - desktop.Y, limit); } catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { }
        var all = accessible.Where(c => c.Bounds.Contains(point.X, point.Y)).ToList();
        all.AddRange(frames.Select(f => new Candidate(new Box(f.X + desktop.X, f.Y + desktop.Y, f.Width, f.Height), "Frame", .8, false)));
        var ranked = new List<Candidate>();
        foreach (var c in CandidateRanking.Rank(all, point.X, point.Y))   // nearly the same box twice (a frame and its border) is one choice
            if (!ranked.Any(r => Math.Abs(r.Bounds.X - c.Bounds.X) <= 4 && Math.Abs(r.Bounds.Y - c.Bounds.Y) <= 4 && Math.Abs(r.Bounds.Right - c.Bounds.Right) <= 4 && Math.Abs(r.Bounds.Bottom - c.Bounds.Bottom) <= 4)) ranked.Add(c);
        candidates = [.. ranked]; candidate = 0;
        if (candidates.Length > 0) ChooseCandidate(); else { selection = D.Rectangle.Empty; Invalidate(); }
    }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Native.SetWindowDisplayAffinity(Handle, 0x11); Activate(); }
    void ChooseCandidate() { var b = candidates[(candidate % candidates.Length + candidates.Length) % candidates.Length].Bounds; selection = new(b.X - desktop.X, b.Y - desktop.Y, b.Width, b.Height); Invalidate(); }
    protected override void OnMouseDown(F.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == F.MouseButtons.Left) { dragging = true; start = e.Location; beforeDrag = selection; }
        else if (e.Button == F.MouseButtons.Right) { DialogResult = F.DialogResult.Cancel; Close(); }   // right click cancels
    }
    protected override void OnMouseMove(F.MouseEventArgs e)
    {
        base.OnMouseMove(e); cursor = e.Location;
        if (!dragging && Math.Abs(e.X + desktop.X - lastTarget.X) + Math.Abs(e.Y + desktop.Y - lastTarget.Y) >= 8) Retarget(new D.Point(e.X + desktop.X, e.Y + desktop.Y));   // the highlight follows the pointer
        if (dragging) selection = D.Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X), Math.Max(start.Y, e.Y)); Invalidate();
    }
    // The left mouse button captures: a click takes the highlighted region, a drag takes the rectangle that was dragged (no Enter needed).
    protected override void OnMouseUp(F.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != F.MouseButtons.Left || !dragging) return;
        dragging = false;
        bool clicked = Math.Abs(e.X - start.X) < 4 && Math.Abs(e.Y - start.Y) < 4;
        if (clicked) selection = beforeDrag;   // a click without a drag takes the highlighted region as it was (possibly moved with the arrow keys)
        else selection = D.Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X), Math.Max(start.Y, e.Y));
        Accept();
    }
    void Accept()
    {
        selection.Intersect(new D.Rectangle(D.Point.Empty, desktop.Size));
        if (selection.Width <= 2 || selection.Height <= 2) return;
        Selection = new(selection.X + desktop.X, selection.Y + desktop.Y, selection.Width, selection.Height); DialogResult = F.DialogResult.OK; Close();
    }
    protected override void OnKeyDown(F.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == F.Keys.Escape) { DialogResult = F.DialogResult.Cancel; Close(); }
        if (e.KeyCode == F.Keys.Tab && candidates.Length > 0) { candidate += e.Shift ? -1 : 1; ChooseCandidate(); e.Handled = true; }   // arrows move the highlighted region; a left click captures it
        int d = e.Control ? 10 : 1;
        if (e.KeyCode == F.Keys.Left) { if (e.Shift) selection.Width -= d; else selection.X -= d; }
        if (e.KeyCode == F.Keys.Right) { if (e.Shift) selection.Width += d; else selection.X += d; }
        if (e.KeyCode == F.Keys.Up) { if (e.Shift) selection.Height -= d; else selection.Y -= d; }
        if (e.KeyCode == F.Keys.Down) { if (e.Shift) selection.Height += d; else selection.Y += d; }
        if (e.KeyCode is F.Keys.Left or F.Keys.Right or F.Keys.Up or F.Keys.Down)
        {
            selection.Width = Math.Clamp(selection.Width, 3, desktop.Width); selection.Height = Math.Clamp(selection.Height, 3, desktop.Height);
            selection.X = Math.Clamp(selection.X, 0, desktop.Width - selection.Width); selection.Y = Math.Clamp(selection.Y, 0, desktop.Height - selection.Height); e.Handled = true;
        }
        Invalidate();
    }
    protected override void OnPaint(F.PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(snapshot, 0, 0);
        using var shade = new D.SolidBrush(D.Color.FromArgb(145, 5, 9, 15)); e.Graphics.FillRectangle(shade, ClientRectangle);
        if (selection.Width > 0 && selection.Height > 0)
        {
            e.Graphics.DrawImage(snapshot, selection, selection, D.GraphicsUnit.Pixel);
            using var pen = new D.Pen(D.Color.FromArgb(94, 232, 242), 2); e.Graphics.DrawRectangle(pen, selection);
        }
        using var font = new D.Font("Segoe UI", 12); using var white = new D.SolidBrush(D.Color.White);
        string text = $"FRAME   ·   {selection.Width} × {selection.Height}    Click to capture  ·  Drag to select  ·  Tab larger frame, Shift+Tab smaller  ·  Arrows move  ·  Shift+arrows resize  ·  Esc / right click cancel";
        if (candidates.Length > 0) text += "    Now: " + candidates[(candidate % candidates.Length + candidates.Length) % candidates.Length].Source;
        int bx = Math.Clamp(cursor.X - 280, 12, Math.Max(12, Width - 1000)), by = Math.Clamp(cursor.Y + 110, 12, Math.Max(12, Height - 60));
        e.Graphics.FillRectangle(D.Brushes.Black, bx, by, Math.Min(1000, Width - 24), 38); e.Graphics.DrawString(text, font, white, bx + 12, by + 8);
        var src = new D.Rectangle(Math.Clamp(cursor.X - 10, 0, Math.Max(0, Width - 20)), Math.Clamp(cursor.Y - 10, 0, Math.Max(0, Height - 20)), 20, 20);
        var dst = new D.Rectangle(Math.Clamp(cursor.X + 25, 0, Math.Max(0, Width - 100)), Math.Clamp(cursor.Y + 25, 0, Math.Max(0, Height - 100)), 80, 80);
        e.Graphics.InterpolationMode = D.Drawing2D.InterpolationMode.NearestNeighbor; e.Graphics.DrawImage(snapshot, dst, src, D.GraphicsUnit.Pixel); e.Graphics.DrawRectangle(D.Pens.Cyan, dst);
        e.Graphics.DrawLine(D.Pens.Cyan, dst.X + 40, dst.Y, dst.X + 40, dst.Bottom); e.Graphics.DrawLine(D.Pens.Cyan, dst.X, dst.Y + 40, dst.Right, dst.Y + 40);
    }
    protected override void Dispose(bool disposing) { if (disposing) snapshot.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// A coloured frame around a screen area. It is a window of its own that never takes the mouse or the focus (clicks go through it) and that Windows leaves out of every screen capture,
/// so it is visible to the user but not part of a recording or a screenshot.
/// </summary>
sealed class RegionFrame : F.Form
{
    const int ExToolWindow = 0x80, ExNoActivate = 0x08000000, ExTransparent = 0x20;
    public const int Thickness = 4, Gap = 3;
    public static readonly D.Color Green = D.Color.FromArgb(0x2E, 0xD1, 0x5A), Red = D.Color.FromArgb(0xE5, 0x2D, 0x2D);

    public RegionFrame()
    {
        FormBorderStyle = F.FormBorderStyle.None; ShowInTaskbar = false; StartPosition = F.FormStartPosition.Manual; TopMost = true; Opacity = .99; BackColor = Green;
    }
    protected override F.CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= ExToolWindow | ExNoActivate | ExTransparent; return cp; } }
    protected override bool ShowWithoutActivation => true;
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Native.SetWindowDisplayAffinity(Handle, 0x11); } catch (EntryPointNotFoundException) { } }

    /// <summary>Draws the frame just outside <paramref name="area"/> (screen pixels), in <paramref name="color"/>.</summary>
    public void SetArea(D.Rectangle area, D.Color color)
    {
        var outer = D.Rectangle.Inflate(area, Gap + Thickness, Gap + Thickness);
        Bounds = outer;
        var frame = new D.Region(new D.Rectangle(0, 0, outer.Width, outer.Height));
        using var hole = new D.Region(new D.Rectangle(Thickness, Thickness, Math.Max(0, outer.Width - 2 * Thickness), Math.Max(0, outer.Height - 2 * Thickness)));
        frame.Exclude(hole); Region = frame; BackColor = color;
    }
}

/// <summary>
/// Lets the user drag a rectangle anywhere on the screens. A faint layer over all screens takes the mouse; the rectangle is shown as a green frame while the button is held.
/// Esc or the right mouse button cancels. Returns the area in screen pixels, or null when cancelled or too small (under 24x24 pixels).
/// </summary>
sealed class RegionPicker : F.Form
{
    readonly RegionFrame frame = new();
    D.Point start; bool dragging, completed; D.Rectangle selection;

    RegionPicker()
    {
        FormBorderStyle = F.FormBorderStyle.None; ShowInTaskbar = false; StartPosition = F.FormStartPosition.Manual; Bounds = F.SystemInformation.VirtualScreen; TopMost = true;
        BackColor = D.Color.Black; Opacity = .18; Cursor = F.Cursors.Cross; KeyPreview = true; DoubleBuffered = true;
    }
    static D.Rectangle Normalize(D.Point a, D.Point b) => D.Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    protected override void OnMouseDown(F.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == F.MouseButtons.Left) { dragging = true; start = F.Cursor.Position; frame.SetArea(new D.Rectangle(start, D.Size.Empty), RegionFrame.Green); if (!frame.Visible) frame.Show(); }
        else Close();
    }
    protected override void OnMouseMove(F.MouseEventArgs e) { base.OnMouseMove(e); if (dragging) frame.SetArea(Normalize(start, F.Cursor.Position), RegionFrame.Green); }
    protected override void OnMouseUp(F.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != F.MouseButtons.Left || !dragging) return;
        dragging = false; selection = Normalize(start, F.Cursor.Position); completed = selection.Width >= 24 && selection.Height >= 24; Close();
    }
    protected override void OnKeyDown(F.KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == F.Keys.Escape) Close(); }

    /// <summary>
    /// Shows the picker and waits for the drag. With <paramref name="keepFrame"/> the green frame stays open and is returned (the caller recolours it and closes it); otherwise it is closed.
    /// </summary>
    public static (Box Area, RegionFrame? Frame)? Pick(bool keepFrame)
    {
        using var picker = new RegionPicker();
        picker.ShowDialog();   // a modal loop on this thread: the rest of the application keeps working
        if (!picker.completed) { picker.frame.Dispose(); return null; }
        var r = picker.selection; var box = new Box(r.X, r.Y, r.Width, r.Height);
        if (keepFrame) return (box, picker.frame);
        picker.frame.Dispose(); return (box, null);
    }
}

/// <summary>The small "REC · Stop" button beside the red frame. Also left out of screen captures; clicking it stops the recording.</summary>
sealed class RecordingChip : F.Form
{
    const int ExToolWindow = 0x80, ExNoActivate = 0x08000000, CancelHintWidth = 132;
    public RecordingChip(Action stop)
    {
        FormBorderStyle = F.FormBorderStyle.None; ShowInTaskbar = false; StartPosition = F.FormStartPosition.Manual; TopMost = true; Size = new D.Size(132 + CancelHintWidth, 30); BackColor = D.Color.FromArgb(0xB4, 0x1F, 0x1F);
        var label = new F.Label { Text = "●  REC     ■  Stop", ForeColor = D.Color.White, Dock = F.DockStyle.Left, Width = 132, TextAlign = D.ContentAlignment.MiddleCenter, Font = new D.Font("Segoe UI", 9f, D.FontStyle.Bold), Cursor = F.Cursors.Hand };
        label.Click += (_, _) => stop();
        // a click inside the frame saves the recording and Esc cancels it; the chip says so (the hint is not a button).
        var hint = new F.Label { Text = "Press Esc to cancel", ForeColor = D.Color.FromArgb(0xFF, 0xDD, 0xDD), Dock = F.DockStyle.Fill, TextAlign = D.ContentAlignment.MiddleLeft, Font = new D.Font("Segoe UI", 8.25f), Cursor = F.Cursors.Default };
        Controls.Add(hint); Controls.Add(label);
    }
    protected override F.CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= ExToolWindow | ExNoActivate; return cp; } }
    protected override bool ShowWithoutActivation => true;
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Native.SetWindowDisplayAffinity(Handle, 0x11); } catch (EntryPointNotFoundException) { } }

    /// <summary>Puts the chip below the right end of the area, or above it when there is no room below.</summary>
    public void PlaceNear(D.Rectangle area)
    {
        var screen = F.Screen.FromRectangle(area).Bounds;
        int y = area.Bottom + RegionFrame.Gap + RegionFrame.Thickness + 6; if (y + Height > screen.Bottom) y = Math.Max(screen.Top, area.Top - RegionFrame.Gap - RegionFrame.Thickness - 6 - Height);
        int x = Math.Clamp(area.Right - Width, screen.Left, Math.Max(screen.Left, screen.Right - Width));
        Location = new D.Point(x, y);
    }
}
