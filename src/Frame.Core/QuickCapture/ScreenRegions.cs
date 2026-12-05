// Ported from FRAME Advanced Capture 0.2.1 (src/AdvancedCapture.Core/ScreenRegions.cs); namespace changed only.
namespace Frame.Core;

/// <summary>
/// Finds the visible frames around a point on a screenshot: a card, a panel or a box with a background of its own, such as a chat answer's information box on a web page.
/// From the point it fills the connected area of (nearly) the same colour as the surroundings of the point; text, icons and bars inside are holes in the fill and do not matter.
/// The bounding box of the fill is the frame. Then it looks just outside the frame (a border line or the next background) and does the same, which gives the frames around it, smallest first.
/// A fill that leaks over (nearly) the whole screen is a plain page, not a frame, and ends the search. Works on a 32-bit BGRA pixel array; contains no Windows calls.
/// </summary>
public static class ScreenRegions
{
    public const int MinSize = 24;

    /// <summary>
    /// The frames around (<paramref name="x"/>, <paramref name="y"/>), smallest first, each larger than the one before. <paramref name="limit"/> is the part of the picture that is searched (one monitor):
    /// nothing outside it is looked at, and a frame that fills 90 % or more of it in both directions is the page itself and not returned. Coordinates are those of the picture.
    /// </summary>
    public static IReadOnlyList<Box> Enclosing(byte[] bgra, int width, int height, int stride, int x, int y, Box limit, int maxLevels = 6, int tolerance = 8)
    {
        var result = new List<Box>();
        int lx0 = Math.Max(0, limit.X), ly0 = Math.Max(0, limit.Y), lx1 = Math.Min(width, limit.Right), ly1 = Math.Min(height, limit.Bottom);
        int lw = lx1 - lx0, lh = ly1 - ly0;
        if (lw < MinSize || lh < MinSize || x < lx0 || y < ly0 || x >= lx1 || y >= ly1 || bgra.Length < stride * (height - 1) + width * 4) return result;

        // The colour around the point: the most common colour in a small window (the point itself may be on text), and the nearest pixel that has it.
        var (seedColour, sx, sy) = SeedAround(bgra, stride, x, y, lx0, ly0, lx1, ly1);
        Box? previous = null;
        for (int level = 0; level < maxLevels; level++)
        {
            var frame = Fill(bgra, stride, sx, sy, seedColour, tolerance, lx0, ly0, lw, lh);
            if (frame == null) break;   // leaked over the page: no frame at this level, nor beyond
            if (previous != null && (frame.Area <= previous.Area || !frame.Contains(previous.X, previous.Y) || !frame.Contains(previous.Right - 1, previous.Bottom - 1))) break;
            if (frame.Width >= MinSize && frame.Height >= MinSize && frame.Contains(x, y)) result.Add(frame);
            previous = frame;
            // The next frame starts just outside this one: the border line or the background around it.
            if (!NextSeed(bgra, stride, frame, seedColour, tolerance, lx0, ly0, lx1, ly1, out sx, out sy, out seedColour)) break;
        }
        return result;
    }

    static int Colour(byte[] p, int stride, int x, int y) { int i = y * stride + x * 4; return p[i + 2] << 16 | p[i + 1] << 8 | p[i]; }
    static bool Near(int a, int b, int tolerance) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) <= tolerance && Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) <= tolerance && Math.Abs((a & 255) - (b & 255)) <= tolerance;

    static (int Colour, int X, int Y) SeedAround(byte[] p, int stride, int x, int y, int lx0, int ly0, int lx1, int ly1)
    {
        const int Radius = 8;
        var counts = new Dictionary<int, int>(); int best = Colour(p, stride, x, y), bestCount = 0;
        for (int yy = Math.Max(ly0, y - Radius); yy <= Math.Min(ly1 - 1, y + Radius); yy++)
            for (int xx = Math.Max(lx0, x - Radius); xx <= Math.Min(lx1 - 1, x + Radius); xx++)
            { int c = Colour(p, stride, xx, yy); int n = counts.TryGetValue(c, out var k) ? k + 1 : 1; counts[c] = n; if (n > bestCount) { bestCount = n; best = c; } }
        int bx = x, by = y, bestDistance = int.MaxValue;
        for (int yy = Math.Max(ly0, y - Radius); yy <= Math.Min(ly1 - 1, y + Radius); yy++)
            for (int xx = Math.Max(lx0, x - Radius); xx <= Math.Min(lx1 - 1, x + Radius); xx++)
            { if (Colour(p, stride, xx, yy) != best) continue; int d = (xx - x) * (xx - x) + (yy - y) * (yy - y); if (d < bestDistance) { bestDistance = d; bx = xx; by = yy; } }
        return (best, bx, by);
    }

    static bool NextSeed(byte[] p, int stride, Box frame, int current, int tolerance, int lx0, int ly0, int lx1, int ly1, out int sx, out int sy, out int colour)
    {
        sx = sy = 0; colour = 0;
        int cx = frame.X + frame.Width / 2, cy = frame.Y + frame.Height / 2;
        // Try a little outside each side, a few distances, middle of the side first; the first pixel that differs from the frame's own colour is the next seed.
        foreach (int distance in new[] { 1, 2, 4, 8 })
            foreach (var (px, py) in new[] { (frame.X - distance, cy), (frame.Right - 1 + distance, cy), (cx, frame.Y - distance), (cx, frame.Bottom - 1 + distance) })
            {
                if (px < lx0 || py < ly0 || px >= lx1 || py >= ly1) continue;
                int c = Colour(p, stride, px, py);
                if (Near(c, current, tolerance)) continue;
                sx = px; sy = py; colour = c; return true;
            }
        return false;
    }

    /// <summary>The bounding box of the area connected to the seed pixel with a colour near <paramref name="seed"/>. Null when it spreads over 90 % of the searched part in both directions (a page, not a frame).</summary>
    static Box? Fill(byte[] p, int stride, int startX, int startY, int seed, int tolerance, int lx0, int ly0, int lw, int lh)
    {
        var seen = new bool[lw * lh];
        bool Match(int x, int y) => Near(Colour(p, stride, lx0 + x, ly0 + y), seed, tolerance);
        int sx = startX - lx0, sy = startY - ly0;
        if (!Match(sx, sy)) return null;
        var stack = new Stack<(int X, int Y)>(); stack.Push((sx, sy));
        int minX = sx, maxX = sx, minY = sy, maxY = sy;
        while (stack.Count > 0)
        {
            var (x, y) = stack.Pop();
            if (seen[y * lw + x] || !Match(x, y)) continue;
            int l = x, r = x;
            while (l > 0 && !seen[y * lw + l - 1] && Match(l - 1, y)) l--;
            while (r < lw - 1 && !seen[y * lw + r + 1] && Match(r + 1, y)) r++;
            for (int i = l; i <= r; i++) seen[y * lw + i] = true;
            if (l < minX) minX = l; if (r > maxX) maxX = r; if (y < minY) minY = y; if (y > maxY) maxY = y;
            if (maxX - minX + 1 >= lw * .9 && maxY - minY + 1 >= lh * .9) return null;
            foreach (int ny in new[] { y - 1, y + 1 })
            {
                if (ny < 0 || ny >= lh) continue;
                bool run = false;
                for (int i = l; i <= r; i++)
                {
                    bool open = !seen[ny * lw + i] && Match(i, ny);
                    if (open && !run) stack.Push((i, ny));
                    run = open;
                }
            }
        }
        return new Box(lx0 + minX, ly0 + minY, maxX - minX + 1, maxY - minY + 1);
    }
}
