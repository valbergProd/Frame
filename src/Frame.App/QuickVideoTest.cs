using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using D = System.Drawing;

namespace Frame.App;

// --advanced-video-test <json> (isolated --data; audio is always off): validates Advanced capture's "Drag and capture video" against real captures.
//  1. a real mouse drag over a flashing test panel starts a recording of exactly that area on the second engine instance (green frame turns red, REC chip), the same
//     toggle stops it, the file is in the Advanced videos folder, has the dragged size, shows the panel, has no audio stream and the Advanced capture's own frame rate;
//  2. while Shadow Recording runs (testSource = the panel's window), a second drag video runs at the same time with its own settings (two FFmpeg processes, no shared
//     engine), a Shadow replay is saved during it, Shadow keeps recording after the video stopped, both files decode, and Shadow's settings were not touched;
//  3. a second start while recording toggles to stop (no second recording); the engine is idle afterwards and leaves no recovery session behind.
// With --quit-while-recording the test ends with a real Quit() during a running recording (the outer script then checks the finished file).
// Takes the mouse for a few seconds and shows a test window at the top left; keep the desktop idle.
public partial class MainWindow
{
    async Task AdvancedVideoTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool ok, object? detail = null) { results.Add(new { name, passed = ok, detail }); DiagnosticLog.Write("advanced-video-test", (ok ? "ok: " : "FAIL: ") + name); }
        DiagnosticLog.Write("advanced-video-test", "started"); void Step(string s) => DiagnosticLog.Write("advanced-video-test", s);
        nint handle = new WindowInteropHelper(this).Handle;
        bool quitMode = args.Contains("--quit-while-recording"); int[] shadowPids = [], videoPids = [];
        Window? panelWindow = null; DispatcherTimerHolder? flash = null;
        try
        {
            string data0 = Path.GetFullPath(data);
            Check("Isolated data, output and Advanced videos folders", Path.GetFullPath(settings.OutputDirectory).StartsWith(data0, StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(settings.QuickVideosDirectory).StartsWith(data0, StringComparison.OrdinalIgnoreCase) && !settings.AdvancedRecordAudio && !settings.DesktopAudio && !settings.Microphone, new { settings.OutputDirectory, settings.QuickVideosDirectory });
            Check("The capture engine is ready", ready, new { encoders = encoders.Select(e => e.Id) });
            if (!ready) return;
            Hide(); await Task.Delay(300); Step("hidden");
            string exe = Backend.Resolve(settings.FfmpegPath), probe = Path.Combine(Path.GetDirectoryName(exe)!, "ffprobe.exe");
            // test panel: a topmost window whose background flashes four colours
            var palette = new[] { Colors.Red, Colors.Lime, Colors.DodgerBlue, Colors.Orange };
            var panel = new Border { Background = new SolidColorBrush(palette[0]) };
            panelWindow = new Window { Title = "FRAME advanced video test panel", Width = 420, Height = 300, Left = 120, Top = 120, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow, Topmost = true, ShowActivated = false, Content = panel };
            panelWindow.Show(); await Task.Delay(600); Step("panel shown");
            int tick = 0; flash = new DispatcherTimerHolder(120, () => panel.Background = new SolidColorBrush(palette[tick++ % palette.Length]));
            var topLeft = panel.PointToScreen(new Point(0, 0)); double dpi = VisualTreeHelper.GetDpi(panel).DpiScaleX;
            int dx = (int)Math.Round(topLeft.X + 60 * dpi), dy = (int)Math.Round(topLeft.Y + 40 * dpi), dw = (int)Math.Round(240 * dpi), dh = (int)Math.Round(140 * dpi);
            bool IsPanel(D.Color c) => palette.Any(q => Math.Abs(c.R - q.R) + Math.Abs(c.G - q.G) + Math.Abs(c.B - q.B) < 120);
            async Task Drag()
            {
                Step("drag: start");
                var start = Dispatcher.InvokeAsync(() => RunQuick(QuickCaptureHotkeys.DragVideo)).Task.Unwrap(); /* a dispatcher operation, like a shortcut: the picker is modal and must not run inside this method */ await Task.Delay(1200); Step("drag: picker should be open");
                SetCursorPos(dx, dy); await Task.Delay(150); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(100);
                for (int i = 1; i <= 8; i++) { SetCursorPos(dx + dw * i / 8, dy + dh * i / 8); await Task.Delay(40); }
                await Task.Delay(150); mouse_event(0x0004, 0, 0, 0, 0); Step("drag: released"); await start; Step("drag: started");
            }
            async Task<(int W, int H, string Rate, bool Audio, double Duration)> Probe(string file)
            {
                var r = await Backend.Run(probe, ["-v", "error", "-show_entries", "format=duration:stream=codec_type,width,height,r_frame_rate", "-of", "json", file], 30);
                using var doc = JsonDocument.Parse(r.Text); var streams = doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
                var video = streams.First(s => s.GetProperty("codec_type").GetString() == "video");
                return (video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32(), video.GetProperty("r_frame_rate").GetString()!, streams.Any(s => s.GetProperty("codec_type").GetString() == "audio"), double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            }
            async Task<(bool Panel, D.Size Size)> FrameOf(string file, string name)
            {
                string png = Path.Combine(Path.GetDirectoryName(file)!, name + ".png");
                await Backend.Run(exe, ["-hide_banner", "-loglevel", "error", "-y", "-ss", "1.2", "-i", file, "-frames:v", "1", png], 30);
                using var frame = new D.Bitmap(png); return (IsPanel(frame.GetPixel(frame.Width / 2, frame.Height / 2)), frame.Size);
            }
            string? NewestReplay() => Directory.Exists(settings.OutputDirectory) ? Directory.GetFiles(settings.OutputDirectory, "*.mp4", SearchOption.AllDirectories).OrderBy(File.GetCreationTimeUtc).LastOrDefault() : null;
            string[] Videos() => Directory.Exists(settings.QuickVideosDirectory) ? Directory.GetFiles(settings.QuickVideosDirectory, "*.mp4") : [];

            // separate settings: Shadow 30 fps, Advanced capture 60 fps (checked on the files)
            settings.Fps = 30; settings.BitrateMbps = 6; settings.AdvancedFps = 60; settings.AdvancedBitrateMbps = 8;

            // --- 1. standalone drag video
            await Drag();
            bool frameRed = dragFrame != null && dragChip != null && dragRecording && AdvancedEngine.State == RecordingState.Recording;
            Check("A real drag starts the recording: red frame, REC chip, the second engine instance records, Shadow Recording is not started", frameRed && !engine.Replay && engine.State == RecordingState.Idle, new { state = AdvancedEngine.State.ToString(), shadow = engine.Replay });
            if (quitMode)
            {
                await Task.Delay(4000); flash.Stop(); panelWindow.Close();
                Check("Recording running when Quit is requested", dragRecording);
                await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(x => (bool)x.GetType().GetProperty("passed")!.GetValue(x)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true }));
                await Quit(); return;
            }
            await Task.Delay(4000);
            var before = Videos();
            await RunQuick(QuickCaptureHotkeys.DragVideo); await AdvancedFinalized(); // the same toggle (button / shortcut / chip) stops it
            Check("The same toggle stops it: frame and chip removed, engine idle, one file saved in the Advanced videos folder", !dragRecording && dragFrame == null && dragChip == null && AdvancedEngine.State == RecordingState.Idle && Videos().Length == before.Length + 1 && LastAdvancedVideo != null && File.Exists(LastAdvancedVideo), new { LastAdvancedVideo });
            var f1 = LastAdvancedVideo!; var p1 = await Probe(f1); var s1 = await FrameOf(f1, "standalone-frame");
            Check("The video has the size of the dragged area, no audio stream, the Advanced capture's own frame rate (60), a plausible duration and shows the panel", Math.Abs(p1.W - dw) <= 2 && Math.Abs(p1.H - dh) <= 2 && !p1.Audio && p1.Rate == "60/1" && p1.Duration is > 2.5 and < 9 && s1.Panel, new { p1, dragged = (dw, dh), s1 });

            // --- 1b. click inside the red frame saves; Esc cancels and discards; the chip says so
            await Drag(); await Task.Delay(1500);
            var chipHint = dragChip?.Controls.OfType<System.Windows.Forms.Label>().Any(l => l.Text == "Press Esc to cancel") == true;
            Check("The REC chip says \"Press Esc to cancel\" and the click/Esc hooks are installed", chipHint && dragInput is { Installed: true }, new { chipHint, hooks = dragInput?.Installed });
            var beforeClick = Videos(); SetCursorPos(dx + dw / 2, dy + dh / 2); await Task.Delay(150); mouse_event(0x0008, 0, 0, 0, 0); await Task.Delay(80); mouse_event(0x0010, 0, 0, 0, 0);
            for (int i = 0; i < 80 && (dragRecording || AdvancedEngine.Busy); i++) await Task.Delay(250); await AdvancedFinalized(); await Task.Delay(600);
            Check("A right click inside the frame ends and saves the recording; the hooks are gone", !dragRecording && dragInput == null && dragFrame == null && AdvancedEngine.State == RecordingState.Idle && Videos().Length == beforeClick.Length + 1, new { videos = Videos().Length - beforeClick.Length });
            await Task.Delay(1500);   // the stop that the click started has to be finished completely (the Quick capture gate is released at its end)
            await Drag(); await Task.Delay(300);
            Check("A click right after the start (the end of the drag) is ignored by the grace period", dragRecording);
            await Task.Delay(1800);
            SetCursorPos(dx + dw / 2, dy + dh / 2); await Task.Delay(100); mouse_event(0x0002, 0, 0, 0, 0); await Task.Delay(80); mouse_event(0x0004, 0, 0, 0, 0); await Task.Delay(800);
            Check("A left click inside the frame no longer stops the recording", dragRecording);
            var beforeEsc = Videos(); keybd_event(0x1B, 0, 0, 0); await Task.Delay(60); keybd_event(0x1B, 0, 2, 0);
            for (int i = 0; i < 80 && (dragRecording || AdvancedEngine.Busy); i++) await Task.Delay(250); await AdvancedFinalized(); await Task.Delay(600);
            Check("Esc cancels: the recording stops, the frame and chip are removed and no video is kept", !dragRecording && dragFrame == null && dragChip == null && dragInput == null && AdvancedEngine.State == RecordingState.Idle && Videos().Length == beforeEsc.Length && LastAdvancedVideo == null, new { videos = Videos().Length - beforeEsc.Length });

            await Task.Delay(1500);
            // Enter saves too
            await Task.Delay(1500); await Drag(); await Task.Delay(1800);
            var beforeEnter = Videos(); keybd_event(0x0D, 0, 0, 0); await Task.Delay(60); keybd_event(0x0D, 0, 2, 0);
            for (int i = 0; i < 80 && (dragRecording || AdvancedEngine.Busy); i++) await Task.Delay(250); await AdvancedFinalized(); await Task.Delay(600);
            Check("Enter ends and saves the recording", !dragRecording && dragInput == null && AdvancedEngine.State == RecordingState.Idle && Videos().Length == beforeEnter.Length + 1, new { videos = Videos().Length - beforeEnter.Length });
            // --- 1c. a black recording (a protected video is black except for the controls and subtitles of the page) is recognised; ordinary video is not
            string blackFile = Path.Combine(settings.QuickVideosDirectory, "black-check-protected.mp4"), plainFile = Path.Combine(settings.QuickVideosDirectory, "black-check-plain.mp4");
            await Backend.Run(exe, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=30,drawbox=x=120:y=322:w=400:h=18:color=white:t=fill,format=yuv420p", "-t", "4", "-c:v", "libx264", blackFile], 60);
            await Backend.Run(exe, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30,format=yuv420p", "-t", "4", "-c:v", "libx264", plainFile], 60);
            bool blackSeen = await WarnIfBlackRecording(blackFile, warn: false), plainSeen = await WarnIfBlackRecording(plainFile, warn: false);
            Check("A recording that is black except for a bright strip is recognised as black; an ordinary video is not", blackSeen && !plainSeen, new { blackSeen, plainSeen });
            try { File.Delete(blackFile); File.Delete(plainFile); } catch (IOException) { }

            // --- 2. at the same time as Shadow Recording
            before = Videos();
            var wnd = new WindowInteropHelper(panelWindow).Handle; Native.GetWindowRect(wnd, out var r);
            testSource = [new CaptureTarget("advanced-test", "Advanced video test panel", new Box(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), 0, wnd)];
            settings.ReplaySeconds = 12; settings.DesktopAudio = settings.Microphone = false;
            await Act(ToggleShadow); for (int i = 0; i < 200 && !(engine.Replay && !shadowTransition); i++) await Task.Delay(50);
            Check("Shadow Recording running (a real capture of the test window)", engine.Replay && !shadowTransition, new { engine.Replay, engine.State });
            await Task.Delay(2500);
            await Drag();
            shadowPids = engine.ProcessIds.ToArray(); videoPids = AdvancedEngine.ProcessIds.ToArray();
            Check("Both record at the same time: two engine instances, separate FFmpeg processes, Shadow still recording", dragRecording && engine.Replay && shadowPids.Length >= 1 && videoPids.Length >= 1 && !shadowPids.Intersect(videoPids).Any(), new { shadowPids, videoPids });
            await Task.Delay(3500);
            var save = RequestSaveReplay(); await Task.Delay(300); bool savingWhileVideo = savingReplay && dragRecording;
            await save;
            var replay = NewestReplay(); Check("A Shadow replay can be saved while the Advanced capture video records", savingWhileVideo && replay != null, new { savingWhileVideo, replay });
            await Task.Delay(1500);
            await RunQuick(QuickCaptureHotkeys.DragVideo); await AdvancedFinalized();
            Check("Stopping the Advanced capture video leaves Shadow Recording recording", !dragRecording && engine.Replay && engine.State == RecordingState.Idle && Videos().Length == before.Length + 1, new { engine.Replay, state = engine.State.ToString() });
            var f2 = LastAdvancedVideo!; var p2 = await Probe(f2); var s2 = await FrameOf(f2, "concurrent-frame");
            Check("The concurrent Advanced capture video is complete and correct (size, 60 fps, no audio, panel)", f2 != f1 && Math.Abs(p2.W - dw) <= 2 && Math.Abs(p2.H - dh) <= 2 && p2.Rate == "60/1" && !p2.Audio && p2.Duration is > 2.5 and < 12 && s2.Panel, new { p2, s2 });
            Check("The Shadow replay file exists", replay != null && File.Exists(replay), replay);
            if (replay != null) { var pr = await Probe(replay); Check("The Shadow replay decodes with Shadow's own settings (30 fps) and a plausible duration", pr.Rate == "30/1" && pr.Duration is > 2 and < 14, pr); }
            await Act(ToggleShadow); for (int i = 0; i < 200 && (engine.Replay || shadowTransition); i++) await Task.Delay(50);
            Check("Shadow Recording stops normally afterwards", !engine.Replay && !shadowTransition);

            // --- 3. settings independence and cleanliness
            var saved = SettingsStore.Load(configPath);
            Check("Advanced capture's quality settings are separate from Shadow's (60 fps / 8 Mbps vs 30 fps / 6 Mbps in memory, saved file untouched by the recordings)", settings.AdvancedFps == 60 && settings.Fps == 30 && saved.AdvancedFps == new Settings().AdvancedFps && saved.Fps == new Settings().Fps);
            flash.Stop(); panelWindow.Close(); await Task.Delay(500);
            string recovery = Path.Combine(data, "Recovery");
            bool Alive(int id) { try { using var p = Process.GetProcessById(id); return !p.HasExited; } catch (ArgumentException) { return false; } }
            Check("The capture FFmpeg processes of both engines are gone and no recovery session remains after clean stops", !shadowPids.Concat(videoPids).Any(Alive) && (!Directory.Exists(recovery) || Directory.GetDirectories(recovery).Length == 0), Directory.Exists(recovery) ? Directory.GetDirectories(recovery) : []);
        }
        catch (Exception e) { Check("Exception", false, e.ToString()); }
        finally
        {
            flash?.Stop(); try { panelWindow?.Close(); } catch (InvalidOperationException) { }
            if (!quitMode) await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { passed = results.Count(x => (bool)x.GetType().GetProperty("passed")!.GetValue(x)!), total = results.Count, results }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    sealed class DispatcherTimerHolder
    {
        readonly System.Windows.Threading.DispatcherTimer timer;
        public DispatcherTimerHolder(int ms, Action tick) { timer = new() { Interval = TimeSpan.FromMilliseconds(ms) }; timer.Tick += (_, _) => tick(); timer.Start(); }
        public void Stop() => timer.Stop();
    }
}
