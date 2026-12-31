using System.Windows.Threading;
using D = System.Drawing;
using F = System.Windows.Forms;

namespace Frame.App;

// Advanced capture video (phase 3): "Drag and capture video". The flow is ported from FRAME Advanced Capture 0.2.1 (DragActions.cs DragVideoAsync/StopDragVideo/
// StartRecordingAsync): the user drags a rectangle (green), recording of that area starts on release, the frame turns red and a small "REC · Stop" chip sits beside it
// (both are left out of the recording), the same button / shortcut / chip stops it. FRAME-side design: the recording runs on its OWN
// CaptureCoordinator instance, so it can run while Shadow Recording or manual recording run and never shares a pipeline, state machine or gate with them; it has its own
// video settings (Settings.Advanced*; only the FFmpeg engine is shared) and its own folder (Settings.QuickVideosDirectory). Never two writers on one engine.
public partial class MainWindow
{
    CaptureCoordinator? videoEngine;
    DispatcherTimer? videoTimer;
    RegionFrame? dragFrame;
    RecordingChip? dragChip;
    RecordingInputHook? dragInput;   // a click inside the red frame saves, Esc cancels (low-level hooks, only while recording)
    bool dragRecording;
    System.Windows.Controls.TextBlock? dragVideoTitle; // the page's button text (Stop recording while recording)
    internal bool AdvancedRecording => dragRecording;
    internal CaptureCoordinator AdvancedEngine => videoEngine ??= CreateVideoEngine();

    CaptureCoordinator CreateVideoEngine()
    {
        var created = new CaptureCoordinator(Path.Combine(data, "Recovery")) { FastFinish = true };   // finished recordings are saved by stream copy (see CaptureCoordinator.FastFinish)
        created.FaultRaised += f => Dispatcher.InvokeAsync(() => { if (created == videoEngine) OnVideoFault(f); else DiagnosticLog.Warning("advanced-video", "A recording that was being saved reported a fault: " + f.Explanation); });
        created.Notice += s => Dispatcher.InvokeAsync(() => { if (created == videoEngine) Notify(s); });
        created.SaveProgress += (f, s) => Dispatcher.InvokeAsync(() => ReportSaveProgress(created, f, s));
        return created;
    }

