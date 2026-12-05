// Ported from FRAME Advanced Capture 0.2.1 (src/AdvancedCapture.Core/ScreenArea.cs); namespace changed only.
namespace Frame.Core;

/// <summary>Chooses which monitor to record when a window is recorded from the screen instead of through the window itself. Contains no Windows calls.</summary>
public static class ScreenArea
{
    /// <summary>
    /// The monitor that holds most of <paramref name="area"/> (screen coordinates; monitors may have negative coordinates) and the part of the area on it: clipped to that monitor,
    /// with even width and height (encoders need even sizes). Null when the area does not touch any monitor or less than 64x64 pixels remain.
    /// </summary>
    public static (int Index, Box Crop)? Choose(IReadOnlyList<Box> monitors, Box area)
    {
        int bestIndex = -1; long bestOverlap = 0; Box? best = null;
        for (int i = 0; i < monitors.Count; i++)
        {
            int x0 = Math.Max(area.X, monitors[i].X), y0 = Math.Max(area.Y, monitors[i].Y), x1 = Math.Min(area.Right, monitors[i].Right), y1 = Math.Min(area.Bottom, monitors[i].Bottom);
            if (x1 <= x0 || y1 <= y0) continue;
            long overlap = (long)(x1 - x0) * (y1 - y0);
            if (overlap > bestOverlap) { bestOverlap = overlap; bestIndex = i; best = new Box(x0, y0, (x1 - x0) & ~1, (y1 - y0) & ~1); }
        }
        return best == null || best.Width < 64 || best.Height < 64 ? null : (bestIndex, best);
    }
}
