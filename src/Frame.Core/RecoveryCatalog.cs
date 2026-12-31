using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Frame.Core;

public sealed record RecoveryTrack(string Session, string Folder, Segment[] Segments, string[] Loose,
    TimeRange[] Coverage, TimeRange[] Recorded, string Note)
{
    public string Label => Path.GetFileName(Folder);
    public int Gaps => Math.Max(0, Coverage.Length - 1);
    public double Seconds => Coverage.Sum(x => x.End - x.Start);
}

public static class RecoveryCatalog
{
    public static bool Regular(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
    public static bool SessionName(string name) => Regex.IsMatch(name, @"^\d{8}-\d{6}-[a-fA-F0-9]{8}$");
    public static bool Part(string name) => Regex.IsMatch(name, @"^part-[0-9]{8,}\.mkv$");
    public static TimeRange[] Intersect(IEnumerable<TimeRange> requested, IEnumerable<TimeRange> coverage) =>
        (from r in requested from c in coverage
         let a = Math.Max(r.Start, c.Start) let b = Math.Min(r.End, c.End)
         where b > a orderby a select new TimeRange(a, b)).ToArray();

    public static RecoveryTrack Read(string folder)
    {
        string session = Path.GetDirectoryName(folder)!;
        string label = Path.GetFileName(folder);
        if (!SessionName(Path.GetFileName(session)) || !Regex.IsMatch(label, @"^Capture-[1-9]\d*$") ||
            !Regular(session) || !Regular(folder)) throw new IOException("Unexpected recovery folder.");
        var parts = Directory.EnumerateFiles(folder, "part-*.mkv").Where(f => Part(Path.GetFileName(f)) && Regular(f))
            .ToDictionary(f => Path.GetFileName(f)!, f => new FileInfo(f), StringComparer.OrdinalIgnoreCase);
        var segments = new List<Segment>();
        var coverage = new List<TimeRange>();
        string csv = Path.Combine(folder, "segments.csv");
        if (File.Exists(csv) && Regular(csv))
        {
            foreach (string line in File.ReadLines(csv))
            {
                var cells = line.Split(',');
                string name = cells[0].Trim('"');
                if (cells.Length != 3 || !parts.TryGetValue(name, out var part) || part.Length == 0 ||
                    !double.TryParse(cells[1], CultureInfo.InvariantCulture, out double start) ||
                    !double.TryParse(cells[2], CultureInfo.InvariantCulture, out double end) ||
                    !double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start ||
                    end > TimeSpan.MaxValue.TotalSeconds / 2 || (segments.Count > 0 && start < segments[^1].End - .05)) continue;
                parts.Remove(name);
                segments.Add(new(part.FullName, start, end, part.Length));
                if (coverage.Count == 0 || start > coverage[^1].End + .05) coverage.Add(new(start, end));
                else coverage[^1] = new(coverage[^1].Start, Math.Max(end, coverage[^1].End));
            }
        }
        TimeRange[] recorded = [];
        string note = "No reliable recording intervals. Raw footage may include pauses and earlier activity.";
        string journal = Path.Combine(session, "recording.json");
        try
        {
            if (coverage.Count > 0 && File.Exists(journal) && Regular(journal) && new FileInfo(journal).Length <= 4194304)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(journal));
                var entry = doc.RootElement.GetProperty("ranges").EnumerateArray().Single(x => x.GetProperty("Label").GetString() == label);
                var ranges = entry.GetProperty("Ranges").EnumerateArray().Select(r =>
                    new TimeRange(r.GetProperty("Start").GetDouble(),r.GetProperty("End").GetDouble())).ToList();
                double open = entry.GetProperty("Open").GetDouble();
                if (!double.IsFinite(open) || (open < 0 && open != -1)) throw new FormatException();
                if (open >= 0 && open < coverage[^1].End) ranges.Add(new(open, coverage[^1].End));
                double last = 0;
                foreach (var r in ranges)
                {
                    if (r == null || !double.IsFinite(r.Start) || !double.IsFinite(r.End) || r.Start < last || r.End <= r.Start)
                        throw new FormatException();
                    last = r.End;
                }
                recorded = Intersect(ranges, coverage);
                if (recorded.Length > 0)
                    note = "Recorded intervals only. Pauses excluded." +
                        (open >= 0 ? " The last interval was still open. Review its end." : "") +
                        (ranges.Sum(r => r.End - r.Start) - recorded.Sum(r => r.End - r.Start) > .05 ? " Some recorded time is missing." : "");
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException or InvalidOperationException) { }
        return new(session, folder, segments.ToArray(), parts.Values.Select(p => p.FullName).Order().ToArray(), coverage.ToArray(), recorded, note);
    }

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
    }
    public static bool TryTime(string text, out double seconds)
    {
        seconds = 0;
        var p = text.Trim().Replace(',', '.').Split(':');
        if (p.Length is < 1 or > 3) return false;
        for (int i = 0; i < p.Length; i++)
        {
            if (!double.TryParse(p[i], i == p.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None,
                CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value < 0 || i > 0 && value >= 60) return false;
            seconds = seconds * 60 + value;
        }
        return double.IsFinite(seconds);
    }
}
