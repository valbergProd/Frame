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
    bool dragRecording, dragCancel;
    System.Windows.Controls.TextBlock? dragVideoTitle; // the page's button text (Stop recording while recording)
    internal bool AdvancedRecording => dragRecording;
    internal CaptureCoordinator AdvancedEngine => videoEngine ??= CreateVideoEngine();

    CaptureCoordinator CreateVideoEngine()
    {
        var created = new CaptureCoordinator(Path.Combine(data, "Recovery")) { FastFinish = true };   // finished recordings are saved by stream copy (see CaptureCoordinator.FastFinish)
        created.FaultRaised += f => Dispatcher.InvokeAsync(() => { if (created == videoEngine) OnVideoFault(f); else DiagnosticLog.Warning("advanced-video", "A recording that was being saved reported a fault: " + f.Explanation); });
        created.Notice += s => Dispatcher.InvokeAsync(() => { if (created == videoEngine) Notify(s); });
        created.SaveProgress += (f, s) => Dispatcher.InvokeAsync(() => ReportSaveProgress(f, s));
        return created;
    }

    // Saving a finished recording takes time (the whole recording is joined and encoded again), and it must never hold anything else up. The engine that recorded is retired: it finishes and saves on its own, in the background, and the next recording gets a fresh engine
    // instance at once (a new FFmpeg process; the old one has already stopped capturing). Retired engines are released when they are done; closing FRAME waits for them.
    readonly List<CaptureCoordinator> retiredEngines = [];
    readonly List<Task> finalizing = [];
    // Progress bar for saving. The engine reports the stage it is in; between reports the bar creeps slowly toward the next
    // stage so it never looks stuck. Shown in the status row of the window while any recording is being saved.
    double saveShown, saveReported, saveCeiling; string saveText = ""; DispatcherTimer? saveTimer;
    internal double SaveProgressValue => saveShown;
    void ReportSaveProgress(double fraction, string text)
    {
        if (!AdvancedFinalizing) return;   // a late report of a save that is already finished
        saveReported = Math.Max(saveReported, fraction); saveCeiling = Math.Min(.97, saveReported + (saveReported < .1 ? .08 : .22)); saveText = text; saveShown = Math.Max(saveShown, saveReported);
        ShowSaveProgress();
    }
    void BeginSaveProgress() { if (saveTimer == null) { saveShown = saveReported = 0; saveCeiling = .1; saveText = "Saving the recording"; } savedHide?.Stop(); ShowSaveProgress(); }
    void ShowSaveProgress()
    {
        SavePanel.Visibility = System.Windows.Visibility.Visible; SaveProgressBar.Visibility = System.Windows.Visibility.Visible; SaveOpenButton.Visibility = SaveCloseButton.Visibility = System.Windows.Visibility.Collapsed;
        SaveProgressBar.Value = saveShown * 100; SaveProgressText.Text = $"{saveText} · {Math.Round(saveShown * 100)} %";
        saveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        saveTimer.Tick -= SaveProgressTick; saveTimer.Tick += SaveProgressTick; saveTimer.Start();
    }
    void SaveProgressTick(object? sender, EventArgs e)
    {
        saveShown += (saveCeiling - saveShown) * .035; if (saveShown < saveReported) saveShown = saveReported;
        SaveProgressBar.Value = saveShown * 100; SaveProgressText.Text = $"{saveText} · {Math.Round(saveShown * 100)} %";
    }
    void EndSaveProgress() { if (AdvancedFinalizing) return; saveTimer?.Stop(); saveTimer = null; saveShown = saveReported = 0; }   // the panel itself is changed by ShowSavedVideo / HideSavePanel when the result is reported

    // After a recording was saved, the same row offers to open the video. It stays until it is closed, until the next recording is being saved, or 45 seconds.
    string? savedVideoPath; DispatcherTimer? savedHide;
    internal string? SavedVideoPath => savedVideoPath;
    void ShowSavedVideo(string path)
    {
        if (AdvancedFinalizing) return;   // another recording is being saved: its progress is shown
        savedVideoPath = path; saveTimer?.Stop(); saveTimer = null;
        SavePanel.Visibility = System.Windows.Visibility.Visible; SaveProgressBar.Visibility = System.Windows.Visibility.Collapsed;
        SaveProgressText.Text = "Saved · " + Path.GetFileName(path); SaveOpenButton.Visibility = SaveCloseButton.Visibility = System.Windows.Visibility.Visible;
        savedHide ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) }; savedHide.Tick -= SavedHideTick; savedHide.Tick += SavedHideTick; savedHide.Stop(); savedHide.Start();
    }
    void SavedHideTick(object? sender, EventArgs e) { savedHide?.Stop(); HideSavePanel(); }
    void HideSavePanel() { if (AdvancedFinalizing) return; savedHide?.Stop(); savedVideoPath = null; SavePanel.Visibility = System.Windows.Visibility.Collapsed; }
    void SaveCloseClick(object sender, System.Windows.RoutedEventArgs e) => HideSavePanel();
    void SaveOpenClick(object sender, System.Windows.RoutedEventArgs e)
    {
        if (savedVideoPath is not { } path) return;
        try { if (!File.Exists(path)) { Notify("The video was moved or deleted."); HideSavePanel(); return; } System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { Notify("The video could not be opened: " + ex.Message); }
    }

    /// <summary>True while a retired engine is still saving a recording (diagnostics).</summary>
    internal bool AdvancedFinalizing => finalizing.Any(task => !task.IsCompleted);
    /// <summary>Waits until every recording that is being saved in the background is done (shutdown, diagnostics).</summary>
    internal async Task AdvancedFinalized() { while (true) { finalizing.RemoveAll(task => task.IsCompleted); Task[] pending = finalizing.ToArray(); if (pending.Length == 0) return; await Task.WhenAll(pending); } }

    /// <summary>
    /// Stops the current recording without waiting for the file: the engine is retired and saves in the background. The returned task completes with the saved files (or throws what the save threw);
    /// callers that report the result use it, nobody has to wait for it.
    /// </summary>
    Task<IReadOnlyList<string>> StopAdvancedRecordingInBackground(double trimEndSeconds = 0)
    {
        var engine = videoEngine; videoEngine = null; videoTimer?.Stop();
        if (engine == null) return Task.FromResult<IReadOnlyList<string>>([]);
        retiredEngines.Add(engine);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = SaveAndRelease(engine, watch, trimEndSeconds);
        finalizing.Add(result); BeginSaveProgress();
        _ = result.ContinueWith(done => { finalizing.Remove(done); retiredEngines.Remove(engine); EndSaveProgress(); }, TaskScheduler.FromCurrentSynchronizationContext());
        return result;
    }
    async Task<IReadOnlyList<string>> SaveAndRelease(CaptureCoordinator engine, System.Diagnostics.Stopwatch watch, double trimEndSeconds)
    {
        try
        {
            var files = await engine.StopRecording(trimEndSeconds);
            DiagnosticLog.Write("advanced-video", $"recording saved in the background: {files.Count} file(s), {watch.Elapsed.TotalSeconds:0.0} s from the stop");
            return files;
        }
        finally { try { await engine.DisposeAsync(); } catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { } }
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
            dragCancel = false;
            dragInput = new RecordingInputHook(shown, () => Dispatcher.InvokeAsync(async () => { try { await RunQuick(QuickCaptureHotkeys.DragVideo); } catch (Exception e) { DiagnosticLog.Warning("advanced-video", "Stopping by click failed", e); } }), () => Dispatcher.InvokeAsync(async () => { dragCancel = true; try { await RunQuick(QuickCaptureHotkeys.DragVideo); } catch (Exception e) { DiagnosticLog.Warning("advanced-video", "Cancelling the recording failed", e); } }));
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
    async Task StopDragVideo()
    {
        bool cancelled = dragCancel; dragCancel = false;
        dragRecording = false; CloseDragFrame(); videoTimer?.Stop(); UpdateAdvancedVideoUi();
        var pending = StopAdvancedRecordingInBackground();
        Notify(cancelled ? "Cancelling the recording…" : "Saving the recording… you can go on; the file is written in the background.");
        _ = ReportDragStop(pending, cancelled);
        await Task.CompletedTask;
    }

    // Reports the result of the background save of a dragged-area recording (on the window thread).
    async Task ReportDragStop(Task<IReadOnlyList<string>> pending, bool cancelled)
    {
        try
        {
            var files = await pending;
            if (cancelled)
            {
                // Esc: the recording was stopped the normal way (the engine is not changed) and the file is now discarded.
                foreach (var file in files) { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { DiagnosticLog.Warning("advanced-video", "The cancelled recording could not be deleted: " + file, e); } }
                LastAdvancedVideo = null; Notify("Recording cancelled and discarded."); DiagnosticLog.Write("advanced-video", "drag video: cancelled with Esc, file discarded"); HideSavePanel();
                return;
            }
            LastAdvancedVideo = files.Count > 0 ? files[0] : null;
            if (files.Count > 0) { Notify("Recording saved to " + settings.QuickVideosDirectory + "."); ShowSavedVideo(files[0]); if (settings.ShowSaveNotifications) SaveOverlay.Present("Recording saved", "Advanced capture · " + Path.GetFileName(files[0]), true); _ = WarnIfBlackRecording(files[0]); }
            else { Notify("No recording was saved."); HideSavePanel(); }
        }
        catch (Exception e) { HideSavePanel(); DiagnosticLog.Error("advanced-video", "The recording could not be finalized", e); QuickNote("The recording could not be finalized: " + e.Message, false); }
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
                SaveOverlay.Present("Recording is almost completely black", "Protected video (streaming services) is blanked by Windows for every screen recorder.", false);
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
        if (dragRecording) { try { await StopDragVideo(); } catch (Exception e) { DiagnosticLog.Error("advanced-video", "Recording could not be finalized at exit", e); } }
        CloseDragFrame(); videoTimer?.Stop();
        await AdvancedFinalized();   // recordings that are being saved in the background are finished before FRAME closes
        if (videoEngine != null) await videoEngine.DisposeAsync();
    }
}

static class ObjectExtensions { public static void Let<T>(this T value, Action<T> action) { action(value); } }
