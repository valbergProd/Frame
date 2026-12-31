using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Frame.App;

public partial class MainWindow
{
    static readonly Brush[] TagColors = [Brushes.DeepSkyBlue, Brushes.MediumSeaGreen, Brushes.DarkOrange, Brushes.MediumPurple];
    void AddLibraryDetails(CaptureFile file, StackPanel panel)
    {
        var mark = Mark(file);
        var tags = string.Join("  ·  ", mark?.Tags ?? []);
        var line = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Margin = new Thickness(0,4,0,0) };
        line.Inlines.Add(file.Source + (file.Game == "" ? "" : "  /  " + file.Game));
        if (tags.Length > 0)
        {
            line.Inlines.Add(new System.Windows.Documents.Run("    ●  ") { Foreground = TagColors[mark!.Color] });
            line.Inlines.Add(tags);
        }
        line.ToolTip = line.Text;
        panel.Children.Add(line);
    }
    void AddRowControls(CaptureFile file, StackPanel actionsRow)
    {
        var check = new CheckBox { IsChecked = chosen.Contains(file), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) };
        TooltipPolish.Describe(check, "Select " + file.Name);
        check.Click += (_,_) => { if (check.IsChecked == true) chosen.Add(file); else chosen.Remove(file); UpdateBatch(); };
        actionsRow.Children.Add(check);
        bool favorite = Mark(file)?.Favorite == true;
        var star = ActionButton(favorite ? "★" : "☆", () => SetFavorite([file], !favorite));
        star.Padding = new Thickness(9,4,9,4); star.FontSize = 18;
        if (favorite) star.SetResourceReference(Button.ForegroundProperty, "Accent");
        TooltipPolish.Describe(star, favorite ? "Remove from favorites" : "Add to favorites");
        actionsRow.Children.Add(star);
    }
    void SelectVisible(object sender, RoutedEventArgs args) { chosen.UnionWith(shown); RenderLibrary(); }
    void UpdateBatch()
    {
        BatchPanel.Children.Clear();
        BatchPanel.Visibility = chosen.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (chosen.Count == 0) return;
        var files = chosen.ToArray();
        BatchPanel.Children.Add(new TextBlock { Text = $"{files.Length} selected  ·  {files.Sum(f => f.Bytes)/1048576d:N1} MB    ", VerticalAlignment = VerticalAlignment.Center });
        void Add(string text, Action action)
        {
            var button = ActionButton(text, action); button.Padding = new Thickness(9,4,9,4);
            BatchPanel.Children.Add(button);
        }
        bool all = files.All(f => Mark(f)?.Favorite == true);
        Add(all ? "Unfavorite" : "Favorite", () => SetFavorite(files, !all));
        if (files.All(f => !f.Image)) Add("Combine", () => ShowStudio(this, shown.Where(chosen.Contains).Select(f => f.Path).ToArray()));
        Add("Tags", () => EditTags(files));
        Add("Copy paths", () => _ = Act(() => { Clipboard.SetText(string.Join(Environment.NewLine, files.Select(f => f.Path))); return Task.CompletedTask; }));
        Add("Delete", () =>
        {
            if (QuietDialog.Confirm(this, $"Move {files.Length} captures to the Recycle Bin?",
                string.Join("\n", files.Take(5).Select(f => f.Name)) + (files.Length > 5 ? $"\n… and {files.Length-5} more" : ""), "Move to Recycle Bin"))
                _ = Act(() => RemoveFiles(files));
        });
        Add("Clear selection", () => { chosen.Clear(); RenderLibrary(); });
    }
    void UpdateMarks(CaptureFile[] files, Func<ClipMark,ClipMark> change)
    {
        if (!StoreCollection(next =>
        {
            foreach (var f in files) next[f.Path] = change(Mark(f) ?? new(f.Date.ToUniversalTime().Ticks, f.Bytes, f.Source, false, [], 0));
        })) return;
        if (catalog != null) { PopulateFilters(); RenderLibrary(); }
    }
    void SetFavorite(CaptureFile[] files, bool favorite) => UpdateMarks(files, m => m with { Favorite = favorite });
    void EditTags(CaptureFile[] files)
    {
        var dialog = CaptureDialog("Edit tags", out var panel);
        dialog.Height = 390;
        var first = Mark(files[0]);
        Detail(panel, files.Length == 1 ? files[0].Name : $"{files.Length} captures", true);
        Detail(panel, "Separate tags with commas. Choose a color for this group of tags.");
        var input = new TextBox { Text = files.Length == 1 ? string.Join(", ", first?.Tags ?? []) : "", MaxLength = 256, Margin = new Thickness(0,10,0,10) };
        panel.Children.Add(input);
        var color = new ComboBox { ItemsSource = new[] { "Blue", "Green", "Orange", "Purple" }, SelectedIndex = first?.Color ?? 0 };
        panel.Children.Add(color);
        var buttons = new WrapPanel { Margin = new Thickness(0,14,0,0) }; panel.Children.Add(buttons);
        void Apply(bool append)
        {
            var tags = input.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            UpdateMarks(files, m => m with { Tags = (append ? m.Tags.Concat(tags) : tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), Color = color.SelectedIndex });
            dialog.Close();
        }
        if (files.Length > 1) buttons.Children.Add(ActionButton("Add tags", () => Apply(true)));
        buttons.Children.Add(ActionButton(files.Length > 1 ? "Replace all tags" : "Save tags", () => Apply(false)));
        buttons.Children.Add(ActionButton("Cancel", dialog.Close)); dialog.ShowDialog();
    }
    static bool Unchanged(CaptureFile file)
    {
        var info = new FileInfo(file.Path);
        return info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Length == file.Bytes && info.LastWriteTimeUtc == file.Date.ToUniversalTime();
    }
    void ChangeReferences(CaptureFile file, string? next)
    {
        foreach (var receipt in recent)
            for (int i = 0; i < receipt.Items.Length; i++)
                if (receipt.Items[i].Path == file.Path) receipt.Items[i] = receipt.Items[i] with { Path = next, Status = next == null ? "Removed" : "Saved" };
        if (savedVideoPath == file.Path) { savedVideoPath = next; if (next == null) HideSavePanel(); }
        chosen.Remove(file); durations.Remove(file.Path);
    }
    void RenameCapture(CaptureFile file, string next)
    {
        StopHover();
        if (!Unchanged(file)) throw new IOException("This file changed. Refresh the library before renaming.");
        File.Move(file.Path, next);
        ChangeReferences(file, next);
        StoreCollection(dict =>
        {
            dict.Remove(file.Path);
            dict[next] = Mark(file) ?? new(file.Date.ToUniversalTime().Ticks, file.Bytes, file.Source, false, [], 0);
        });
        _ = PruneCache([file]);
    }
    async Task RemoveFiles(CaptureFile[] files)
    {
        CancelLibraryWork(); StopPreviews();
        var removed = new List<CaptureFile>();
        string? problem = null;
        foreach (var f in files)
        {
            try
            {
                if (!Unchanged(f)) { problem = "A file changed. Refresh and try again."; break; }
                problem = await DeleteCapture(f.Path);
                if (problem != null) break;
                ChangeReferences(f, null); removed.Add(f);
            }
            catch (Exception e) { problem = e.Message; break; }
        }
        if (removed.Count > 0)
        {
            StoreCollection(dict => { foreach (var f in removed) dict.Remove(f.Path); });
            await PruneCache(removed);
        }
        await RefreshLibrary();
        Notify($"Removed {removed.Count} of {files.Length} captures. " + problem);
    }

    Action? endHover;
    void StopHover() { endHover?.Invoke(); endHover = null; }
    void AttachHover(CaptureFile file, Border thumb, Grid face)
    {
        if (file.Image) return;
        thumb.ToolTip = "Hover for a silent preview";
        Action? close = null;
        thumb.MouseEnter += async (_,_) =>
        {
            StopHover();
            MediaElement? player = null;
            endHover = close = () => { if (player != null) { player.Close(); face.Children.Remove(player); } };
            var current = close;
            await Task.Delay(320);
            if (endHover != current || !PreviewsAllowed || !thumb.IsMouseOver || !File.Exists(file.Path)) return;
            try
            {
                player = new MediaElement { LoadedBehavior = MediaState.Manual, IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
                player.MediaFailed += (_,_) => { if (endHover == current) StopHover(); };
                player.MediaEnded += (_,_) => { if (endHover == current) StopHover(); };
                face.Children.Add(player); player.Source = new Uri(file.Path); player.Play();
            }
            catch { if (endHover == current) StopHover(); }
        };
        thumb.MouseLeave += (_,_) => { if (endHover == close) StopHover(); };
        thumb.Unloaded += (_,_) => { if (endHover == close) StopHover(); };
    }
}
