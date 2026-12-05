using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace Frame.App;

// Windows lookups for the smart screenshot (ported from FRAME Advanced Capture 0.2.1, Engine/Native.cs `Candidates`; code unchanged
// except that it lives in its own class and uses FRAME's Native.GetWindowRect).
static class QuickCaptureNative
{
    [DllImport("user32.dll")] static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, uint flags);

    /// <summary>What lies under a screen point according to UI Automation (images and regions) and the window rectangle, best first. Slow (can take seconds), so it runs off the UI thread.</summary>
    public static Candidate[] Candidates(int x, int y)
    {
        var result = new List<Candidate>();
        try
        {
            var element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            for (int i = 0; element != null && i < 8; i++, element = TreeWalker.ControlViewWalker.GetParent(element))
            {
                var r = element.Current.BoundingRectangle;
                if (r.IsEmpty) continue;
                bool semantic = element.Current.ControlType == ControlType.Image;
                result.Add(new(new((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height), semantic ? "Accessible image" : "Accessible region", semantic ? .95 : .65, semantic));
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { }
        var h = GetAncestor(WindowFromPoint(new(x, y)), 2);
        if (Native.GetWindowRect(h, out var rect)) result.Add(new(rect.Box, "Window bounds", .55, false));
        return CandidateRanking.Rank(result, x, y);
    }
}