    // Only the newest pending job drives the panel. Results are ordered by request, not completion.
    sealed class VideoSave(CaptureCoordinator engine, long id)
    {
        public CaptureCoordinator Engine { get; } = engine;
        public long Id { get; } = id;
        public double Progress;
        public string Text = "Saving the recording";
    }
    readonly List<VideoSave> saves = [];
    readonly List<Task> finalizing = [];
    long lastResult;
    VideoSave? visibleSave;
    // Progress bar for saving. The engine reports the stage it is in; between reports the bar creeps slowly toward the next
    // stage so it never looks stuck. Shown in the status row of the window while any recording is being saved.
    double saveShown, saveReported, saveCeiling; string saveText = ""; DispatcherTimer? saveTimer;
    internal double SaveProgressValue => saveShown;
    void ReportSaveProgress(CaptureCoordinator engine, double fraction, string text)
    {
        var job = saves.Find(j => j.Engine == engine);
        if (job == null) return;
        job.Progress = Math.Max(job.Progress, fraction);
        job.Text = text;
        if (job == visibleSave) RefreshSaveProgress();
    }
    void RefreshSaveProgress()
    {
        var job = saves.LastOrDefault();
        if (visibleSave != job) saveShown = 0;
        visibleSave = job;
        savedHide?.Stop();
        if (job == null)
        {
            saveTimer?.Stop(); saveTimer = null; saveReported = 0;
            if (latestFile != null) ShowSavedVideo(latestFile);
            else HideSavePanel();
            return;
        }
        saveReported = job.Progress;
        saveCeiling = Math.Min(.97, saveReported + (saveReported < .1 ? .08 : .22));
        saveText = job.Text + (saves.Count > 1 ? $" ({saves.Count} pending)" : "");
        saveShown = Math.Max(saveShown, saveReported);
        ShowSaveProgress();
    }
    void ShowSaveProgress()
    {
        SavePanel.Visibility = System.Windows.Visibility.Visible; SaveProgressBar.Visibility = System.Windows.Visibility.Visible; SaveTrimButton.Visibility = SaveFolderButton.Visibility = SaveOpenButton.Visibility = SaveCloseButton.Visibility = System.Windows.Visibility.Collapsed;
        SaveProgressText.ToolTip = saveText;
        SaveProgressBar.Value = saveShown * 100; SaveProgressText.Text = $"{saveText} · {Math.Round(saveShown * 100)} %";
        saveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        saveTimer.Tick -= SaveProgressTick; saveTimer.Tick += SaveProgressTick; saveTimer.Start();
    }
    void SaveProgressTick(object? sender, EventArgs e)
    {
        saveShown += (saveCeiling - saveShown) * .035; if (saveShown < saveReported) saveShown = saveReported;
        SaveProgressBar.Value = saveShown * 100; SaveProgressText.Text = $"{saveText} · {Math.Round(saveShown * 100)} %";
    }
    // After a recording was saved, the same row offers to open the video. It stays until it is closed, until the next recording is being saved, or 45 seconds.
    string? savedVideoPath; DispatcherTimer? savedHide;
    internal string? SavedVideoPath => savedVideoPath;
    void ShowSavedVideo(string path)
    {
        bool video = path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        SaveTrimButton.Visibility = video ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        SaveFolderButton.Visibility = System.Windows.Visibility.Visible;
        SaveOpenButton.Content = video ? "Play" : "Open";
        SaveOpenButton.ToolTip = video ? "Play this recording" : "Open this screenshot";
        System.Windows.Automation.AutomationProperties.SetName(SaveOpenButton, (string)SaveOpenButton.ToolTip);
        SaveProgressText.ToolTip = path;
        savedVideoPath = path; saveTimer?.Stop(); saveTimer = null;
        SavePanel.Visibility = System.Windows.Visibility.Visible; SaveProgressBar.Visibility = System.Windows.Visibility.Collapsed;
        SaveProgressText.Text = recent.FirstOrDefault()?.Title ?? "Saved"; SaveOpenButton.Visibility = SaveCloseButton.Visibility = System.Windows.Visibility.Visible;
        savedHide ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) }; savedHide.Tick -= SavedHideTick; savedHide.Tick += SavedHideTick; savedHide.Stop(); savedHide.Start();
    }
    void SavedHideTick(object? sender, EventArgs e) { savedHide?.Stop(); HideSavePanel(); }
    void HideSavePanel() { if (saves.Count != 0) return; savedHide?.Stop(); savedVideoPath = null; SavePanel.Visibility = System.Windows.Visibility.Collapsed; }
    void SaveCloseClick(object sender, System.Windows.RoutedEventArgs e) => HideSavePanel();
    void SaveOpenClick(object sender, System.Windows.RoutedEventArgs e)
    {
        CaptureAction(savedVideoPath, "Open");
    }

    /// <summary>True while a retired engine is still saving a recording (diagnostics).</summary>
    internal bool AdvancedFinalizing => saves.Count != 0;
    internal async Task AdvancedFinalized()
    {
        while (finalizing.Count > 0)
        {
            var batch = finalizing.ToArray();
            try { await Task.WhenAll(batch); }
            finally { finalizing.RemoveAll(t => t.IsCompleted); }
        }
    }

    async Task SaveAndRelease(VideoSave job, bool cancelled)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await using var engine = job.Engine;
            if (cancelled)
            {
                await engine.DiscardAdvanced();
                if (job.Id > lastResult) { lastResult = job.Id; LastAdvancedVideo = null; }
                Notify("Recording cancelled and discarded.");
                return;
            }
            var files = await engine.StopRecording();
            if (files.Count == 0) throw new IOException("No recording was saved.");
            string file = files[0];
            if (job.Id > lastResult) { lastResult = job.Id; LastAdvancedVideo = file; }
            DiagnosticLog.Write("advanced-video", $"Recording saved in {watch.Elapsed.TotalSeconds:0.0} s");
            RememberSave(job.Id, "Area video", files, job.Engine.SourceNames);
            if (settings.ShowSaveNotifications) SaveOverlay.Present("Recording saved", "Advanced capture · " + Path.GetFileName(file), true);
            _ = WarnIfBlackRecording(file);
        }
        catch (Exception e)
        {
            if (job.Id > lastResult) { lastResult = job.Id; LastAdvancedVideo = null; }
            string message = cancelled ? "Discard failed. Check Recovery files. " : "Recording could not be finalized. ";
            DiagnosticLog.Error("advanced-video", message, e);
            QuickNote(message + e.Message, false);
            if (quitRequested) throw;
        }
        finally { saves.Remove(job); RefreshSaveProgress(); }
    }
    Encoder ChooseAdvancedEncoder() => encoders.FirstOrDefault(e => e.Id == settings.AdvancedEncoder) ?? encoders.FirstOrDefault(e => e.Id.StartsWith("h264") && e.Hardware) ?? encoders.FirstOrDefault() ?? new("libx264", "CPU · H.264", false, false);

    // Starts a dragged-area recording, or stops the running one (the same button, shortcut and Stop chip toggle). Runs inside the Quick capture gate.
    async Task DragVideoAsync()
    {
        if (dragRecording) { await StopDragVideo(); return; }
        if (!ready) throw new InvalidOperationException("The capture engine is not ready. Choose a compatible FFmpeg engine in Settings.");
        if (AdvancedEngine.Busy) throw new InvalidOperationException("A previous Advanced capture recording is still being finalized. Try again in a moment.");
        var problem = AdvancedStorage.Probe(settings.QuickVideosDirectory);
        if (problem != null) throw new InvalidOperationException(problem);
        DiagnosticLog.Write("advanced-video", "drag video: choosing the area");
        var restore = await HideWindowForCapture();
        (Box Area, RegionFrame? Frame)? picked;
        try { picked = RegionPicker.Pick(keepFrame: true); }
        finally { restore(); }
        DiagnosticLog.Write("advanced-video", picked == null ? "drag video: cancelled" : "drag video: area chosen " + picked.Value.Area);
        if (picked is not { Frame: { } frame } chosen) return;
        if (quitRequested) { frame.Dispose(); return; }
        try
        {
            var monitors = Native.Displays();
            if (ScreenArea.Choose(monitors.Select(m => m.Bounds).ToArray(), chosen.Area) is not { } screen) throw new InvalidOperationException("The dragged area is smaller than 64 × 64 pixels or not on a screen.");
            var monitor = monitors[screen.Index];
            var target = new CaptureTarget("Dragged area", "Dragged area", monitor.Bounds, MonitorHandle: monitor.MonitorHandle, Crop: screen.Crop == monitor.Bounds ? null : screen.Crop);
            AdvancedEngine.ResetFault();
            bool withSound = await StartVideoRecording(target, settings.AdvancedRecordAudio);
            var shown = new D.Rectangle(screen.Crop.X, screen.Crop.Y, screen.Crop.Width, screen.Crop.Height); // what is recorded (the drag may reach over two screens)
            frame.SetArea(shown, RegionFrame.Red); // green while dragging, red while recording
            dragFrame = frame; dragRecording = true;
            dragChip = new RecordingChip(async () => await RunQuick(QuickCaptureHotkeys.DragVideo)); dragChip.PlaceNear(shown); dragChip.Show();
            // Ignore queued hook callbacks after this particular selection has stopped.
            void Finish(bool cancel) => Dispatcher.InvokeAsync(() =>
            {
                if (dragRecording && dragFrame == frame) _ = StopDragVideo(cancel);
            });
            dragInput = new RecordingInputHook(shown, () => Finish(false), () => Finish(true));
            UpdateAdvancedVideoUi();
            Notify($"Recording the dragged area ({screen.Crop.Width}×{screen.Crop.Height}){(withSound ? " with sound" : settings.AdvancedRecordAudio ? " without sound (the sound could not be started)" : "")}. Right-click inside the red frame or press Enter (or use Stop beside it, or the shortcut) to save it; Esc cancels.");
        }
        catch { frame.Dispose(); throw; }
    }

    // Starts a recording of the target with the sound you hear when audio is set. If it cannot start with sound (no playback device, a device that is busy) it is started
    // without sound instead of not at all. Returns whether the recording has sound.
    async Task<bool> StartVideoRecording(CaptureTarget target, bool audio)
    {
        try { await AdvancedEngine.StartRecording(settings.ForVideo(audio), ChooseAdvancedEncoder(), [target]); EnsureVideoTimer(); return audio; }
        catch (Exception) when (audio)
        {
            AdvancedEngine.ResetFault();
            await AdvancedEngine.StartRecording(settings.ForVideo(false), ChooseAdvancedEncoder(), [target]); EnsureVideoTimer();
            return false;
        }
    }

    void EnsureVideoTimer() { videoTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; videoTimer.Tick -= VideoTick; videoTimer.Tick += VideoTick; videoTimer.Start(); }
    async void VideoTick(object? sender, EventArgs e)
    {
        if (videoEngine is not { Busy: true } engineNow) { videoTimer?.Stop(); return; }
        try { await engineNow.Tick(); } catch (Exception error) { DiagnosticLog.Warning("advanced-video", "Tick failed", error); }
    }

    // Stops the dragged-area recording, removes the frame and the Stop chip, and reports where the video was saved.
    Task StopDragVideo(bool cancelled = false)
    {
        if (!dragRecording || videoEngine == null) return Task.CompletedTask;
        var job = new VideoSave(videoEngine, ++saveSequence);
        videoEngine = null;
        dragRecording = false; CloseDragFrame(); videoTimer?.Stop(); UpdateAdvancedVideoUi();
        if (cancelled) job.Text = "Discarding the recording";
        saves.Add(job); RefreshSaveProgress();
        Notify(cancelled ? "Cancelling the recording…" : "Saving the recording in the background…");
        finalizing.RemoveAll(t => t.IsCompletedSuccessfully);
        finalizing.Add(SaveAndRelease(job, cancelled));
        return Task.CompletedTask;
    }
    internal string? LastAdvancedVideo { get; private set; }

    /// <summary>
    /// After a recording was saved: when it is almost completely black, says why. Protected video (streaming services) is blanked by Windows and the browser for every recording
    /// program, so FRAME can only explain it; it does not work around the protection. Runs apart from the save, at low priority, on at most the first 30 seconds; never throws. Returns whether the file is black.
    /// </summary>
    internal async Task<bool> WarnIfBlackRecording(string file, bool warn = true)
    {
        try
        {
            if (!ready || !File.Exists(file)) return false;
            var result = await Backend.Run(Backend.Resolve(settings.FfmpegPath), BlackRecording.Arguments(file), 90, System.Diagnostics.ProcessPriorityClass.BelowNormal);
            var (black, frames, blackFrames) = BlackRecording.Evaluate(result.Text);
            DiagnosticLog.Write("advanced-video", $"black check of the saved recording: {frames} sampled frames, {blackFrames} black, black = {black}");
            if (black && warn)
            {
                Notify(BlackRecording.Explanation);
                SaveOverlay.Present("Recording is almost completely black", "Check the selected area and playback. Protected content may appear black.", false);
            }
            return black;
        }
        catch (Exception e) when (e is TimeoutException or IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { DiagnosticLog.Warning("advanced-video", "The black check could not run", e); return false; }
    }

    void CloseDragFrame() { dragInput?.Dispose(); dragInput = null; dragChip?.Dispose(); dragChip = null; dragFrame?.Dispose(); dragFrame = null; }

    // The Advanced capture engine failed while recording (FFmpeg ended, disk full, audio device lost): the frame and chip go away, the reason is shown; the
    // engine has already stopped its pipelines and kept the recovery segments (Settings › Storage › Recovery files). Shadow Recording is not affected.
    void OnVideoFault(RecordingFault fault)
    {
        bool wasRecording = dragRecording; dragRecording = false; CloseDragFrame(); videoTimer?.Stop(); UpdateAdvancedVideoUi();
        videoEngine?.ResetFault();
        DiagnosticLog.Warning("advanced-video", "Advanced capture recording stopped: " + fault.Explanation);
        if (wasRecording) QuickNote("The Advanced capture recording stopped: " + fault.Explanation + " Recovery files are in Settings › Storage.", false);
    }

    void UpdateAdvancedVideoUi()
    {
        if (dragVideoTitle != null) dragVideoTitle.Text = dragRecording ? "Stop recording" : "Drag and capture video";
        tray?.ContextMenuStrip?.Items.Cast<F.ToolStripItem>().FirstOrDefault(i => i.Tag as string == QuickCaptureHotkeys.DragVideo)?.Let(i => i.Text = dragRecording ? "Stop Advanced capture recording" : QuickCaptureHotkeys.Title(QuickCaptureHotkeys.DragVideo));
    }

    // FRAME is closing: a running Advanced capture recording is finalized and saved (inside the shutdown deadline), then its engine instance is released.
    async Task AdvancedVideoShutdown()
    {
        // Wait for any in-flight area selection/start before releasing its engine. Quit blocks new requests.
        if (dragRecording) await StopDragVideo();
        await quickGate.WaitAsync();
        quickGate.Release();
        if (dragRecording) await StopDragVideo();
        CloseDragFrame(); videoTimer?.Stop();
        try { await AdvancedFinalized(); }
        finally { if (videoEngine != null) await videoEngine.DisposeAsync(); }
    }
}

static class ObjectExtensions { public static void Let<T>(this T value, Action<T> action) { action(value); } }
