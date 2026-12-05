using System.Runtime.InteropServices;
using System.Text.Json;

namespace Frame.App;

// Feedback and crash reports: GitHub is the only channel, nothing is uploaded by FRAME itself. The buttons open FRAME's public "new issue" forms
// (.github/ISSUE_TEMPLATE) in the browser with non-personal facts filled in (FRAME version, Windows version, and for a crash the redacted crash summary); the user reads it and
// presses Submit on GitHub, or closes the page. Full logs: Settings > Advanced > Export diagnostics, then drag the ZIP into the issue.
public partial class MainWindow
{
    static string WindowsDescription => RuntimeInformation.OSDescription.Trim() + " · " + RuntimeInformation.OSArchitecture;
    string FeedbackUrl(string template, string title, IReadOnlyDictionary<string, string>? more = null)
    {
        var fields = new Dictionary<string, string> { ["version"] = CurrentRelease.ToString(), ["windows"] = WindowsDescription };
        if (more != null) foreach (var (k, v) in more) fields[k] = v;
        return FeedbackLinks.IssueUrl(UpdateRepository, template, title, fields);
    }
    internal string ProblemUrl() => FeedbackUrl("bug_report.yml", "[Bug] ");
    internal string IdeaUrl() => FeedbackUrl("feedback.yml", "[Feedback] ");
    // The redacted crash summary of the last session (Logs\crash.json), as a link to the crash report form.
    internal string CrashReportUrl()
    {
        string? json = null;
        try { if (DiagnosticLog.CrashFile is { } file && File.Exists(file)) json = File.ReadAllText(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string summary = FeedbackLinks.CrashSummary(json, text => DiagnosticsRedaction.Redact(text, profile, Environment.UserName, Environment.MachineName));
        string kind = ""; try { if (json != null) using (var d = JsonDocument.Parse(json)) kind = d.RootElement.TryGetProperty("type", out var t) ? t.GetString() ?? "" : ""; } catch (JsonException) { }
        return FeedbackUrl("crash_report.yml", "[Crash] " + (kind.Length > 0 ? kind.Split('.').Last() : "FRAME closed unexpectedly"), new Dictionary<string, string> { ["crash-details"] = summary });
    }
    // "Copy report": the redacted system summary (and, after a crash, the redacted crash summary) as text on the clipboard, to paste into a GitHub issue. Nothing is uploaded.
    internal string BuildReportText(bool withCrash)
    {
        string text = DiagnosticsExport.Report(CollectDiagnosticsContext());
        if (!withCrash) return text;
        string? json = null;
        try { if (DiagnosticLog.CrashFile is { } file && File.Exists(file)) json = File.ReadAllText(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return "Crash" + Environment.NewLine + FeedbackLinks.CrashSummary(json, t => DiagnosticsRedaction.Redact(t, profile, Environment.UserName, Environment.MachineName)) + Environment.NewLine + Environment.NewLine + text;
    }
    bool CopyReport(bool withCrash)
    {
        try
        {
            string text = BuildReportText(withCrash);
            for (int attempt = 0; ; attempt++)
            {
                try { System.Windows.Clipboard.SetText(text); break; }
                catch (System.Runtime.InteropServices.COMException) when (attempt < 4) { Thread.Sleep(60); } // another program holds the clipboard for a moment
            }
            Notify("Report copied. Paste it into the GitHub issue. Personal names were removed; please read it first, issues are public."); DiagnosticLog.Write("feedback", "User copied the report text");
            return true;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
        { Notify("The report could not be copied: " + e.Message); DiagnosticLog.Error("feedback", "Copy report failed", e); return false; }
    }
    void ReportProblem() { OpenLink(ProblemUrl()); DiagnosticLog.Write("feedback", "User opened the problem report form"); }
    void SendFeedback() { OpenLink(IdeaUrl()); DiagnosticLog.Write("feedback", "User opened the feedback form"); }
}
