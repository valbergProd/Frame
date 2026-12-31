using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using F = System.Windows.Forms;
using D = System.Drawing;

namespace Frame.App;

// Quick capture flows (phase 2: smart screenshot, entire desktop, drag and capture still). The logic is ported from FRAME Advanced Capture 0.2.1
// (AdvancedWindow.xaml.cs TakeScreenshot, Hotkeys.cs ScreenshotFor); FRAME-side changes: FRAME's own window/tray model (a tray-resident window is
// not hidden or restored, a visible one is hidden for the capture and comes back without taking the focus), notes through SaveOverlay when FRAME
// is hidden, and the shortcuts are ordinary FRAME hotkeys (Settings.Hotkeys, actions QuickSmart / QuickDesktop / QuickDragStill).
// Quick capture has its own gate: it never waits behind, or blocks, Shadow Recording and manual recording commands.
public partial class MainWindow
{
    readonly SemaphoreSlim quickGate = new(1);
    // Diagnostics only (--quick-hotkey-test): receives the action of a shortcut press instead of starting the real capture.
    internal Action<string>? QuickObserver { get; set; }

    internal async Task RunQuick(string action)
    {
        if (QuickObserver != null) { QuickObserver(action); return; }
        if (quitting || quitRequested || checkCancellation != null) return;
        if (!await quickGate.WaitAsync(0)) { QuickNote("A capture is already in progress.", false); return; }
        try
        {
            switch (action)
            {
                case QuickCaptureHotkeys.Smart: await TakeQuickScreenshot(smart: true); break;
                case QuickCaptureHotkeys.Desktop: await TakeQuickScreenshot(Box.Union(Native.Displays().Select(d => d.Bounds))); break;
                case QuickCaptureHotkeys.DragStill: await TakeQuickScreenshot(drag: true); break;
                case QuickCaptureHotkeys.DragVideo: await DragVideoAsync(); break;
                case QuickCaptureHotkeys.CopyText: { var held = copyTextHeld; copyTextHeld = null; await (held != null ? CopyTextWhileHeld(held) : CopyTextFromArea()); break; }
            }
        }
        catch (Exception e)
        {
            string message = action == QuickCaptureHotkeys.CopyText && e is System.Runtime.InteropServices.COMException
                ? "Text recognized, but the clipboard is busy. Please try again." : e.Message;
            QuickNote(message, false);
            DiagnosticLog.Error("quick-capture", "Quick capture " + action + " failed", e);
        }
        finally { quickGate.Release(); }
    }

    /// <summary>The note after a Quick capture: the status line, plus a small top-right note (also when FRAME is hidden in the tray). Successes honour "show save notifications"; problems always show.</summary>
    void QuickNote(string text, bool success)
    {
        Notify(text);
        if (!success || settings.ShowSaveNotifications) SaveOverlay.Present(success ? "Screenshot saved" : "Quick capture", success ? "Copied to the clipboard" : text, success);
    }

    // Opens a picture for editing in the Windows Snipping Tool (its ms-screensketch protocol). False when that is not possible (not installed).
    internal static bool OpenInSnippingTool(string file)
    {
        try { Process.Start(new ProcessStartInfo("ms-screensketch:edit?filePath=" + Uri.EscapeDataString(file) + "&isTemporary=false") { UseShellExecute = true }); return true; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return false; }
    }
    internal bool QuickCopyToClipboard { get; set; } = true; // diagnostics switch: tests never touch the user's clipboard
    internal bool OpenSnippingToolAfterScreenshot { get; set; } = true; // diagnostics switch (--no-snipping-tool): the real tests must not open the user's Snipping Tool

    async Task TakeQuickScreenshot(Box? bounds = null, bool smart = false, bool drag = false)
    {
        string stillsFolder = settings.EffectiveQuickStills;
        var problem = AdvancedStorage.Probe(stillsFolder);
        if (problem != null) throw new InvalidOperationException(problem);
        var restore = await HideWindowForCapture();
        try
        {
            // The accessibility lookup can take a while: the overlay opens at once and receives it when it is ready (the frames come from the picture itself).
            Task<Candidate[]>? late = null;
            if (smart) { var p = F.Cursor.Position; late = Task.Run(() => QuickCaptureNative.Candidates(p.X, p.Y)); }
            if (drag) bounds = RegionPicker.Pick(keepFrame: false)?.Area;   // the user drags the area: green while dragging
            else bounds ??= Screenshot.Select(late);
            if (bounds == null) return;
            await Task.Delay(120); var (file, copied) = await Screenshot.Save(bounds, stillsFolder, QuickCopyToClipboard);
            bool opened = OpenSnippingToolAfterScreenshot && OpenInSnippingTool(file);
            LastQuickScreenshot = file;
            if (QuickCopyToClipboard && !copied) { RememberSave(++saveSequence, "Screenshot", [file], ["Screen capture"]); QuickNote("Screenshot saved to " + file + ". Clipboard copy failed.", false); return; }
            QuickNote("Screenshot saved to " + stillsFolder + " and copied to the clipboard." + (OpenSnippingToolAfterScreenshot ? opened ? " Opened in Snipping Tool." : " It could not be opened in Snipping Tool." : ""), true);
            RememberSave(++saveSequence, "Screenshot", [file], ["Screen capture"]);
        }
        finally { restore(); }
    }
    // Returns the action that brings the window back.
    async Task<Action> HideWindowForCapture()
    {
        bool wasShown = IsVisible && WindowState != WindowState.Minimized, wasActive = IsActive;
        if (wasShown) { Hide(); await Task.Delay(150); } // time for the window to disappear
        return () => { if (wasShown) { bool before = ShowActivated; ShowActivated = wasActive; Show(); ShowActivated = before; if (wasActive) Activate(); } };
    }
    internal string? LastQuickScreenshot { get; private set; }

