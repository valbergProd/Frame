using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Frame.App;

public partial class MainWindow
{
    // Off-screen UI and an isolated, moving source window. Never point a capture at the desktop.
    async Task<bool> RunFeedbackHarness()
    {
        int index = Array.IndexOf(args, "--feedback-test");
        if (index < 0 || !args.Contains("--data")) return false;
        string report = args[index + 1];
        var results = new List<object>();
        void Check(string name, bool passed, object? detail = null) => results.Add(new { name, passed, detail });
        var (window, motion) = TestSourceWindow("FRAME sample", 480, 300);
        try
        {
            if (settings.Microphone || settings.DesktopAudio || !ready || !Path.GetFullPath(settings.OutputDirectory).StartsWith(Path.GetFullPath(data) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use isolated output with audio off and a ready engine.");
            window.Show(); motion.Start(); await Task.Delay(500);
            testSource = [TestTarget(window, "check")];
            settings.Fps = 30; settings.BitrateMbps = 6;
            ShowPage(HomePage, "Capture", "");
            var tone = new SyntheticAudioSource(); tone.Beep(7);
            double level = 0;
            await MeasureSignal(tone, (value, _) => level = value, CancellationToken.None);
            Check("Meter detects synthetic signal and releases endpoint", tone.Disposed && level > .01, level);
            var silent = new SyntheticAudioSource();
            await MeasureSignal(silent, (value, _) => level = value, CancellationToken.None);
            Check("Silence is not reported as signal", silent.Disposed && level == 0);
            string? sample = null;
            var inspect = Dispatcher.InvokeAsync(async () =>
            {
                var dialog = checkDialog!;
                try
                {
                    await Task.Delay(500);
                    SaveElement((FrameworkElement)dialog.Content, Path.Combine(data, "check.png"));
                    var buttons = Descendants<Button>(dialog).ToArray();
                    Check("Audio disabled leaves levels off", !buttons.Any(b => Equals(b.Content, "Check levels") && b.IsEnabled));
                    var start = buttons.Single(b => Equals(b.Content, "Record 5 seconds"));
                    if (!start.IsEnabled) throw new InvalidOperationException("Test recording unavailable");
                    start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for (int i = 0; i < 300 && checkCancellation != null; i++) await Task.Delay(100);
                    sample = Directory.EnumerateFiles(Path.Combine(data, "Samples"), "*.mp4", SearchOption.AllDirectories).Single();
                    var media = await ShareExportJob.Probe(Backend.Resolve(settings.FfmpegPath), sample);
                    Check("Real sample from test window, audio off", Math.Abs(media.Duration - 5) < .25 && !media.HasAudio, media.Duration);
                    var play = Descendants<Button>(dialog).Single(b => b.Content?.ToString()?.StartsWith("Play · ") == true);
                    var player = Descendants<MediaElement>(dialog).Single();
                    var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    player.MediaOpened += (_, _) => opened.TrySetResult(true);
                    player.MediaFailed += (_, _) => opened.TrySetResult(false);
                    play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.WhenAny(opened.Task, Task.Delay(7000));
                    Check("Windows opened the isolated sample for playback", player.Source.LocalPath == sample && opened.Task.IsCompletedSuccessfully && opened.Task.Result && player.HasVideo);
                }
                finally { dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
            HealthClick(this, new RoutedEventArgs()); await inspect;
            Check("Closing removes sample and leaves capture engines idle", sample != null && !File.Exists(sample) && !engine.Busy && !dragRecording && actions.CurrentCount == 1);
            settings.ReplaySeconds = 300;
            await Act(ToggleShadow); await Task.Delay(4000);
            await RequestSaveReplay();
            string saved = latestFile ?? throw new IOException("No replay file");
            Check("Replay receipt and actions", File.Exists(saved) && SaveTrimButton.IsVisible && SaveFolderButton.IsVisible && RecentButton.IsEnabled);
            foreach (var m in VisualModes.All)
            {
                ApplyMode(m, persist: false);
                foreach (bool small in new[] { true, false })
                {
                    Width = small ? MinWidth : 1280; Height = small ? MinHeight : 800;
                    await Task.Delay(250); UpdateState(); UpdateLayout();
                    string label = CaptureSnapshot().SaveTitle;
                    var save = Descendants<Button>(CaptureHost).FirstOrDefault(b => AutomationProperties.GetName(b) == label);
                    Check($"{m} at {Width}: visible coverage and accessible actions", label.StartsWith("Save ") &&
                        ReplayInfo.Text.Contains("5:00 target") && save is { IsVisible: true, Focusable: true } &&
                        HealthButton.IsVisible && RecentButton.IsVisible && SaveFolderButton.IsVisible &&
                        HealthButton.ActualWidth > 100 && SaveTrimButton.ActualWidth > 20, label);
                    var panelTop = SavePanel.TranslatePoint(new Point(), this).Y;
                    var controls = Descendants<CheckBox>(CaptureHost).Where(b => b.IsVisible).ToArray();
                    double bottom = controls.Select(b => b.TranslatePoint(new Point(0, b.ActualHeight), this).Y).DefaultIfEmpty(0).Max();
                    Check($"{m} at {Width}: save row below audio controls", controls.Length >= 2 && panelTop >= bottom && SavePanel.ActualHeight <= 32 &&
                        SaveFolderButton.TranslatePoint(new Point(SaveFolderButton.ActualWidth, 0), this).X <= ActualWidth, new { panelTop, bottom });
                    SaveRender(Path.Combine(data, $"{m}-{Width}.png"));
                }
            }
            engine.SetReplaySeconds(20);
            engine.ReleaseExtraHistory();
            Check("Explicit release uses the current replay length", engine.RetainedSeconds == 20);
            await Act(ToggleShadow);
            RememberSave(++saveSequence, "Replay", [saved], ["Display 1", "Display 2"], new IOException("No disk space"));
            var recentTest = Dispatcher.InvokeAsync(() =>
            {
                var receipt = OwnedWindows.Cast<Window>().Single(w => w.Title.Contains("Recent captures"));
                try
                {
                    receipt.UpdateLayout();
                    var labels = Descendants<TextBlock>(receipt).Select(t => t.Text).ToArray();
                    Check("Partial results name saved and failed displays", labels.Any(t => t.Contains("Display 1 · Saved")) && labels.Any(t => t.Contains("Display 2 · Failed")));
                    SaveElement((FrameworkElement)receipt.Content, Path.Combine(data, "recent.png"));
                }
                finally { receipt.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            RecentClick(this, new RoutedEventArgs()); await recentTest;
            RememberSave(++saveSequence, "Screenshot", [Path.Combine(data, "check.png")], ["Test"]);
            Check("Screenshot has no trim action", SaveTrimButton.Visibility == Visibility.Collapsed && Equals(SaveOpenButton.Content, "Open"));
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally
        {
            motion.Stop(); window.Close();
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(results));
        }
        await Quit(); return true;
    }
}
