using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Frame.App;

public partial class MainWindow
{
    Window? checkDialog;
    CancellationTokenSource? checkCancellation;

    // Open endpoints only after the user explicitly asks. Do not mix these meters into any recording.
    static async Task MeasureSignal(IAudioSource source, Action<double, string> show, CancellationToken cancel, bool mono = false)
    {
        await using (source)
        {
            await source.Start().WaitAsync(cancel);
            var samples = new float[9600];
            double peak = 0, left = 0, right = 0;
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(100, cancel);
                if (source.Failure != null) throw source.Failure;
                Array.Clear(samples);
                source.Mix(samples);
                if (mono) AudioChannels.Center(samples);
                for (int j = 0; j < samples.Length; j += 2)
                {
                    left = Math.Max(left, Math.Abs(samples[j]));
                    right = Math.Max(right, Math.Abs(samples[j+1]));
                }
                double current = 0;
                foreach (var sample in samples) current = Math.Max(current, Math.Abs(sample));
                peak = Math.Max(current, peak);
                show(current, current < .001 ? "Listening…" : $"{20 * Math.Log10(current):0} dBFS");
            }
            if (!mono && Math.Max(left,right) >= .001 && Math.Min(left,right) < .0001)
            {
                show(peak, $"{(left > right ? "Left" : "Right")} channel only · try Mono in Settings > Recording");
                return;
            }
            show(peak, peak < .001 ? "No signal · check volume or device" : $"Signal detected · peak {20 * Math.Log10(peak):0} dBFS");
        }
    }

    async Task<IReadOnlyList<string>> CheckSample(string folder, CaptureTarget[] targets, CancellationToken cancel, Action<string> progress)
    {
        var profile = CloneSettings();
        profile.OutputDirectory = Path.Combine(folder, "Playback");
        await using var recorder = new CaptureCoordinator(Path.Combine(folder, "Segments"));
        await recorder.StartRecording(profile, ChooseEncoder(), targets);
        try
        {
            // The recorder may already have delivered its first second while StartRecording was awaiting frames.
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (recorder.RecordedSeconds < 5)
            {
                if (timeout.Elapsed.TotalSeconds > 15) throw new TimeoutException("The source did not produce five seconds of video.");
                double remaining = Math.Max(0, 5 - recorder.RecordedSeconds);
                progress($"Recording selected sources · {Math.Ceiling(remaining)} s left");
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(remaining, 1)), cancel);
                await recorder.Tick();
                if (!recorder.Busy) throw new IOException(recorder.LastFault?.Explanation ?? "Recording stopped.");
            }
            progress("Checking the sample…");
            var result = await recorder.StopRecording(Math.Max(0, recorder.RecordedSeconds - 5));
            cancel.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            if (recorder.State == RecordingState.Recording) await recorder.StopRecording();
        }
    }

    void HealthClick(object sender, RoutedEventArgs e)
    {
        if (quitRequested || quitting) return;
        if (checkDialog != null) { checkDialog.Activate(); return; }
        var dialog = CaptureDialog("Recording check", out var body);
        checkDialog = dialog;
        diskDue = 0; UpdateStorageHint();
        var targets = testSource.Length > 0 ? testSource : displays.Where(d => selected.Contains(d.Id)).ToArray();
        Detail(body, "Capture source", true);
        Detail(body, targets.Length == 0 ? "Select a display on the Capture page." :
            string.Join("\n", targets.Select(d => $"{d.Name}  ·  {d.Bounds.Width} × {d.Bounds.Height}")));
        Detail(body, ready ? $"Engine ready  ·  {ChooseEncoder().Name}  ·  {settings.Fps} FPS  ·  {settings.BitrateMbps} Mbps" :
            "Engine unavailable. Check FFmpeg in Settings.");
        Detail(body, "Storage", true);
        var storage = Detail(body, disk?.Details ?? "Storage unavailable. Check that the destination drive is connected.");
        var folders = new WrapPanel();
        folders.Children.Add(ActionButton("Capture folder", () => OpenCheckFolder(settings.OutputDirectory)));
        folders.Children.Add(ActionButton("Recovery Center", () => { dialog.Close(); ShowRecovery(); }));
        if (engine.Replay && engine.RetainedSeconds > settings.ReplaySeconds)
        {
            var release = ActionButton("Release extra history", () => { });
            release.Click += (_, _) =>
            {
                if (!QuietDialog.Confirm(dialog, "Release extra history?", "Drop replay history older than the selected length? Active manual recordings and saved files are preserved.", "Release")) return;
                engine.ReleaseExtraHistory();
                release.IsEnabled = false;
                diskDue = 0; UpdateStorageHint();
                storage.Text = disk?.Details + "\nExtra history will be released as soon as it is no longer needed.";
            };
            folders.Children.Add(release);
        }
        body.Children.Add(folders);
        Detail(body, "Audio", true);
        var meters = new List<(bool Desktop, TextBlock Label, ProgressBar Bar)>();
        void Meter(string name, bool desktop, bool enabled)
        {
            var label = Detail(body, name + (enabled ? " · Ready to test" : " · Off"));
            if (!enabled) return;
            var bar = new ProgressBar { Height = 5, Maximum = 1, Margin = new Thickness(0, 4, 0, 4) };
            bar.SetResourceReference(Control.ForegroundProperty, "Accent");
            bar.SetResourceReference(Control.BackgroundProperty, "Line");
            AutomationProperties.SetName(bar, name + " level");
            body.Children.Add(bar);
            meters.Add((desktop, label, bar));
        }
        string ChannelLabel(bool desktop) => (desktop ? settings.DesktopMono : settings.MicrophoneMono) ? "Mono" : "Stereo";
        Meter("Desktop audio · " + ChannelLabel(true), true, settings.DesktopAudio);
        Meter("Microphone · " + ChannelLabel(false), false, settings.Microphone);
        bool running = false, closing = false;
        string? temp = null;
        var controls = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var levels = new Button { Content = "Check levels", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Listen for signal on enabled inputs for five seconds" };
        var record = new Button { Content = "Record 5 seconds", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Record the selected displays with enabled audio for local playback" };
        var close = ActionButton("Close", dialog.Close);
        record.SetResourceReference(BorderBrushProperty, "Accent");
        controls.Children.Add(levels); controls.Children.Add(record); controls.Children.Add(close);
        body.Children.Add(controls);
        var info = Detail(body, (meters.Count > 0 ? "Check levels listens for 5 seconds. " : "") +
            "The sample records selected displays and enabled audio locally. Close to remove it.");
        AutomationProperties.SetLiveSetting(info, AutomationLiveSetting.Polite);
        var choices = new WrapPanel();
        body.Children.Add(choices);
        var preview = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
            Height = 175, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(preview, "Recording sample playback");
        preview.MediaFailed += (_, _) => info.Text = "Playback failed. Check your Windows video codecs.";
        preview.MediaEnded += (_, _) => { preview.Stop(); info.Text = "Playback finished. Choose a display to replay."; };
        body.Children.Add(preview);
        void Enable()
        {
            bool idle = !running && !engine.Busy && !dragRecording && !AdvancedFinalizing && actions.CurrentCount > 0;
            levels.Visibility = meters.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            levels.IsEnabled = idle && meters.Count > 0;
            record.IsEnabled = idle && ready && targets.Length > 0 && disk is { Seconds: > 5 } && temp == null;
            close.Content = running ? "Cancel" : "Close";
            if (!running && !idle) info.Text = "Stop active recordings and let saves finish before starting a test.";
        }
        void Cleanup()
        {
            preview.Close();
            if (temp == null) return;
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Notify("Sample files remain in " + temp);
                DiagnosticLog.Warning("recording-check", "Sample cleanup failed", ex);
            }
        }
        async Task Test(bool video)
        {
            if (running || quitRequested || engine.Busy || dragRecording || AdvancedFinalizing || !await actions.WaitAsync(0)) return;
            using var token = new CancellationTokenSource();
            checkCancellation = token;
            running = true;
            Enable();
            try
            {
                if (!video)
                {
                    info.Text = "Play sound or speak into your microphone now.";
                    await Task.WhenAll(meters.Select(async meter =>
                    {
                        string name = (meter.Desktop ? "Desktop audio · " : "Microphone · ") + ChannelLabel(meter.Desktop);
                        try
                        {
                            IAudioSource input = new WasapiSource(meter.Desktop, meter.Desktop ? settings.OutputDevice : settings.InputDevice);
                            await MeasureSignal(input, (value, text) =>
                            {
                                meter.Label.Text = name + " · " + text;
                                meter.Bar.Value = Math.Clamp(Math.Sqrt(value), 0, 1);
                            }, token.Token, meter.Desktop ? settings.DesktopMono : settings.MicrophoneMono);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            meter.Label.Text = name + " · Unavailable. Check device permissions in Windows.";
                            DiagnosticLog.Warning("recording-check", name, ex);
                        }
                    }));
                    info.Text = "Level check finished. No audio was saved.";
                    return;
                }
                if (!targets.SequenceEqual(Targets())) throw new InvalidOperationException("Displays changed. Reopen Recording check to confirm the selection.");
                temp = Path.Combine(data, "Samples", Guid.NewGuid().ToString("N"));
                info.Text = "Starting a local sample…";
                var files = await CheckSample(temp, targets, token.Token, text => info.Text = text);
                var groups = CapturePlan.Groups(targets, settings.Combined);
                preview.Visibility = Visibility.Visible;
                for (int i = 0; i < files.Count; i++)
                {
                    string path = files[i], label = string.Join(" + ", groups[i].Select(d => d.Name));
                    choices.Children.Add(ActionButton("Play · " + label, () =>
                    {
                        preview.Stop(); preview.Source = new Uri(path); preview.Play();
                        preview.BringIntoView();
                    }));
                }
                choices.Children.Add(ActionButton("Stop", preview.Stop));
                info.Text = "Sample ready. Play it to check picture and sound.";
                choices.BringIntoView();
            }
            catch (OperationCanceledException) { info.Text = "Check cancelled."; }
            catch (Exception ex) { info.Text = ex.Message + " " + CaptureFeedback.Advice(ex.Message); DiagnosticLog.Error("recording-check", "Test failed", ex); }
            finally
            {
                actions.Release(); running = false; checkCancellation = null;
                Enable();
                if (closing && dialog.IsVisible) dialog.Close();
            }
        }
        record.Click += async (_, _) => await Test(true);
        levels.Click += async (_, _) => await Test(false);
        dialog.Closing += (_, args) =>
        {
            if (running) { args.Cancel = true; closing = true; checkCancellation?.Cancel(); info.Text = "Stopping the check…"; }
        };
        dialog.Closed += (_, _) => { checkDialog = null; Cleanup(); };
        Enable();
        dialog.ContentRendered += (_, _) => { if (levels.IsEnabled) levels.Focus(); else if (record.IsEnabled) record.Focus(); else close.Focus(); };
        dialog.ShowDialog();
    }

    void OpenCheckFolder(string folder)
    {
        try { OpenFolder(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Notify("Folder unavailable. " + ex.Message); }
    }
}