    // Drag and copy text (OCR), held shortcut: the area starts where the pointer is when the shortcut goes down and follows the pointer while the shortcut is held (a green
    // frame shows it; no click is needed); when the shortcut is let go, the text in the area is copied. Esc cancels. A short press without moving falls back to dragging a rectangle.
    Func<bool>? copyTextHeld;
    async Task CopyTextWhileHeld(Func<bool> held)
    {
        var restore = await HideWindowForCapture();
        Box? area = null;
        try
        {
            var start = F.Cursor.Position; var watch = Stopwatch.StartNew();
            using (var frame = new RegionFrame())
            {
                D.Rectangle Current() { var p = F.Cursor.Position; return D.Rectangle.FromLTRB(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y), Math.Max(start.X, p.X), Math.Max(start.Y, p.Y)); }
                frame.SetArea(Current(), RegionFrame.Green); frame.Show();
                while (held() && watch.Elapsed.TotalSeconds < 120)
                {
                    if (Native.GetAsyncKeyState(0x1B) < 0) { QuickNote("Copy text cancelled.", false); return; }   // Esc
                    frame.SetArea(Current(), RegionFrame.Green); await Task.Delay(15);
                }
                var r = Current(); frame.Hide();
                if (r.Width >= 12 && r.Height >= 8) area = new Box(r.X, r.Y, r.Width, r.Height);
                else if (watch.ElapsedMilliseconds < 600) { restore(); restore = () => { }; await CopyTextFromArea(); return; }   // a short press: drag a rectangle instead
                else { QuickNote("Move the mouse while you hold the shortcut to mark the text.", false); return; }
            }
            await Task.Delay(80);   // the frame has gone
            await ReadAndCopyText(area);
        }
        finally { restore(); }
    }

    // Drag and copy text (OCR) by click or a short shortcut press: drag a rectangle over anything that shows text (a page, a document, a picture, a video frame); when the mouse is
    // let go the text in the area is read by Windows' built-in text recognition (offline) and put on the clipboard. Nothing is saved to disk.
    async Task CopyTextFromArea()
    {
        var restore = await HideWindowForCapture();
        try
        {
            var area = RegionPicker.Pick(keepFrame: false)?.Area;   // green while dragging; Esc or the right mouse button cancels
            if (area == null) return;
            await Task.Delay(120);   // the picker has gone
            await ReadAndCopyText(area);
        }
        finally { restore(); }
    }

    async Task ReadAndCopyText(Box area)
    {
        {
            using var picture = Screenshot.Grab(area);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string text = await TextCapture.Read(picture);
            DiagnosticLog.Write("quick-capture", $"copy text: {area.Width}x{area.Height} px, {text.Length} characters in {watch.ElapsedMilliseconds} ms ({TextCapture.Language})");
            LastCopiedText = text;
            if (text.Length == 0) { QuickNote("No text was found in that area.", false); return; }
            if (QuickCopyToClipboard) await Screenshot.CopyWithRetry(() => System.Windows.Clipboard.SetText(text));
            Notify("Text copied to the clipboard (" + text.Length + " characters).");
            if (settings.ShowSaveNotifications) { string first = text.Split(Environment.NewLine)[0]; SaveOverlay.Present("Text copied", first.Length > 60 ? first[..60] + "…" : first, true); }
        }
    }
    internal string? LastCopiedText { get; private set; }

    // One-time, read-only import of FRAME Advanced Capture's settings (folders and shortcuts). Isolated test runs (--data) never read the real Advanced
    // file: they import only from an explicit --quick-import <file>. Advanced's files are never changed or deleted; the flag is set whatever the result.
    internal IReadOnlyList<string> QuickImportNotes { get; private set; } = [];
    void ImportQuickCaptureSettings(string? source)
    {
        if ((settings.QuickCaptureImported && settings.QuickCaptureVideoImported && settings.QuickCaptureAutomaticImported) || source == null) return;
        try
        {
            // Phase 2 imported folders and shortcuts; the video settings (phase 3) are imported once more for settings files that already had the first part.
            bool folders = !settings.QuickCaptureImported, video = !settings.QuickCaptureVideoImported, automatic = !settings.QuickCaptureAutomaticImported;
            var next = CloneSettings(); next.QuickCaptureImported = next.QuickCaptureVideoImported = next.QuickCaptureAutomaticImported = true;
            if (File.Exists(source))
            {
                QuickImportNotes = QuickCaptureImport.Apply(next, File.ReadAllText(source), folders, video, automatic);
                DiagnosticLog.Write("quick-import", "Imported from Advanced settings: " + string.Join("; ", QuickImportNotes));
            }
            next.Validate(); SettingsStore.Save(configPath, next); settings = next;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { DiagnosticLog.Warning("quick-import", "Advanced settings could not be imported", e); }
    }
}
