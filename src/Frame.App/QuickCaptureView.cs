using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Frame.App;

// The Quick capture page (phase 2): four large buttons in two rows of two with a shortcut box under each, and where the pictures are saved.
// Layout and wording follow FRAME Advanced Capture 0.2.1 (BuildPage); look, tooltips behind "i" marks and the shortcut editor are FRAME's own
// (the boxes are the Settings › Hotkeys editor: same setting, same registration, same conflict rules). Built each time the page is shown.
public partial class MainWindow
{
    void BuildQuickPage()
    {
        QuickPage.Children.Clear(); var page = new StackPanel(); // the content of the Advanced capture page (Quick capture only since 2026-12-04)
        page.Children.Add(MutedText("Take a screenshot or record an area with one click or a shortcut. Advanced capture works on its own, also while Shadow Recording runs. The shortcuts work while FRAME is hidden in the tray.", 13, new Thickness(0, 0, 0, 0)));

        var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 26, 0, 10), Background = Brushes.Transparent };
        heading.Children.Add(Themed(new TextBlock { Text = "Quick capture", FontSize = 15, FontWeight = FontWeights.SemiBold }, TextBlock.ForegroundProperty, "Text"));
        heading.Children.Add(InfoIcon("Quick capture", "FRAME's window hides while it captures and comes back afterwards. Each screenshot is saved as a PNG in the stills folder, copied to the clipboard and opened in the Windows Snipping Tool. Drag and copy text reads the text in the dragged area with the text recognition built into Windows and copies it to the clipboard. Drag and capture video records the dragged area as a video in the videos folder. The box under each button sets a global shortcut that works even when FRAME is in the tray."));
        page.Children.Add(heading);

        string[] titles = ["Smart screenshot", "Entire desktop", "Drag and capture still", "Drag and capture video", "Drag and copy text (OCR)"];
        string[] notes = ["The frame under the pointer", "All screens at once", "Drag a rectangle", "Drag a rectangle and record", "Hold the shortcut and move the mouse"];
        string[] tips = [
            "Highlights the frame under the pointer at once and follows the pointer. Click the left mouse button to capture it; Tab steps to a larger frame (Shift+Tab back) if the first guess is wrong, the arrow keys adjust it, or drag a rectangle of your own (the capture happens when you let go). Esc or the right mouse button cancels.",
            "Captures all screens at once.",
            "Drag a rectangle on the screen with the mouse (it is green while you drag). When you let go, a screenshot of that area is saved, copied to the clipboard and opened in the Snipping Tool. Esc or the right mouse button cancels.",
            "Drag a rectangle on the screen with the mouse (it is green while you drag). When you let go, recording of that area starts, and the frame turns red and stays visible while it records (it is not part of the video). Click this button again, press its shortcut or click Stop beside the frame to stop. It records on its own, so Shadow Recording and manual recording can run at the same time.",
            "Hold the shortcut down where the text starts and move the mouse over it (no click needed): a green frame shows the area. Let go of the shortcut and the text in the area is read by the text recognition that is built into Windows (offline, nothing is sent anywhere) and copied to the clipboard. Works on anything that shows text: a web page, a document, a picture, a video. A short press of the shortcut, or a click here, lets you drag a rectangle with the mouse instead. Nothing is saved. Esc cancels."];
        var grid = new Grid();
        for (int r = 0; r < (QuickCaptureHotkeys.Actions.Length + 1) / 2 * 2; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < QuickCaptureHotkeys.Actions.Length; i++)
        {
            string action = QuickCaptureHotkeys.Actions[i]; bool available = QuickCaptureHotkeys.Implemented.Contains(action);
            int column = i % 2, row = i / 2 * 2; double gap = column == 0 ? 12 : 0;
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleText = new TextBlock { Text = titles[i], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold }; content.Children.Add(titleText); if (action == QuickCaptureHotkeys.DragVideo) { dragVideoTitle = titleText; UpdateAdvancedVideoUi(); }
            content.Children.Add(Themed(new TextBlock { Text = notes[i], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 11, Margin = new Thickness(0, 3, 0, 0) }, TextBlock.ForegroundProperty, "Muted"));
            var shot = new Button { Content = content, Padding = new Thickness(10, 14, 10, 14), MinHeight = 82, Margin = new Thickness(0, row == 0 ? 0 : 14, gap, 0), IsEnabled = available };
            System.Windows.Automation.AutomationProperties.SetName(shot, titles[i]);
            TooltipPolish.Describe(shot, tips[i]); ToolTipService.SetShowOnDisabled(shot, true);
            if (available) shot.Click += async (_, _) => await RunQuick(action);
            Grid.SetColumn(shot, column); Grid.SetRow(shot, row); grid.Children.Add(shot);
            if (!available) continue;
            var key = settings.Hotkeys.First(h => h.Action == action);
            var box = new Button { Content = FormatHotkey(key), Tag = key, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = 12, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 6, gap, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(box, titles[i] + " shortcut. Click, then press the new key.");
            TooltipPolish.Describe(box, "Click, then press a shortcut for " + titles[i] + ": a key combination (for example Ctrl+Shift+S or Alt+Å), an F key (F1–F12), or a mouse button over this field (the middle button, Mouse 4 or 5, or two mouse buttons together: hold one, press the other, for example Right + Left). It works even when FRAME is in the tray. Esc cancels.");
            var problem = Themed(new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, gap, 0), Visibility = Visibility.Collapsed }, TextBlock.ForegroundProperty, "Muted");
            box.Click += (_, _) => BeginHotkeyEdit(box, problem);
            var cell = new StackPanel(); cell.Children.Add(box); cell.Children.Add(problem);
            Grid.SetColumn(cell, column); Grid.SetRow(cell, row + 1); grid.Children.Add(cell);
        }
        page.Children.Add(Narrow(grid));

        page.Children.Add(Themed(new TextBlock { Text = "Save to", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 30, 0, 10) }, TextBlock.ForegroundProperty, "Text"));
        page.Children.Add(FolderRow("Stills", () => settings.EffectiveQuickStills, ChangeQuickStills, "Choose another folder for screenshots"));
        page.Children.Add(FolderRow("Videos", () => settings.QuickVideosDirectory, ChangeQuickVideos, "Choose another folder for Advanced capture videos"));
        BuildAdvancedVideoSettings(page);
        QuickPage.Children.Add(page);
    }

    void ChangeQuickStills()
    {
        if (BrowseForFolder(settings.EffectiveQuickStills, "Choose stills folder") is not { } folder) return;
        try
        {
            var next = CloneSettings(); next.QuickStillsDirectory = folder; next.Validate();
            var problem = AdvancedStorage.Probe(folder); if (problem != null) { Notify(problem); return; }
            SettingsStore.Save(configPath, next); settings = next; BuildQuickPage(); Notify("Stills folder updated.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Notify("The folder was not changed: " + e.Message); }
    }

    // Content at most 560 DIP wide, left-aligned (a star column with a maximum width leaves the rest empty), so the page reads the same at any window width.
    static Grid Narrow(UIElement content) { var outer = new Grid(); outer.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 560 }); outer.Children.Add(content); return outer; }

    Grid FolderRow(string label, Func<string> current, Action change, string changeTip)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        var path = new TextBlock { Text = current(), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = current() };
        var pathBox = Themed(new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(1), Padding = new Thickness(12, 9, 12, 9), Child = path }, Border.BorderBrushProperty, "Line");
        Grid.SetColumn(pathBox, 1); row.Children.Add(pathBox);
        var changeButton = ActionButton("Change…", change); changeButton.Margin = new Thickness(8, 0, 0, 0); TooltipPolish.Describe(changeButton, changeTip); Grid.SetColumn(changeButton, 2); row.Children.Add(changeButton);
        var open = ActionButton("Open", () => { try { OpenFolder(current()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { Notify("The folder could not be opened: " + e.Message); } }); open.Margin = new Thickness(8, 0, 0, 0); TooltipPolish.Describe(open, "Show the folder in File Explorer"); Grid.SetColumn(open, 3); row.Children.Add(open);
        return Narrow(row);
    }

    void ChangeQuickVideos()
    {
        if (BrowseForFolder(settings.QuickVideosDirectory, "Choose videos folder") is not { } folder) return;
        try
        {
            var next = CloneSettings(); next.QuickVideosDirectory = folder; next.Validate();
            var problem = AdvancedStorage.Probe(folder); if (problem != null) { Notify(problem); return; }
            SettingsStore.Save(configPath, next); settings = next; BuildQuickPage(); Notify("Videos folder updated.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Notify("The folder was not changed: " + e.Message); }
    }

    // Advanced capture's own video settings (Settings.Advanced*): independent of Shadow Recording's quality settings. They save at once and apply to the next recording.
    void SaveAdvancedSetting(Action<Settings> change)
    {
        try { var next = CloneSettings(); change(next); next.Validate(); SettingsStore.Save(configPath, next); settings = next; Notify("Advanced capture video setting saved."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Notify("The setting was not saved: " + e.Message); BuildQuickPage(); }
    }
    void BuildAdvancedVideoSettings(Panel page)
    {
        var body = Collapsible(page, "Video settings", "Quality and sound of Advanced capture videos");
        body.Children.Add(MutedText("Separate from Shadow Recording's settings. Changes apply to the next recording.", 11, new Thickness(0, 0, 0, 8)));
        var fps = Choice(["30", "60", "120"], Array.IndexOf(new[] { 30, 60, 120 }, settings.AdvancedFps)); Pair(body, "Frame rate", fps, "Actual output depends on hardware and load");
        fps.SelectionChanged += (_, _) => SaveAdvancedSetting(s => s.AdvancedFps = new[] { 30, 60, 120 }[fps.SelectedIndex]);
        var resolution = Choice(["Native", "720p", "1080p", "1440p", "2160p"], Array.IndexOf(new[] { 0, 720, 1080, 1440, 2160 }, settings.AdvancedOutputHeight)); Pair(body, "Output resolution", resolution);
        resolution.SelectionChanged += (_, _) => SaveAdvancedSetting(s => s.AdvancedOutputHeight = new[] { 0, 720, 1080, 1440, 2160 }[resolution.SelectedIndex]);
        var bitrate = Field(settings.AdvancedBitrateMbps.ToString()); Pair(body, "Video bitrate", bitrate, "2–200 Mbps");
        void CommitBitrate() { if (int.TryParse(bitrate.Text.Trim(), out int mbps) && mbps is >= 2 and <= 200) { if (mbps != settings.AdvancedBitrateMbps) SaveAdvancedSetting(s => s.AdvancedBitrateMbps = mbps); } else { bitrate.Text = settings.AdvancedBitrateMbps.ToString(); Notify("The bitrate must be a number from 2 to 200 Mbps."); } }
        bitrate.LostKeyboardFocus += (_, _) => CommitBitrate(); bitrate.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CommitBitrate(); };
        var ids = encoders.Select(e => e.Id).ToArray(); var names = encoders.Select(e => e.Name).Prepend("Automatic").ToArray();
        var encoder = Choice(names, settings.AdvancedEncoder == "auto" ? 0 : Array.IndexOf(ids, settings.AdvancedEncoder) + 1); Pair(body, "Video encoder", encoder, "Automatic picks the best one FRAME found");
        encoder.SelectionChanged += (_, _) => SaveAdvancedSetting(s => s.AdvancedEncoder = encoder.SelectedIndex <= 0 ? "auto" : ids[encoder.SelectedIndex - 1]);
        var cursor = Toggle("Include mouse cursor in video", settings.AdvancedCursor); cursor.Click += (_, _) => SaveAdvancedSetting(s => s.AdvancedCursor = cursor.IsChecked == true);
        var channels = ChannelChoice("Advanced desktop channels", settings.AdvancedMono);
        Pair(body, "Desktop channels", channels, "Choose Mono for sound in both ears when only one channel has audio.");
        channels.SelectionChanged += (_, _) => SaveAdvancedSetting(s => s.AdvancedMono = channels.SelectedIndex == 1);
        var mute = Toggle("Mute audio", !settings.AdvancedRecordAudio); mute.Click += (_, _) => SaveAdvancedSetting(s => s.AdvancedRecordAudio = mute.IsChecked != true);
        TooltipPolish.Describe(mute, "Videos include the sound you hear (the Windows default playback device) unless this is ticked. The microphone is never recorded.");
        var options = new StackPanel(); options.Children.Add(cursor); options.Children.Add(mute); Pair(body, "Capture", options);
    }
}
