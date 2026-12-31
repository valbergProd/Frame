using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Frame.App;

public partial class MainWindow
{
    sealed record SavedItem(string Source, string? Path, string Status);
    sealed record Receipt(long Sequence, string Title, SavedItem[] Items);
    readonly List<Receipt> recent = [];
    long saveSequence;
    string? latestFile => recent.FirstOrDefault()?.Items.FirstOrDefault(i => i.Path != null)?.Path;

    void RememberSave(long sequence, string kind, IReadOnlyList<string> files, string[] sources, Exception? error = null)
    {
        if (files.Count == 0 || quitRequested) return;
        var items = new List<SavedItem>();
        for (int i = 0; i < Math.Max(files.Count, sources.Length); i++)
        {
            string source = sources.ElementAtOrDefault(i) ?? $"Capture {i + 1}";
            string? file = files.ElementAtOrDefault(i);
            items.Add(new(source, file, file != null ? "Saved" : i == files.Count && error != null ?
                "Failed · " + error.Message + " " + CaptureFeedback.Advice(error.Message) : "Not saved"));
        }
        string title = items.Count > 1 ? $"{kind} · {files.Count} of {items.Count} saved" : kind + " saved";
        var result = new Receipt(sequence, title, items.ToArray());
        recent.Add(result);
        recent.Sort((a, b) => b.Sequence.CompareTo(a.Sequence));
        if (recent.Count > 10) recent.RemoveAt(10);
        Notify(title + " · " + Path.GetFileName(files[0]));
        if (recent[0] != result) return;
        RecentButton.IsEnabled = true;
        RecentHint.Text = title;
        RecentButton.ToolTip = $"{title}\n{files[0]}\nOpen, trim or show in folder · Ctrl+Shift+L";
        AutomationProperties.SetName(RecentButton, "Last capture, " + title);
        if (!AdvancedFinalizing) ShowSavedVideo(files[0]);
    }

    void CaptureAction(string? path, string action)
    {
        try
        {
            if (path == null || !File.Exists(path)) throw new IOException("File unavailable. It may have been moved or deleted.");
            if (action == "Trim") { OpenTrim(path); return; }
            if (action == "Folder") Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Notify(e.Message);
            SaveOverlay.Present("Cannot open capture", e.Message, false);
        }
    }

    void OpenLatest()
    {
        if (latestFile == null) { SaveOverlay.Present("No captures yet", "Save a capture in this session first.", false); return; }
        CaptureAction(latestFile, "Open");
    }
    void SavedFolderClick(object sender, RoutedEventArgs e) => CaptureAction(savedVideoPath, "Folder");
    void SavedTrimClick(object sender, RoutedEventArgs e) => CaptureAction(savedVideoPath, "Trim");

