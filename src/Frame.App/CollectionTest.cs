using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Frame.App;

public partial class MainWindow
{
    async Task CollectionTest(string report)
    {
        var results = new List<object>();
        void Check(string name, bool passed, object? detail = null)
        {
            results.Add(new { name, passed, detail });
            File.WriteAllText(report, JsonSerializer.Serialize(results));
        }
        var profiles = new StackPanel();
        var rate = Choice(["30","60","120"],1); var bit = Field("18");
        var micChannels = ChannelChoice("Mic",true);
        ProfileControls(profiles,rate,Choice(["Native"],0),bit,new(),new(),new(),Choice(["Off"],0),Choice(["Auto"],0),new(),Field("1024"),ChannelChoice("Desktop",false),micChannels);
        var profileName = Descendants<TextBox>(profiles).First();
        profileName.Text = "Fixture";
        void Click(string title) => Descendants<Button>(profiles).Single(b => b.Content?.ToString() == title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("Save profile"); micChannels.SelectedIndex = 0; bit.Text = "25"; rate.SelectedIndex = 2; Click("Load");
        Check("Recording profile restores draft",bit.Text == "18" && rate.SelectedIndex == 1 && micChannels.SelectedIndex == 1);
        string exe = Backend.Resolve(settings.FfmpegPath);
        string root = Path.Combine(data, "collection-" + Guid.NewGuid().ToString("N"));
        settings.OutputDirectory = Directory.CreateDirectory(Path.Combine(root, "Clips")).FullName;
        settings.QuickVideosDirectory = Directory.CreateDirectory(Path.Combine(root, "Video")).FullName;
        settings.QuickStillsDirectory = Directory.CreateDirectory(Path.Combine(root, "Stills")).FullName;
        string session = Path.Combine(RecoveryRoot, "20261231-012345-" + Guid.NewGuid().ToString("N")[..8]);
        string folder = Directory.CreateDirectory(Path.Combine(session, "Capture-1")).FullName;
        string csv = Path.Combine(folder, "segments.csv");
        string journal = Path.Combine(session, "recording.json");
        var make = await Backend.Run(exe, ["-v","error","-f","lavfi","-i","testsrc2=size=320x180:rate=30","-t","6","-c:v","libx264","-g","30","-bf","0","-f","segment","-segment_time","1","-segment_list_type","csv","-segment_list",csv,"-reset_timestamps","1",Path.Combine(folder,"part-%08d.mkv")]);
        Check("Synthetic recording", make.Code == 0, make.Text);
        File.WriteAllText(journal, """{"SourceNames":["Test screen"],"ranges":[{"Label":"Capture-1","Ranges":[{"Start":0.5,"End":1.5},{"Start":3,"End":4}],"Open":5}]}""");
        var rows = Tracks(RecoveryRoot, [], []).Where(x => x.Track.Session == session).ToArray();
        var item = rows.Single();
        Check("Display and recorded intervals", item.Title.Contains("Test screen") && item.Track.Recorded.Length == 3 && item.Track.Seconds == 6, item.Title);
        Check("Active excluded", !Tracks(RecoveryRoot, [session], []).Any(x => x.Track.Session == session));
        Check("Clocks", RecoveryCatalog.TryTime("01:10:12,5",out var v) && v == 4212.5 && !RecoveryCatalog.TryTime("00:60:00",out _) && !RecoveryCatalog.TryTime("NaN",out _));
        string Digest(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        var hashes = Directory.GetFiles(session, "*", SearchOption.AllDirectories).ToDictionary(x => x, Digest);
        var selection = RecoveryCatalog.Intersect([new(.75,5.75)],item.Track.Recorded);
        var copy = await RenderRecovery(exe, CloneSettings(), item, selection, Path.Combine(root, "Preview"));
        string output = await PublishRecovery(exe, copy, settings.OutputDirectory);
        await Backend.Verify(exe, output, 2.5);
        Check("Pause and pre-roll excluded, independent verified output", Digest(copy) == Digest(output) && hashes.All(k => Digest(k.Key) == k.Value));
        File.WriteAllText(journal, "{");
        Check("Damaged journal never implies permission for raw recovery", RecoveryCatalog.Read(folder).Recorded.Length == 0);
        string[] lines = File.ReadAllLines(csv);
        File.WriteAllLines(csv, lines.Where((l,i) => i != 2).Append("../part-00000002.mkv,2,3"));
        var gap = RecoveryCatalog.Read(folder);
        Check("Gap and unindexed part", gap.Gaps == 1 && gap.Loose.Length == 1 && gap.Seconds == 5);
        File.Move(csv, csv + ".backup");
        var loose = Tracks(RecoveryRoot, [], []).Where(x => x.Track.Session == session).ToArray();
        Check("Missing CSV yields individual entries", loose.Length == 6 && loose.All(x => x.Loose != null));
        var raw = await RenderRecovery(exe,CloneSettings(),loose[0],[],Path.Combine(root,"Raw"));
        await Backend.Verify(exe,raw,1);
        Check("Individual part recovery", hashes.Where(k => k.Key.EndsWith(".mkv")).All(k => Digest(k.Key) == k.Value));
        File.Move(csv + ".backup", csv);
        File.WriteAllLines(csv,lines);
        File.WriteAllText(journal, """{"SourceNames":["Test screen"],"ranges":[{"Label":"Capture-1","Ranges":[{"Start":0.5,"End":1.5}],"Open":3}]}""");
        moments.AddRange([.3,1.2,2.1]); SaveMoments([output]);
        var suggested = MomentWindows.Suggest(ReadMoments(output),2.5,.2,.2);
        Check("Three persisted markers and three clips", suggested.Length == 3);
        var info = await ShareExportJob.Probe(exe,output);
        var cuts = suggested.Select(x => new ReelCut(output,info,x.Start,x.End)).ToArray();
        var reel = await ReelExport.Write(exe,root,cuts,CancellationToken.None);
        await Backend.Verify(exe,reel,1.2);
        Check("Three clips joined without touching original",Digest(output) == Digest(copy));
        Check("Merge, sort and bound", MomentWindows.Suggest([2,1,4],4,1,1).SequenceEqual([new TimeRange(0,4)]));
        try { await ReelExport.Write(exe,root,cuts,new CancellationToken(true)); Check("Cancel",false); }
        catch (OperationCanceledException) { Check("No partial left after cancellation",!Directory.EnumerateFiles(root,"*.partial.mp4").Any()); }
        string replay = Path.Combine(settings.OutputDirectory, "FRAME Replay test.mp4");
        File.Copy(output,replay); File.Copy(output,Path.Combine(settings.OutputDirectory,".frame.partial.mp4"));
        File.Copy(output,Path.Combine(settings.QuickVideosDirectory,"Advanced.mp4"));
        string trimmed = Directory.CreateDirectory(ReplayFolders.TrimmedClips(settings.OutputDirectory)).FullName;
        File.Copy(output,Path.Combine(trimmed,"Short.mp4"));
        ShowPage(LibraryPage, "Your moments, collected.", "CAPTURE LIBRARY");
        await RefreshLibrary();
        Check("Trim included, Advanced and partial excluded", shown.Length == 3 && shown.Any(f => f.Source == "Trimmed"));
        IncludeAdvanced.IsChecked = true; await RefreshLibrary();
        Check("Advanced opt-in", shown.Length == 4 && shown.Any(f => f.Source == "Advanced"));
        var clip = shown.Single(f => f.Path == replay);
        UpdateMarks([clip],m => m with { Favorite = true, Tags = ["Highlight"], Color = 2 });
        chosen.UnionWith(shown); FavoritesOnly.IsChecked = true; RenderLibrary();
        Check("Selection limited to visible favorites", shown.Length == 1 && chosen.SetEquals([clip]));
        FavoritesOnly.IsChecked = false;
        string renamed = Path.Combine(settings.OutputDirectory,"Final round.mp4");
        RenameCapture(clip,renamed);
        marks.Clear(); collectionLoaded = false;
        await RefreshLibrary();
        var final = shown.Single(f => f.Path == renamed);
        Check("Persisted metadata follows rename", Mark(final)?.Favorite == true && final.Source == "Replay" && Mark(final)?.Color == 2);
        SearchBox.Text = "no match"; SearchBox.Text = "highlight"; await Task.Delay(250);
        Check("Debounced tag search", shown.Length == 1 && shown[0] == final);
        SearchBox.Clear(); await RefreshLibrary(false);
        SourceFilter.SelectedIndex = 3;
        Check("Advanced source filter", shown.Length == 1 && shown[0].Source == "Advanced");
        SourceFilter.SelectedIndex = 0;
        DurationFilter.SelectedIndex = 1; await RefreshLibrary(false);
        Check("Previously unknown durations indexed", shown.Length == 4, LibrarySummary.Text);
        DurationFilter.SelectedIndex = 0;
        LibraryFacets.Visibility = Visibility.Visible;
        await Task.Delay(1000); SaveRender(Path.Combine(data,"library.png"),.8);
        async Task Inspect()
        {
            await Task.Delay(650);
            var dialog = OwnedWindows.Cast<Window>().FirstOrDefault(x => x.Title.EndsWith("Recovery Center"));
            if (dialog == null) return;
            try
            {
                SaveElement((FrameworkElement)dialog.Content,Path.Combine(data,"recovery.png"),.85);
                var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;
                Check("Center defaults to safe mode", panel.Children.OfType<CheckBox>().Single().IsChecked == false && panel.Children.OfType<TextBlock>().Any(x => x.Text.Contains("Pauses excluded")));
            }
            finally { dialog.Close(); }
        }
        var inspect = Inspect(); ShowRecovery(); await inspect;
        CancelLibraryWork(); StopPreviews();
        Directory.CreateDirectory(CacheFolder);
        string marker = Path.Combine(CacheFolder,"keep.txt"), meta = MetaPath(final);
        File.WriteAllText(marker,"keep"); File.WriteAllText(meta,"{}");
        var key = ShareExportJob.CacheKey(final.Path,final.Bytes,final.Date.ToUniversalTime().Ticks);
        string timeline = Path.Combine(CacheFolder,key + "-tl6-0.jpg");
        File.WriteAllText(timeline,"image");
        using (File.Open(meta,FileMode.Open,FileAccess.Read,FileShare.None))
            Check("Locked cache item reported", await PruneCache([final]) > 0 && File.Exists(meta) && !File.Exists(timeline));
        await PruneCache(clear:true); await Task.Delay(400);
        Check("Cache clear preserves captures and unrelated files", !File.Exists(meta) && File.Exists(marker) && File.Exists(output) && CacheFiles().Length == 0);
        ShowPage(HomePage,"Capture","");
        var (target, motion) = TestSourceWindow("FRAME marker fixture",480,300);
        target.Show(); motion.Start();
        try
        {
            await Task.Delay(400);
            testSource = [TestTarget(target,"Marker fixture")];
            settings.DesktopAudio = settings.Microphone = false;
            settings.ReplaySeconds = 30; settings.AfterSeconds = 5;
            await Act(ToggleShadow); await Task.Delay(3200);
            double previous = engine.BufferedSeconds;
            await RequestSaveReplay();
            var delayed = await ShareExportJob.Probe(exe,latestFile!);
            Check("Real post-roll preserves before and after",Math.Abs(delayed.Duration-previous-5)<.5,new { previous, delayed.Duration });
            await Act(ToggleShadow);
            AudioPipe.SourceFactory = (kind,_) => new ExactToneSource(kind == AudioSourceKind.Desktop ? .15 : .04);
            settings.SeparateAudio = settings.DesktopAudio = settings.Microphone = true;
            await Act(ToggleRecord); await Task.Delay(1800); MarkMoment();
            await Act(engine.PauseResume); await Task.Delay(1000); MarkMoment();
            Check("No marker while paused",moments.Count == 1);
            await Act(engine.PauseResume); await Task.Delay(1300); MarkMoment();
            await Task.Delay(900); MarkMoment(); await Task.Delay(850);
            await Act(ToggleRecord);
            string recorded = latestFile!;
            var stems = await Backend.Run(Path.Combine(Path.GetDirectoryName(exe)!,"ffprobe.exe"),["-v","error","-select_streams","a","-show_entries","stream=channels:stream_tags=handler_name","-of","csv=p=0",recorded]);
            Check("Separate stereo tracks",stems.Code == 0 && stems.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length == 3,stems.Text);
            var stamps = ReadMoments(recorded);
            var manual = await ShareExportJob.Probe(exe,recorded);
            Check("Recognize stem order",await ReelExport.HasStems(exe,recorded));
            Check("Waveform generated", (await TrimWindow.WaveformImage(exe,recorded,CancellationToken.None))?.PixelWidth == 1600);
            var combined = await ReelExport.Write(exe,root,[new ReelCut(recorded,manual,.2,2.2),new ReelCut(output,info,.1,1.1)],CancellationToken.None,
                new ReelOptions(1,480,100,0,100,new PrivacyBox(0,0,50,50)));
            var combinedInfo = await ShareExportJob.Probe(exe,combined);
            Check("Two files, silence padding, maximum size and resolution",combinedInfo.HasAudio && combinedInfo.Height <= 480 && new FileInfo(combined).Length <= 1000000 && Math.Abs(combinedInfo.Duration-3)<.2, new FileInfo(combined).Length);
            var pixel = Path.Combine(root,"pixel.raw");
            var frame = await Backend.Run(exe,["-v","error","-ss","2.5","-i",combined,"-frames:v","1","-vf","crop=32:32:0:0,format=gray","-f","rawvideo",pixel]);
            Check("Privacy mask rendered black",frame.Code == 0 && File.ReadAllBytes(pixel) is { Length: 1024 } pixels && pixels.Max() < 6);
            var samples = Path.Combine(root,"mic.pcm");
            var pcm = await Backend.Run(exe,["-v","error","-ss","0.5","-t","0.6","-i",combined,"-map","0:a:0","-ac","1","-f","f32le",samples]);
            var buf = File.ReadAllBytes(samples);
            double rms = Math.Sqrt(Enumerable.Range(0,buf.Length/4).Average(i => Math.Pow(BitConverter.ToSingle(buf,i*4),2)));
            Check("Desktop muted, mic retained",pcm.Code == 0 && rms > .015 && rms < .06,rms);
            async Task CheckEditor()
            {
                await Task.Delay(250);
                var dialog = OwnedWindows.Cast<Window>().FirstOrDefault(x => x.Title.EndsWith("Highlights"));
                if (dialog == null) return;
                try
                {
                    var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;
                    var editor = panel.Children.OfType<StackPanel>().Single();
                    for (int n = 0; n < 150 && !editor.IsEnabled; n++) await Task.Delay(100);
                    editor.Children.OfType<Expander>().Single().IsExpanded = true; dialog.UpdateLayout();
                    SaveElement((FrameworkElement)dialog.Content, Path.Combine(data,"studio.png"),.8);
                    Check("Highlights editor shows selected sources",editor.Children.OfType<ListBox>().Single().Items.Count == 2);
                }
                finally { dialog.Close(); }
            }
            var checking = CheckEditor(); ShowStudio(this,[recorded,output]); await checking;
            Check("Manual markers survive real stop and exclude pause", stamps.Length == 3 && stamps[1]-stamps[0] < 2 && stamps[2] < manual.Duration,stamps);
        }
        finally { AudioPipe.SourceFactory = null; motion.Stop(); target.Close(); testSource = []; }
        ShowPage(LibraryPage,"Library","");
        var bulk = Directory.CreateDirectory(Path.Combine(root,"Bulk")).FullName;
        await Task.Run(() => { for (int i=0;i<10000;i++) File.WriteAllBytes(Path.Combine(bulk,$"Round {i:00000}." + (i%2==0 ? "mp4" : "png")), [1]); });
        settings.OutputDirectory = bulk; IncludeAdvanced.IsChecked = false;
        updatingFilters = true; SearchBox.Text = "Round 09999"; updatingFilters = false;
        var watch = Stopwatch.StartNew(); await RefreshLibrary();
        Check("10,000 mixed entries", catalog?.Length == 10000 && shown.Length == 1, watch.ElapsedMilliseconds);
        var initial = catalog;
        updatingFilters = true; SearchBox.Text = "Round 098"; updatingFilters = false;
        watch.Restart(); await RefreshLibrary(false); UpdateLayout(); watch.Stop();
        Check("Warm query plus layout under 200 ms", watch.ElapsedMilliseconds < 200 && shown.Length == 50 && initial == catalog && MoreButton.Visibility == Visibility.Visible, watch.ElapsedMilliseconds);
        StopPreviews();
    }
}
