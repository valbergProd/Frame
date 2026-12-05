using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using F = System.Windows.Forms;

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
        if (quitting) return;
        if (!await quickGate.WaitAsync(0)) { QuickNote("A capture is already in progress.", false); return; }
        try
        {
            switch (action)
            {
                case QuickCaptureHotkeys.Smart: await TakeQuickScreenshot(smart: true); break;
                case QuickCaptureHotkeys.Desktop: await TakeQuickScreenshot(Box.Union(Native.Displays().Select(d => d.Bounds))); break;
                case QuickCaptureHotkeys.DragStill: await TakeQuickScreenshot(drag: true); break;
                case QuickCaptureHotkeys.DragVideo: await DragVideoAsync(); break;
            }
        }
        catch (Exception e)
        {
            QuickNote(e is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException ? e.Message : "The screenshot could not be taken: " + e.Message, false);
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
            await Task.Delay(120); string file = Screenshot.Save(bounds, stillsFolder, QuickCopyToClipboard);
            bool opened = OpenSnippingToolAfterScreenshot && OpenInSnippingTool(file);
            LastQuickScreenshot = file;
            QuickNote("Screenshot saved to " + stillsFolder + " and copied to the clipboard." + (OpenSnippingToolAfterScreenshot ? opened ? " Opened in Snipping Tool." : " It could not be opened in Snipping Tool." : ""), true);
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
