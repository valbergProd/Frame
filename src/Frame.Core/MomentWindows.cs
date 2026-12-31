namespace Frame.Core;

public static class MomentWindows
{
    public static TimeRange[] Suggest(IEnumerable<double> markers, double duration, double before, double after)
    {
        if (!double.IsFinite(duration + before + after) || duration <= 0 || before < 0 || after < 0 || before + after <= 0)
            throw new ArgumentException("Choose a positive window around the markers.");
        List<TimeRange> ranges = [];
        foreach (var point in markers.Where(x => x >= 0 && x <= duration).Order())
        {
            double start = Math.Max(0, point-before), end = Math.Min(duration, point+after);
            if (end <= start) continue;
            if (ranges.Count > 0 && start <= ranges[^1].End) ranges[^1] = new(ranges[^1].Start, end);
            else ranges.Add(new(start,end));
        }
        return ranges.ToArray();
    }
}