    void SetupCaptureKeys()
    {
        PreviewKeyDown += (_, e) =>
        {
            if (hotkeyCaptureActive || e.IsRepeat || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return;
            if (e.Key == Key.L && RecentButton.IsEnabled) { e.Handled = true; RecentClick(this, e); }
            if (e.Key == Key.H) { e.Handled = true; HealthClick(this, e); }
        };
        HealthButton.ToolTip += " · Ctrl+Shift+H";
        AutomationProperties.SetAcceleratorKey(HealthButton, "Ctrl+Shift+H");
        AutomationProperties.SetAcceleratorKey(RecentButton, "Ctrl+Shift+L");
    }

    Window CaptureDialog(string title, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        var dialog = new Window
        {
            Title = "FRAME · " + title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 590, Height = Math.Min(660, SystemParameters.WorkArea.Height - 24), MinWidth = 420,
            MinHeight = 350, ShowInTaskbar = false,
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        };
        dialog.SetResourceReference(BackgroundProperty, "Background");
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        var rule = new Border { Width = 36, Height = 2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        rule.SetResourceReference(Border.BackgroundProperty, "Accent");
        body.Children.Add(rule);
        body.Children.Add(new TextBlock { Text = title, FontSize = 25, FontWeight = FontWeights.Light });
        return dialog;
    }

    static TextBlock Detail(Panel panel, string text, bool heading = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 15 : 13,
            FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, heading ? 16 : 5, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, heading ? "Text" : "Subtle");
        panel.Children.Add(label);
        return label;
    }

    void RecentClick(object sender, RoutedEventArgs e)
    {
        if (recent.Count == 0 || quitRequested) return;
        var dialog = CaptureDialog("Recent captures", out var body);
        Detail(body, "Up to ten saves from this session · newest first");
        foreach (var group in recent.ToArray())
        {
            var separator = new Border { Height = 1, Margin = new Thickness(0, 16, 0, 0) };
            separator.SetResourceReference(Border.BackgroundProperty, "Line");
            body.Children.Add(separator);
            Detail(body, group.Title, true);
            foreach (var item in group.Items)
            {
                var outcome = Detail(body, item.Source + " · " + item.Status);
                if (item.Path == null) outcome.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                if (item.Path is not { } path) continue;
                var name = Detail(body, Path.GetFileName(path));
                name.ToolTip = path;
                var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
                bool video = path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
                foreach (string action in video ? new[] { "Play", "Trim", "Folder" } : new[] { "Open", "Folder" })
                {
                    var button = ActionButton(action, () => { if (action == "Trim") dialog.Close(); CaptureAction(path, action); });
                    AutomationProperties.SetName(button, action + " " + Path.GetFileName(path));
                    row.Children.Add(button);
                }
                body.Children.Add(row);
            }
        }
        var close = ActionButton("Close", dialog.Close); close.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(close);
        dialog.ContentRendered += (_, _) => Descendants<Button>(dialog).FirstOrDefault()?.Focus();
        dialog.ShowDialog();
    }

    sealed record DiskEstimate(double Seconds, string Details, bool Limited);
    long diskDue;
    bool checkingSpace;
    DiskEstimate? disk;
    DiskEstimate EstimateStorage()
    {
        int count = settings.Combined || testSource.Length > 0 ? 1 : Math.Max(1, selected.Count);
        double main = CaptureFeedback.ByteRate(settings.BitrateMbps, settings.DesktopAudio || settings.Microphone, count);
        double area = dragRecording ? CaptureFeedback.ByteRate(settings.AdvancedBitrateMbps, settings.AdvancedRecordAudio, 1) : 0;
        // Reserve future publication space for the manual interval already pinned on disk.
        double pinned = main * engine.RecordedSeconds;
        double advanced = area * (videoEngine?.RecordedSeconds ?? 0);
        var volumes = new Dictionary<string, (double Rate, double Reserved)>(StringComparer.OrdinalIgnoreCase);
        void Add(string folder, double rate, double reserved)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(folder))!;
            var current = volumes.GetValueOrDefault(root);
            volumes[root] = (current.Rate + rate, current.Reserved + reserved);
        }
        Add(data, 2 * (main + area), pinned + advanced);
        Add(settings.OutputDirectory, main, pinned);
        if (area > 0) Add(settings.QuickVideosDirectory, area, advanced);
        double seconds = double.MaxValue;
        var notes = new List<string>();
        foreach (var (root, use) in volumes)
        {
            long free = new DriveInfo(root).AvailableFreeSpace;
            seconds = Math.Min(seconds, CaptureFeedback.Seconds(free, use.Rate, use.Reserved));
            notes.Add($"{root}  {free / 1073741824d:0.0} GiB free");
        }
        bool capped = settings.ReplayBudgetEnabled && main * settings.ReplaySeconds > settings.ReplayBudgetBytes;
        string details = string.Join("   ·   ", notes) + "\nApprox. " + CaptureFeedback.Remaining(seconds) +
            " of additional manual recording, allowing for temporary files and export. Actual use varies." +
            (capped ? $"\nDisk budget covers about {CaptureFeedback.Clock(settings.ReplayBudgetBytes / main)} of replay. Pinned recordings are excluded." : "") +
            (engine.Replay && engine.RetainedSeconds > settings.ReplaySeconds ? $"\nUp to {CaptureFeedback.Clock(engine.RetainedSeconds)} stays buffered until Shadow stops." : "");
        return new(seconds, details, seconds < 300);
    }

    void UpdateStorageHint()
    {
        if (checkingSpace || Environment.TickCount64 < diskDue) return;
        checkingSpace = true;
        try
        {
            disk = EstimateStorage();
            SpaceHint.Text = (disk.Limited ? "Low space · " : "~ ") + CaptureFeedback.Remaining(disk.Seconds) + " left";
            SpaceHint.ToolTip = disk.Details;
            SpaceHint.SetResourceReference(TextBlock.ForegroundProperty, disk.Limited ? "Accent" : "Subtle");
            AutomationProperties.SetHelpText(HealthButton, disk.Details);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            disk = null; SpaceHint.Text = "Check storage"; SpaceHint.ToolTip = ex.Message;
        }
        finally { diskDue = Environment.TickCount64 + 10000; checkingSpace = false; }
    }
}
