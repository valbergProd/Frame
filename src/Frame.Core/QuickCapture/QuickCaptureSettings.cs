using System.Text.Json;

namespace Frame.Core;

// Quick capture settings glue (FRAME-side, written for the integration of FRAME Advanced Capture;
// Pure logic: folders, the shortcut actions and the one-time, read-only import of Advanced's settings.json.

public static class QuickCaptureFolders
{
    /// <summary>Advanced's default folder (Videos\FRAME\Advanced). Not listed in FRAME's Library (the Library does not recurse).</summary>
    public static string DefaultVideos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FRAME", "Advanced");
    /// <summary>Stills folder: the chosen one, or a "Stills" folder inside the videos folder (as in Advanced).</summary>
    public static string EffectiveStills(string videos, string stills) => string.IsNullOrWhiteSpace(stills) ? Path.Combine(videos, "Stills") : stills;
}

public static class QuickCaptureHotkeys
{
    public const string Smart = "QuickSmart", Desktop = "QuickDesktop", DragStill = "QuickDragStill", DragVideo = "QuickDragVideo", CopyText = "QuickCopyText";
    /// <summary>All Quick capture shortcut actions, in page order.</summary>
    public static readonly string[] Actions = [Smart, Desktop, DragStill, DragVideo, CopyText];
    /// <summary>Actions that do something in this build (a shortcut for the others is stored, but neither shown nor registered). All four since phase 3.</summary>
    public static readonly string[] Implemented = [Smart, Desktop, DragStill, DragVideo, CopyText];
    public static bool IsQuick(string action) => Actions.Contains(action);
    public static Hotkey[] Defaults => [.. Actions.Select(a => new Hotkey(a, 0, 0))];
    public static string Title(string action) => action switch { Smart => "Smart screenshot", Desktop => "Entire desktop", DragStill => "Drag and capture still", DragVideo => "Drag and capture video", CopyText => "Drag and copy text (OCR)", _ => action };
    /// <summary>Adds the Quick capture actions that are missing, as "not set"; every existing binding is kept.</summary>
    public static Hotkey[] WithDefaults(IEnumerable<Hotkey> hotkeys)
    {
        var list = hotkeys.ToList();
        foreach (var action in Actions) if (!list.Any(h => h.Action == action)) list.Add(new Hotkey(action, 0, 0));
        return [.. list];
    }
}

public static class QuickCaptureEngine
{
    /// <summary>
    /// Settings for the SECOND capture engine instance that records Advanced capture videos (drag video): files go to the Advanced videos folder, quality is the
    /// Advanced capture's own, the FFmpeg path is shared. Audio only when asked (the Windows default playback device); the microphone is never recorded.
    /// </summary>
    public static Settings ForVideo(this Settings s, bool audio) => new()
    {
        OutputDirectory = s.QuickVideosDirectory, FfmpegPath = s.FfmpegPath, Encoder = s.AdvancedEncoder, Fps = s.AdvancedFps, BitrateMbps = s.AdvancedBitrateMbps, OutputHeight = s.AdvancedOutputHeight,
        Cursor = s.AdvancedCursor, DesktopAudio = audio, DesktopMono = s.AdvancedMono, Microphone = false, NormalizeSystemVolume = true
    };
}

public static class QuickCaptureImport
{
    /// <summary>Where Advanced keeps its settings (read only, never changed or deleted by FRAME).</summary>
    public static string AdvancedSettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FRAME Advanced", "settings.json");

    /// <summary>
    /// Copies what Quick capture needs from the text of an Advanced settings.json into <paramref name="target"/> (folders and the four shortcuts), without trusting it:
    /// folders must be absolute, shortcuts must parse and pass FRAME's hotkey rules and must not collide with another FRAME shortcut; anything else is skipped and reported.
    /// Returns what was taken over and what was skipped, one short line each. Does not touch the files.
    /// </summary>
    public static IReadOnlyList<string> Apply(Settings target, string advancedJson, bool folders = true, bool video = true, bool automatic = true)
    {
        var notes = new List<string>();
        JsonDocument document;
        try { document = JsonDocument.Parse(advancedJson); } catch (JsonException) { notes.Add("Advanced settings could not be read; nothing imported."); return notes; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { notes.Add("Advanced settings have an unexpected shape; nothing imported."); return notes; }
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (folders) { if (Text("OutputDirectory") is { } videos && IsFolder(videos)) { target.QuickVideosDirectory = videos; notes.Add("videos folder"); }
            else if (Text("OutputDirectory") != null) notes.Add("videos folder skipped (not an absolute folder)"); }
            if (folders && Text("StillsDirectory") is { Length: > 0 } stills) { if (IsFolder(stills)) { target.QuickStillsDirectory = stills; notes.Add("stills folder"); } else notes.Add("stills folder skipped (not an absolute folder)"); }
            // "HotkeyDelayedScreenshot" is Advanced's old key for "Drag and capture video".
            if (folders) foreach (var (key, action) in new[] { ("HotkeySmartScreenshot", QuickCaptureHotkeys.Smart), ("HotkeyDesktopScreenshot", QuickCaptureHotkeys.Desktop), ("HotkeyDragStill", QuickCaptureHotkeys.DragStill), ("HotkeyDelayedScreenshot", QuickCaptureHotkeys.DragVideo) })
            {
                if (Text(key) is not { Length: > 0 } text) continue;
                var combo = HotkeyCombo.Parse(text);
                if (combo == null) { notes.Add(QuickCaptureHotkeys.Title(action) + " shortcut skipped (" + text + " is not valid)"); continue; }
                try
                {
                    var chosen = HotkeyChoice.Create(action, (uint)combo.Modifiers, (uint)combo.VirtualKey, target.Hotkeys.Where(h => h.Action != action && h.Key != 0));
                    target.Hotkeys = [.. target.Hotkeys.Where(h => h.Action != action), chosen]; notes.Add(QuickCaptureHotkeys.Title(action) + " shortcut " + text);
                }
                catch (ArgumentException e) { notes.Add(QuickCaptureHotkeys.Title(action) + " shortcut skipped (" + text + ": " + e.Message + ")"); }
            }
            if (video)
            {
                // Advanced's own video settings become Advanced capture's own (not Shadow Recording's). Each value is checked; a bad one keeps the default.
                int? Number(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : null;
                bool Flag(string name, out bool value) { value = false; if (root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False) { value = v.GetBoolean(); return true; } return false; }
                if (Number("Fps") is 30 or 60 or 120) { target.AdvancedFps = Number("Fps")!.Value; notes.Add("frame rate"); }
                if (Number("BitrateMbps") is >= 2 and <= 200) { target.AdvancedBitrateMbps = Number("BitrateMbps")!.Value; notes.Add("bitrate"); }
                if (Number("OutputHeight") is 0 or 720 or 1080 or 1440 or 2160) { target.AdvancedOutputHeight = Number("OutputHeight")!.Value; notes.Add("resolution"); }
                if (Flag("Cursor", out bool cursor)) { target.AdvancedCursor = cursor; notes.Add("cursor"); }
                if (Flag("RecordAudio", out bool audio)) { target.AdvancedRecordAudio = audio; notes.Add("audio"); }
                if (Text("Encoder") is { Length: > 0 and <= 40 } encoder && encoder.All(c => char.IsLetterOrDigit(c) || c is '_' or '-')) { target.AdvancedEncoder = encoder; notes.Add("encoder"); }
            }
            // The old app's Automatic capture settings are not imported: FRAME has no Automatic capture.
        }
        return notes;
    }
    static bool IsFolder(string path) => path.Length > 0 && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(path);
}
