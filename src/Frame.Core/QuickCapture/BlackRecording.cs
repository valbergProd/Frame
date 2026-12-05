using System.Globalization;
using System.Text.RegularExpressions;

namespace Frame.Core;

/// <summary>
/// Tells whether a finished Advanced capture recording is (almost) completely black, so FRAME can explain why instead of leaving a black file without a word. FRAME-side addition. Windows and the browser blank protected video (streaming services such as Netflix, Disney+ or Prime Video use a protected video path) for every program that records
/// the screen, while the page around the video (controls, subtitles) is recorded normally; the result is a file that is black except for a few bright strips. FRAME does not work around that protection.
/// The input is the text of FFmpeg's <c>signalstats</c> filter (<c>lavfi.signalstats.YAVG</c> and <c>YHIGH</c> per sampled frame); no Windows calls.
/// </summary>
public static class BlackRecording
{
    /// <summary>A sampled frame is black when its 90th percentile luma is at most this (limited-range black is 16) and its average at most <see cref="MaxAverage"/>.</summary>
    public const double MaxHighLuma = 24, MaxAverage = 30;
    /// <summary>The share of sampled frames that must be black.</summary>
    public const double Share = .9;
    public const int MinFrames = 2;

    /// <summary>The text FRAME shows. It only explains; it does not suggest ways around the protection.</summary>
    public const string Explanation = "The recording is almost completely black. Video from streaming services (Netflix, Disney+, Prime Video and similar) and other protected video is blanked by Windows and the browser for every screen recorder, FRAME included; the page around the video (controls, subtitles) is still recorded. Other content (YouTube, local files, games, web pages) is not affected.";

    static readonly Regex Value = new(@"lavfi\.signalstats\.(YAVG|YHIGH)=([0-9.]+)", RegexOptions.Compiled);

    /// <summary>The FFmpeg arguments that print the statistics of one frame per second, for at most <paramref name="seconds"/> of the file, scaled down (cheap to compute).</summary>
    public static string[] Arguments(string file, int seconds = 30) =>
        ["-hide_banner", "-v", "error", "-t", seconds.ToString(CultureInfo.InvariantCulture), "-i", file, "-an", "-vf", "fps=1,scale=160:90,signalstats,metadata=mode=print:file=-", "-f", "null", "-"];

    /// <summary>Evaluates the statistics text. Fewer than <see cref="MinFrames"/> readable frames never count as black.</summary>
    public static (bool Black, int Frames, int BlackFrames) Evaluate(string stats)
    {
        double? average = null, high = null; int frames = 0, black = 0;
        void Finish()
        {
            if (average == null || high == null) return;
            frames++; if (high <= MaxHighLuma && average <= MaxAverage) black++;
            average = high = null;
        }
        foreach (Match m in Value.Matches(stats))
        {
            double v = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (m.Groups[1].Value == "YAVG") { if (average != null) Finish(); average = v; } else { high = v; Finish(); }
        }
        return (frames >= MinFrames && black >= Share * frames, frames, black);
    }
}
