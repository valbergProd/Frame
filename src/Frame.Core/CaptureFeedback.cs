namespace Frame.Core;

public static class CaptureFeedback
{
    public static string Clock(double seconds)
    {
        int s = (int)Math.Clamp(Math.Floor(seconds), 0, 3600);
        return $"{s / 60}:{s % 60:00}";
    }

    public static string SaveLabel(bool saving, bool shadow, double available, int target, string duration)
    {
        if (saving) return "Saving…";
        if (!shadow) return "Save last " + duration;
        if (available <= 0) return "Waiting for video";
        return available < 1 ? "Save < 1s" : "Save " + Clock(Math.Min(available, target));
    }

    public static string Hint(bool shadow, double available, int target, bool limited, string? reason)
    {
        if (shadow && reason != null) return reason;
        if (!shadow) return limited ? "Disk budget may shorten history. Adjust it in Settings." : "";
        string amount = available is > 0 and < 1 ? "< 1s" : Clock(Math.Min(available, target));
        return $"{amount} available  /  {Clock(target)} target" +
            (limited ? "  ·  Limited by disk budget" : available < target ? "  ·  Buffer filling" : "  ·  Ready");
    }

    public static string Remaining(double seconds) => seconds < 60 ? "Under 1 min" :
        seconds < 3600 ? $"{(int)(seconds / 60)} min" : $"{(int)(seconds / 3600)} h {(int)(seconds / 60) % 60:00} min";

    public static double ByteRate(int mbps, bool audio, int streams) =>
        (mbps + (audio ? .192 : 0)) * 125_000 * Math.Max(1, streams);

    // A conservative manual recording estimate. Allow space for raw segments, export staging and the final file.
    public static double Seconds(long freeBytes, double bytesPerSecond, double pendingBytes) =>
        bytesPerSecond <= 0 ? 0 : Math.Max(0, freeBytes - 512L * 1024 * 1024 - pendingBytes) / bytesPerSecond;

    public static string Advice(string message) =>
        message.Contains("disk space", StringComparison.OrdinalIgnoreCase) ? "Free space on the recording and recovery drives, then try again." :
        message.Contains("access", StringComparison.OrdinalIgnoreCase) ? "Choose a writable folder in Settings." :
        message.Contains("FFmpeg", StringComparison.OrdinalIgnoreCase) ? "Check the recording tools in Settings." :
        "Run Recording check before retrying.";
}
