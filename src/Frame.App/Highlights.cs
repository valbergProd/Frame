using System.Windows;
using System.Windows.Controls;

namespace Frame.App;

public partial class MainWindow
{
    readonly List<double> moments = [];
    void MomentClick(object sender, RoutedEventArgs e) => MarkMoment();
    void MarkMoment()
    {
        if (engine.State != RecordingState.Recording) { Notify("Start or resume a manual recording to mark a moment."); return; }
        double now = engine.RecordedSeconds;
        if (moments.Count > 0 && now - moments[^1] < .2) return;
        moments.Add(now);
        Notify($"Moment {moments.Count} marked at {RecoveryCatalog.Clock(now)}. Open Trim after saving.");
        UpdateState();
    }
    static CaptureFile DescribeVideo(string path)
    {
        var f = new FileInfo(path);
        return new(f.FullName, f.Name, f.Length, f.LastWriteTime, false, "Manual");
    }
    void SaveMoments(IReadOnlyList<string> files)
    {
        if (moments.Count == 0) return;
        LoadCollection();
        StoreCollection(dict =>
        {
            foreach (var path in files)
            {
                var f = DescribeVideo(path);
                dict[path] = new(f.Date.ToUniversalTime().Ticks,f.Bytes,"Manual",false,[],0,moments.ToArray());
            }
        });
    }
    internal double[] ReadMoments(string path)
    {
        LoadCollection();
        try { return Mark(DescribeVideo(path))?.Moments ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
    internal void ShowStudio(Window owner, string[] paths, TimeRange? selection = null, double? position = null)
    {
        var dialog = CaptureDialog("Highlights",out var body);
        dialog.Owner = owner; dialog.Width = Math.Min(720,SystemParameters.WorkArea.Width-24);
        dialog.Height = Math.Min(840,SystemParameters.WorkArea.Height-24);
        var cuts = new List<ReelCut>();
        var source = paths[0];
        var points = ReadMoments(source).ToList();
        string exe = Backend.Resolve(settings.FfmpegPath);
        MediaInfo? media = null;
        var status = Detail(body,"Reading clips…");
        var editor = new StackPanel { IsEnabled = false }; body.Children.Add(editor);
        var markers = Detail(editor,"",true);
        WrapPanel Row()
        {
            var row = new WrapPanel { Margin = new Thickness(0,6,0,0) }; editor.Children.Add(row); return row;
        }
        TextBox Box(Panel row, string label, string initial, int width = 70)
        {
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) });
            var field = new TextBox { Text = initial, Width = width, Margin = new Thickness(0,0,12,0) };
            System.Windows.Automation.AutomationProperties.SetName(field, label); row.Children.Add(field); return field;
        }
        var timing = Row();
        var before = Box(timing,"Before (s)","10"); var after = Box(timing,"After (s)","5");
        var times = Row(); var start = Box(times,"Start","0",126); var end = Box(times,"End","",126);
        var list = new ListBox { Height = 134, Margin = new Thickness(0,10,0,4) };
        list.SetResourceReference(Control.BackgroundProperty,"Surface");
        list.SetResourceReference(Control.BorderBrushProperty,"Line");
        list.SetResourceReference(Control.ForegroundProperty,"Text");
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,5,8,5)));
        var selectedStyle = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selectedStyle.Setters.Add(new Setter(Control.ForegroundProperty,SystemColors.HighlightTextBrush));
        selectedStyle.Setters.Add(new Setter(Control.BackgroundProperty,SystemColors.HighlightBrush));
        itemStyle.Triggers.Add(selectedStyle); list.ItemContainerStyle = itemStyle;
        editor.Children.Add(list);
        var edit = Row();
        var total = Detail(editor,"");
        var options = new Expander { Header = "Audio, size and privacy", Margin = new Thickness(0,8,0,8) };
        editor.Children.Add(options);
        var controls = new StackPanel(); options.Content = controls;
        var volume = new WrapPanel { Margin = new Thickness(0,8,0,8) }; controls.Children.Add(volume);
        var mix = Box(volume,"Mix %","100");
        var desktop = Box(volume,"Desktop %","100");
        var mic = Box(volume,"Mic %","100");
        desktop.IsEnabled = mic.IsEnabled = false;
        var audioNote = Detail(controls,"Volume 0–200%. Separate controls require FRAME desktop and microphone tracks.");
        var output = new WrapPanel { Margin = new Thickness(0,8,0,8) }; controls.Children.Add(output);
        var target = Box(output,"Max MB per file","0",80);
        var resolution = Choice(["First clip resolution","Up to 1080p","Up to 720p","Up to 480p"],0);
        output.Children.Add(resolution);
        Detail(controls,"0 keeps quality-based encoding. A smaller target reduces detail. Lowering resolution may help. FRAME retries oversized files before publishing.");
        var mask = Toggle("Cover a fixed area with black across all clips",false); controls.Children.Add(mask);
        var rect = new WrapPanel { IsEnabled = false }; controls.Children.Add(rect);
        var x = Box(rect,"Left %","0"); var y = Box(rect,"Top %","0"); var width = Box(rect,"Width %","30"); var height = Box(rect,"Height %","20");
        mask.Click += (_,_) => rect.IsEnabled = mask.IsChecked == true;
        Detail(controls,"Measured from the top left of the output, including any black bars. Review the exported file before sharing. The mask does not track moving objects.");
        int Number(TextBox box) => int.TryParse(box.Text,out int value) ? value : throw new ArgumentException("Use whole numbers for size, volume and mask.");
        ReelOptions Options() => new(Number(target),new[] { 0,1080,720,480 }[resolution.SelectedIndex],Number(mix),Number(desktop),Number(mic),
            mask.IsChecked == true ? new(Number(x),Number(y),Number(width),Number(height)) : null);
        var still = new Image { Height = 200, Visibility = Visibility.Collapsed };
        var preview = ActionButton("Preview selected frame", () => { });
        controls.Children.Add(preview); controls.Children.Add(still);
        int revision = 0;
        void Invalidate() { revision++; still.Source = null; still.Visibility = Visibility.Collapsed; }
        foreach (var field in new[] { x,y,width,height }) field.TextChanged += (_,_) => Invalidate();
        mask.Click += (_,_) => Invalidate(); resolution.SelectionChanged += (_,_) => Invalidate();
        list.SelectionChanged += (_,_) => Invalidate();
        var buttons = Row();
        var feedback = Detail(body,"");
        preview.Click += async (_,_) =>
        {
            if (list.SelectedItem is not ReelCut cut || cuts.Count == 0) return;
            Invalidate(); int current = revision;
            string file = Path.Combine(data,"frame-preview-"+Guid.NewGuid().ToString("N")+".png");
            preview.IsEnabled = false;
            try
            {
                string filter = ReelExport.VideoFilter(cuts[0].Media,Options());
                var response = await Backend.Run(exe,["-v","error","-n","-ss",Backend.F(cut.Start),"-i",cut.Path,"-vf",filter+",scale=640:-2","-frames:v","1","-update","1",file]);
                if (!dialog.IsVisible || current != revision) return;
                if (response.Code != 0) throw new IOException("This frame could not be previewed.");
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit(); bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bitmap.UriSource = new Uri(file); bitmap.EndInit();
                still.Source = bitmap; still.Visibility = Visibility.Visible; still.BringIntoView();
            }
            catch (Exception e) { feedback.Text = e.Message; }
            finally { preview.IsEnabled = true; try { if (File.Exists(file)) File.Delete(file); } catch (Exception e) { feedback.Text = e.Message; } }
        };
        var cancel = ActionButton("Close", () => { }); body.Children.Add(cancel);
        CancellationTokenSource? active = null;
        void ShowCuts(int selected = 0)
        {
            list.ItemsSource = cuts.ToArray(); list.SelectedIndex = Math.Min(selected,cuts.Count-1);
            total.Text = $"{cuts.Count} clips   ·   {RecoveryCatalog.Clock(cuts.Sum(c => c.End-c.Start))}   ·   Saved to Trimmed Clips";
            markers.Text = points.Count == 0 ? "No moments yet. Add the current selection or mark the playhead." :
                $"{points.Count} moments   ·   " + string.Join("   ",points.Take(5).Select(RecoveryCatalog.Clock)) + (points.Count > 5 ? "   …" : "");
            markers.ToolTip = string.Join("\n",points.Select(RecoveryCatalog.Clock));
        }
        list.SelectionChanged += (_,_) =>
        {
            if (list.SelectedItem is not ReelCut cut) return;
            start.Text = RecoveryCatalog.Clock(cut.Start); end.Text = RecoveryCatalog.Clock(cut.End);
        };
        void Suggest()
        {
            if (media == null || points.Count == 0 || !RecoveryCatalog.TryTime(before.Text,out double a) || !RecoveryCatalog.TryTime(after.Text,out double b) || a+b <= 0)
            { feedback.Text = "Mark a moment and choose a positive window."; return; }
            cuts.Clear();
            cuts.AddRange(MomentWindows.Suggest(points,media.Duration,a,b).Select(r => new ReelCut(source,media,r.Start,r.End)));
            ShowCuts(); feedback.Text = "Overlapping moments merged. Select a clip to adjust its times.";
        }
        if (paths.Length > 1) { timing.Visibility = Visibility.Collapsed; markers.Visibility = Visibility.Collapsed; }
        timing.Children.Add(ActionButton("Suggest clips",Suggest));
        if (position is double at) timing.Children.Add(ActionButton("Mark playhead",() =>
        {
            try
            {
                var f = catalog?.FirstOrDefault(x => x.Path == source) ?? DescribeVideo(source);
                if (!points.Contains(at)) points.Add(at);
                points.Sort();
                UpdateMarks([f],m => m with { Moments = points.ToArray() }); ShowCuts(list.SelectedIndex);
            }
            catch (Exception e) { feedback.Text = e.Message; }
        }));
        void Change(bool add)
        {
            if (media == null || !RecoveryCatalog.TryTime(start.Text,out var a) || !RecoveryCatalog.TryTime(end.Text,out var b) || b-a < .05)
            { feedback.Text = "Enter valid start and end times."; return; }
            int i = list.SelectedIndex;
            var cut = i >= 0 ? cuts[i] : new ReelCut(source,media,0,media.Duration);
            if (b > cut.Media.Duration + .001) { feedback.Text = "End is outside the video."; return; }
            cut = cut with { Start = a, End = b };
            if (add || i < 0) { cuts.Add(cut); i = cuts.Count-1; } else cuts[i] = cut;
            ShowCuts(i); feedback.Text = "";
        }
        times.Children.Add(ActionButton("Add clip",() => Change(true)));
        times.Children.Add(ActionButton("Update",() => Change(false)));
        void Move(int delta)
        {
            int i = list.SelectedIndex, j = i+delta;
            if (i < 0 || j < 0 || j >= cuts.Count) return;
            (cuts[i],cuts[j]) = (cuts[j],cuts[i]); ShowCuts(j);
        }
        edit.Children.Add(ActionButton("Up",() => Move(-1))); edit.Children.Add(ActionButton("Down",() => Move(1)));
        edit.Children.Add(ActionButton("Remove",() => { if (list.SelectedIndex is int i && i >= 0) { cuts.RemoveAt(i); ShowCuts(i); } }));
        async Task Export(bool separate)
        {
            if (cuts.Count == 0 || active != null) { feedback.Text = "Add a clip first."; return; }
            await Act(async () =>
            {
                active = new(); editor.IsEnabled = false; cancel.Content = "Cancel after current step";
                var saved = new List<string>();
                try
                {
                    string folder = ReplayFolders.TrimmedClips(settings.OutputDirectory);
                    ReelCut[][] jobs = separate ? cuts.Select(c => new[] { c }).ToArray() : [cuts.ToArray()];
                    foreach (var job in jobs)
                    {
                        feedback.Text = $"Exporting {saved.Count+1} of {jobs.Length}…";
                        saved.Add(await ReelExport.Write(exe,folder,job,active.Token,Options()));
                    }
                    feedback.Text = $"Saved {saved.Count} file(s) in {folder}";
                }
                catch (Exception e) { feedback.Text = $"{saved.Count} saved. " + (e is OperationCanceledException ? "Export cancelled." : e.Message); }
                finally
                {
                    active.Dispose(); active = null; editor.IsEnabled = true; cancel.Content = "Close";
                    if (saved.Count > 0) { RememberSave(++saveSequence,"Highlights",saved,saved.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToArray()); await RefreshLibrary(); }
                }
            });
        }
        buttons.Children.Add(ActionButton("Save reel",async () => await Export(false)));
        buttons.Children.Add(ActionButton("Save separate clips",async () => await Export(true)));
        cancel.Click += (_,_) => { if (active == null) dialog.Close(); else active.Cancel(); };
        dialog.Closing += (_,e) => { if (active != null && !quitting) { e.Cancel = true; active.Cancel(); } };
        dialog.Loaded += async (_,_) =>
        {
            try
            {
                foreach (var path in paths)
                {
                    var info = await ShareExportJob.Probe(exe,path);
                    if (!dialog.IsVisible) return;
                    if (info.HasAudio && !desktop.IsEnabled && await ReelExport.HasStems(exe,path))
                    {
                        desktop.IsEnabled = mic.IsEnabled = true;
                        audioNote.Text = "0–200%. Desktop and mic apply to FRAME separate tracks only. Mix adjusts all clips. Export creates one mixed stereo track.";
                    }
                    media ??= info;
                    cuts.Add(new(path,info,selection?.Start ?? 0,selection?.End ?? info.Duration));
                }
                editor.IsEnabled = true; status.Text = Path.GetFileName(source);
                if (points.Count > 0 && paths.Length == 1 && (selection == null || selection.Start == 0 && selection.End >= media!.Duration-.05)) Suggest();
                else ShowCuts();
            }
            catch (Exception e) { status.Text = e.Message; }
        };
        dialog.ShowDialog();
    }
}
