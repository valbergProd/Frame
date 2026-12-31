using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Frame.App;

public partial class MainWindow
{
    string RecoveryRoot => Path.Combine(data, "Recovery");
    bool ActiveSession(string path) => engine.SessionRoot == path || videoEngine?.SessionRoot == path || saves.Any(s => s.Engine.SessionRoot == path);
    sealed record RecoveryChoice(RecoveryTrack Track, string? Loose, string Title)
    {
        public override string ToString() => Title;
    }
    static IEnumerable<RecoveryChoice> Tracks(string root, HashSet<string?> excluded, List<string> skipped)
    {
        var rows = new List<RecoveryChoice>();
        if (!Directory.Exists(root)) return rows;
        if (!RecoveryCatalog.Regular(root)) throw new IOException("Recovery is a linked directory. Inspect it manually.");
        foreach (string session in Directory.GetDirectories(root).OrderDescending())
        {
            string name = Path.GetFileName(session);
            if (!RecoveryCatalog.SessionName(name) || excluded.Contains(session)) continue;
            try
            {
                if (!RecoveryCatalog.Regular(session)) continue;
                string stamp = DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date) ? date.ToString("g") : name;
                string[] sources = [];
                try
                {
                    string journal = Path.Combine(session, "recording.json");
                    if (File.Exists(journal) && RecoveryCatalog.Regular(journal) && new FileInfo(journal).Length <= 4194304)
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(journal));
                        if (doc.RootElement.TryGetProperty("SourceNames", out var names)) sources = names.Deserialize<string[]>() ?? [];
                    }
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException) { }
                foreach (string folder in Directory.GetDirectories(session, "Capture-*").Order())
                {
                    try
                    {
                        var t = RecoveryCatalog.Read(folder);
                        string source = int.TryParse(t.Label.AsSpan(8), out int id) && id > 0 && id <= sources.Length ? sources[id-1] : t.Label;
                        string title = $"{stamp}   ·   {source}";
                        if (t.Segments.Length != 0) rows.Add(new(t, null, $"{title}   ·   {RecoveryCatalog.Clock(t.Seconds)}   ·   {t.Segments.Sum(s => s.Bytes)/1048576d:N1} MB"));
                        foreach (var part in t.Loose)
                            rows.Add(new(t, part, $"{title}   ·   Raw {Path.GetFileName(part)}   ·   {new FileInfo(part).Length/1048576d:N1} MB"));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(folder); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(session); }
        }
        return rows;
    }
    static void CheckRecoveryInput(RecoveryChoice item)
    {
        var t = item.Track;
        if (!RecoveryCatalog.Regular(Path.GetDirectoryName(t.Session)!) || !RecoveryCatalog.Regular(t.Session) || !RecoveryCatalog.Regular(t.Folder))
            throw new IOException("Recovery folder changed. Reopen Recovery Center.");
        foreach (string file in item.Loose != null ? new[] { item.Loose } : t.Segments.Select(s => s.Path))
            if (!RecoveryCatalog.Part(Path.GetFileName(file)) || Path.GetDirectoryName(file) != t.Folder || !RecoveryCatalog.Regular(file))
                throw new IOException("Recovery input changed.");
    }
    static async Task<string> RenderRecovery(string exe, Settings profile, RecoveryChoice item, TimeRange[] ranges, string scratch)
    {
        CheckRecoveryInput(item);
        Directory.CreateDirectory(scratch);
        profile.OutputDirectory = scratch;
        if (item.Loose != null)
        {
            string path = Path.Combine(scratch, "isolated.mp4");
            var result = await Backend.Run(exe, ["-v", "error", "-n", "-i", item.Loose, "-map", "0:v:0", "-map", "0:a?", "-c:v", "libx264", "-preset", "veryfast", "-c:a", "aac", path], 3600, ProcessPriorityClass.BelowNormal);
            if (result.Code != 0) throw new IOException("Could not read this raw part. The original is preserved.");
            await Backend.Verify(exe, path);
            return path;
        }
        var first = item.Track.Segments.FirstOrDefault(s => ranges.Any(r => s.Start < r.End && s.End > r.Start))
            ?? throw new IOException("No available video in the selected interval.");
        var audio = await Backend.Run(Path.Combine(Path.GetDirectoryName(exe)!,"ffprobe.exe"),
            ["-v","error","-select_streams","a:0","-show_entries","stream=channel_layout","-of","csv=p=0",first.Path]);
        // Recovery must use the original channel choices even if today's recording profile differs.
        profile.DesktopMono = profile.MicrophoneMono = false;
        string journal = Path.Combine(item.Track.Session, "recording.json");
        if (audio.Text.Trim() == "quad" && File.Exists(journal) && RecoveryCatalog.Regular(journal) && new FileInfo(journal).Length <= 4194304)
        {
            try
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(journal));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    profile.DesktopMono = doc.RootElement.TryGetProperty("DesktopMono", out var d) && d.ValueKind == JsonValueKind.True;
                    profile.MicrophoneMono = doc.RootElement.TryGetProperty("MicrophoneMono", out var m) && m.ValueKind == JsonValueKind.True;
                }
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        await using var pipeline = new CapturePipeline(exe, profile, new("libx264", "CPU", false, false), [], scratch, "Input")
            { SeparateAudio = audio.Code == 0 && audio.Text.Trim() == "quad" };
        foreach (var segment in item.Track.Segments.Where(s => ranges.Any(r => s.Start < r.End && s.End > r.Start)))
        {
            string path = Path.Combine(pipeline.Folder, Path.GetFileName(segment.Path));
            await using var input = File.OpenRead(segment.Path);
            if (input.Length != segment.Bytes) throw new IOException("A recovery segment changed.");
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await input.CopyToAsync(output);
            pipeline.Segments.Add(segment with { Path = path });
        }
        return await MediaExport.Export(exe, profile, pipeline, ranges, "Recovered");
    }
    static async Task<string> PublishRecovery(string exe, string preview, string destination)
    {
        string partial = Files.ReservePartial(destination);
        try
        {
            await using (var input = File.OpenRead(preview))
            await using (var output = new FileStream(partial, FileMode.Open, FileAccess.Write))
                await input.CopyToAsync(output);
            await Backend.Verify(exe, partial);
            return Files.PublishVideo(partial, "Recovered");
        }
        finally { if (File.Exists(partial)) File.Delete(partial); }
    }
    void RecoveryClick(object sender, RoutedEventArgs e) => ShowRecovery();
    void ShowRecovery()
    {
        var dialog = CaptureDialog("Recovery Center", out var body);
        dialog.Width = Math.Min(SystemParameters.WorkArea.Width - 32, 710);
        dialog.Height = Math.Min(SystemParameters.WorkArea.Height - 32, 850);
        Detail(body, "Unfinished sessions", true);
        var status = Detail(body, "Scanning for available segments…");
        var picker = new ComboBox { DisplayMemberPath = "Title", Margin = new Thickness(0,8,0,0) };
        body.Children.Add(picker);
        var info = Detail(body, "");
        var raw = new CheckBox { Content = "Use raw footage including possible pauses and earlier activity", Margin = new Thickness(0,8,0,8) };
        body.Children.Add(raw);
        var intervals = Detail(body, "");
        var times = new WrapPanel();
        body.Children.Add(times);
        TextBox TimeBox(string name)
        {
            times.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) });
            var field = new TextBox { Width = 138, Margin = new Thickness(0,0,16,0), ToolTip = "Hours:minutes:seconds or seconds" };
            times.Children.Add(field); return field;
        }
        var from = TimeBox("From"); var to = TimeBox("To");
        var player = new MediaElement { LoadedBehavior = MediaState.Manual, Height = 182, Visibility = Visibility.Collapsed, Stretch = Stretch.Uniform, IsMuted = true };
        body.Children.Add(player);
        var result = Detail(body, "");
        var buttons = new WrapPanel(); body.Children.Add(buttons);
        var preview = ActionButton("Preview", () => { });
        var play = ActionButton("Play / pause", () => { });
        var sound = ActionButton("Unmute", () => { });
        var save = ActionButton("Save recovered copy", () => { });
        var cleanup = ActionButton("Clean up originals", () => { });
        foreach (var button in new[] { preview, play, sound, save, cleanup }) buttons.Children.Add(button);
        var footer = new WrapPanel { Margin = new Thickness(0,12,0,0) }; body.Children.Add(footer);
        footer.Children.Add(ActionButton("Raw folder", () => OpenCheckFolder((picker.SelectedItem as RecoveryChoice)?.Track.Folder ?? RecoveryRoot)));
        footer.Children.Add(ActionButton("Close", dialog.Close));
        RecoveryChoice? item = null;
        string? scratch = null, verified = null, saved = null;
        CaptureFile[] originals = [];
        CaptureFile? published = null;
        bool busy = false, playing = false;
        TimeRange[] allowed = [];
        void DiscardPreview()
        {
            player.Close(); player.Source = null; player.Visibility = Visibility.Collapsed;
            verified = null; saved = null; published = null; originals = []; result.Text = "";
            player.IsMuted = true; sound.Content = "Unmute";
            play.Visibility = sound.Visibility = cleanup.Visibility = Visibility.Collapsed;
            save.IsEnabled = false;
            if (scratch == null) return;
            string dir = scratch; scratch = null;
            _ = Task.Run(() =>
            {
                try { if (Directory.Exists(dir) && RecoveryCatalog.Regular(dir)) Directory.Delete(dir, true); }
                catch (Exception e) { DiagnosticLog.Warning("recovery-preview", "Could not clear temporary recovery preview", e); }
            });
        }
        void Configure()
        {
            DiscardPreview();
            bool loose = item?.Loose != null;
            times.Visibility = loose ? Visibility.Collapsed : Visibility.Visible;
            allowed = item == null || loose ? [] : raw.IsChecked == true ? item.Track.Coverage : item.Track.Recorded;
            from.Text = allowed.Length > 0 ? RecoveryCatalog.Clock(allowed[0].Start) : "";
            to.Text = allowed.Length > 0 ? RecoveryCatalog.Clock(allowed[^1].End) : "";
            preview.IsEnabled = allowed.Length > 0 || loose && raw.IsChecked == true;
            intervals.Text = loose ? "Unindexed part. Enable raw footage to preview this part separately." :
                allowed.Length == 0 ? "Enable raw footage to inspect the remaining material." :
                "Included intervals   ·   " + string.Join("   /   ", allowed.Take(6).Select(r => $"{RecoveryCatalog.Clock(r.Start)} – {RecoveryCatalog.Clock(r.End)}")) +
                (allowed.Length > 6 ? $"   + {allowed.Length-6} more" : "");
            intervals.ToolTip = string.Join("\n", allowed.Select(r => $"{RecoveryCatalog.Clock(r.Start)} – {RecoveryCatalog.Clock(r.End)}"));
        }
        from.TextChanged += (_,_) => DiscardPreview(); to.TextChanged += (_,_) => DiscardPreview();
        raw.Click += (_,_) => Configure();
        picker.SelectionChanged += (_,_) =>
        {
            item = picker.SelectedItem as RecoveryChoice; raw.IsChecked = false;
            if (item != null)
            {
                var t = item.Track;
                info.Text = item.Loose != null ? "No valid timeline for this file. Check the whole preview for private footage." :
                    t.Note + $"  ·  {t.Gaps} gaps" + (t.Gaps > 0 ? " skipped" : "");
                info.ToolTip = t.Folder; picker.ToolTip = item.Title;
            }
            Configure();
        };
        async Task Work(Func<Task> action)
        {
            await Act(async () =>
            {
                busy = true; picker.IsEnabled = raw.IsEnabled = times.IsEnabled = buttons.IsEnabled = false;
                try { await action(); }
                catch (Exception ex) { result.Text = ex.Message; }
                finally { busy = false; picker.IsEnabled = raw.IsEnabled = times.IsEnabled = buttons.IsEnabled = true; }
            });
        }
        preview.Click += async (_,_) => await Work(async () =>
        {
            DiscardPreview();
            if (item == null || ActiveSession(item.Track.Session)) return;
            TimeRange[] ranges = [];
            if (item.Loose == null)
            {
                if (!RecoveryCatalog.TryTime(from.Text, out double a) || !RecoveryCatalog.TryTime(to.Text, out double b) || b <= a ||
                    (ranges = RecoveryCatalog.Intersect([new(a,b)], allowed)).Length == 0) throw new IOException("Choose a time range that includes available footage.");
            }
            else if (raw.IsChecked != true) return;
            scratch = Path.Combine(data, "RecoveryPreview", Guid.NewGuid().ToString("N"));
            result.Text = "Preparing and checking a local copy. Long recordings can take several minutes…";
            originals = item.Loose != null ? [DescribeVideo(item.Loose)] : item.Track.Segments.Select(s => DescribeVideo(s.Path)).ToArray();
            verified = await RenderRecovery(Backend.Resolve(settings.FfmpegPath), CloneSettings(), item, ranges, scratch);
            player.Visibility = play.Visibility = sound.Visibility = Visibility.Visible;
            player.Source = new Uri(verified); player.Play(); playing = true;
            save.IsEnabled = true;
            result.Text = "Review for private content before sharing. Originals stay in Recovery.";
        });
        player.MediaFailed += (_,_) => result.Text = "Windows could not play this preview. The verified copy can still be saved.";
        player.MediaEnded += (_,_) => { playing = false; player.Position = TimeSpan.Zero; player.Pause(); };
        play.Click += (_,_) => { if (playing) player.Pause(); else player.Play(); playing = !playing; };
        sound.Click += (_,_) => { player.IsMuted = !player.IsMuted; sound.Content = player.IsMuted ? "Unmute" : "Mute"; };
        save.Click += async (_,_) => await Work(async () =>
        {
            if (verified == null || item == null) return;
            result.Text = "Saving verified copy…";
            saved = await PublishRecovery(Backend.Resolve(settings.FfmpegPath), verified, settings.OutputDirectory);
            published = DescribeVideo(saved);
            RememberSave(++saveSequence, "Recovered", [saved], [item.Track.Label]);
            result.Text = "Saved to " + saved;
            save.IsEnabled = false; cleanup.Visibility = Visibility.Visible;
            await RefreshLibrary();
        });
        cleanup.Click += async (_,_) => await Work(async () =>
        {
            if (item == null || saved == null || ActiveSession(item.Track.Session)) return;
            var files = originals;
            if (!QuietDialog.Confirm(dialog, "Move originals to the Recycle Bin?", $"All {files.Length} source parts for this entry will be removed, including any footage outside your saved interval. Other entries will remain. Check your saved copy first.", "Move originals")) return;
            if (published == null || !Unchanged(published) || !files.All(Unchanged))
                throw new IOException("A file changed. Reopen Recovery Center and check the saved copy before cleaning up.");
            await Backend.Verify(Backend.Resolve(settings.FfmpegPath), saved);
            CheckRecoveryInput(item);
            foreach (var file in files)
            {
                if (!Unchanged(file) || !Unchanged(published)) throw new IOException("A file changed. Cleanup stopped.");
                var error = await DeleteCapture(file.Path);
                if (error != null) throw new IOException(error);
            }
            busy = false; dialog.Close();
        });
        dialog.Closing += (_,e) => { if (busy && !quitting) { e.Cancel = true; result.Text = "Please wait for this operation to finish."; } };
        dialog.Closed += (_,_) => DiscardPreview();
        dialog.Loaded += async (_,_) =>
        {
            try
            {
                var excluded = saves.Select(s => s.Engine.SessionRoot).Append(engine.SessionRoot).Append(videoEngine?.SessionRoot).ToHashSet();
                var skipped = new List<string>();
                var rows = (await Task.Run(() => Tracks(RecoveryRoot, excluded, skipped))).Where(r => !ActiveSession(r.Track.Session)).ToArray();
                if (!dialog.IsVisible) return;
                status.Text = (rows.Length == 0 ? "No unfinished captures found." : $"{rows.Length} {(rows.Length == 1 ? "entry" : "entries")}   ·   Active sessions excluded. Select a time range to preview.") +
                    (skipped.Count > 0 ? $"   ·   {skipped.Count} unreadable" : "");
                picker.ItemsSource = rows;
                if (rows.Length > 0) picker.SelectedIndex = 0;
                else foreach (FrameworkElement element in new FrameworkElement[] { picker, info, raw, intervals, times, buttons }) element.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        DiscardPreview(); preview.IsEnabled = false;
        dialog.ShowDialog();
    }
}
