using System.Text;
using System.Text.Json;

namespace Frame.Core;

// Links to FRAME's public GitHub issue forms (.github/ISSUE_TEMPLATE) with fields filled in. Nothing is sent: the browser opens the "new issue" page and the user
// presses Submit there (or closes it). Only non-personal facts are put into a link by the app (FRAME version, Windows version, and a crash summary that went through
// DiagnosticsRedaction); everything else the user types or attaches themselves. Pure logic, no I/O.
public static class FeedbackLinks
{
    /// <summary>Browsers and GitHub accept long links but not unlimited ones; fields are shortened (longest first) to stay below this.</summary>
    public const int MaxUrlLength = 7000;

    public static string IssueUrl(string repository, string template, string title, IReadOnlyDictionary<string, string> fields)
    {
        var values = fields.ToDictionary(f => f.Key, f => f.Value ?? "");
        for (int guard = 0; guard < 200; guard++)
        {
            string url = Build(repository, template, title, values);
            if (url.Length <= MaxUrlLength) return url;
            var longest = values.OrderByDescending(v => v.Value.Length).First();
            if (longest.Value.Length <= 60) return url;
            int keep = Math.Max(40, longest.Value.Length - Math.Max(200, (url.Length - MaxUrlLength) / 3)); // the encoded size is about 3x for special characters
            values[longest.Key] = longest.Value[..keep].TrimEnd() + "\n… (shortened)";
        }
        return Build(repository, template, title, values);
    }

    static string Build(string repository, string template, string title, IReadOnlyDictionary<string, string> values)
    {
        var url = new StringBuilder("https://github.com/").Append(repository).Append("/issues/new?template=").Append(Uri.EscapeDataString(template)).Append("&title=").Append(Uri.EscapeDataString(title));
        foreach (var (key, value) in values) if (value.Length > 0) url.Append('&').Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        return url.ToString();
    }

    /// <summary>
    /// A short, readable summary of Logs\crash.json (time, version, where it was caught, exception type and message, the first lines of the stack) for the crash report form.
    /// <paramref name="redact"/> removes the user name, computer name, profile folder and similar (DiagnosticsRedaction); it is applied to the whole text. Never throws.
    /// </summary>
    public static string CrashSummary(string? crashJson, Func<string, string> redact, int maxStackLines = 14)
    {
        if (string.IsNullOrWhiteSpace(crashJson)) return "No crash file was found: FRAME may have been ended from outside (Task Manager, power loss, Windows update) without an error being caught.";
        try
        {
            using var document = JsonDocument.Parse(crashJson); var root = document.RootElement;
            string Get(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var text = new StringBuilder();
            text.AppendLine("When: " + Get("at")).AppendLine("Version: " + Get("version")).AppendLine("Caught in: " + Get("source")).AppendLine("Type: " + Get("type")).AppendLine("Message: " + Get("message"));
            var stack = Get("exception").Replace("\r\n", "\n").Split('\n').Take(maxStackLines);
            text.AppendLine("Stack (first lines):").AppendLine(string.Join("\n", stack));
            return redact(text.ToString().Trim());
        }
        catch (JsonException) { return "The crash file could not be read."; }
    }
}
