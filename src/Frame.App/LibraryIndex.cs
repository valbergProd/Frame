using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Frame.App;

public partial class MainWindow
{
    sealed record ClipMark(long Ticks, long Bytes, string Source, bool Favorite, string[] Tags, int Color, double[]? Moments = null);
    sealed record CollectionData(bool Advanced, Dictionary<string, ClipMark> Marks);
    Dictionary<string, ClipMark> marks = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, double> durations = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<CaptureFile> chosen = [];
    CaptureFile[]? catalog;
    CaptureFile[] shown = [];
    bool updatingFilters, collectionLoaded, readOnlyCollection;
    CancellationTokenSource? libraryWork;
    string CollectionPath => Path.Combine(data, "library.json");

    ClipMark? Mark(CaptureFile f) => marks.TryGetValue(f.Path, out var m) && m.Ticks == f.Date.ToUniversalTime().Ticks && m.Bytes == f.Bytes ? m : null;
    void LoadCollection()
    {
        if (collectionLoaded) return;
        collectionLoaded = true;
        try
        {
            if (!File.Exists(CollectionPath)) return;
            var saved = JsonSerializer.Deserialize<CollectionData>(File.ReadAllText(CollectionPath));
            if (saved?.Marks == null || saved.Marks.Values.Any(m => m?.Tags == null || m.Tags.Any(string.IsNullOrWhiteSpace) || m.Color is < 0 or > 3))
                throw new InvalidDataException();
            marks = new(saved.Marks, StringComparer.OrdinalIgnoreCase);
            IncludeAdvanced.IsChecked = saved.Advanced;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        { readOnlyCollection = true; Notify("Cannot read library.json. Favorites and tags are read-only."); }
    }
    bool StoreCollection(Action<Dictionary<string,ClipMark>> change)
    {
        try
        {
            if (readOnlyCollection) throw new IOException("Check library.json before editing.");
            var next = new Dictionary<string,ClipMark>(marks, marks.Comparer);
            change(next);
            string tmp = CollectionPath + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(new CollectionData(IncludeAdvanced.IsChecked == true, next)));
                File.Move(tmp, CollectionPath, true);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            marks = next;
            return true;
        }
        catch (Exception ex) { Notify("Library changes could not be saved. " + ex.Message); return false; }
    }
    void CancelLibraryWork()
    {
        libraryVersion++;
        libraryWork?.Cancel(); libraryWork?.Dispose(); libraryWork = null;
    }
    void SearchChanged(object sender, TextChangedEventArgs e) => FilterLibrary(true);
    void LibraryChanged(object sender, SelectionChangedEventArgs e) => FilterLibrary();
    void LibraryToggle(object sender, RoutedEventArgs e) => FilterLibrary();
    void FilterLibrary(bool debounce = false)
    {
        if (!loaded || updatingFilters) return;
        libraryLimit = 50;
        _ = RefreshLibrary(false, debounce);
    }
    void AdvancedToggle(object sender, RoutedEventArgs e) { StoreCollection(_ => { }); libraryLimit = 50; _ = RefreshLibrary(); }
    void RescanClick(object sender, RoutedEventArgs e) => _ = RefreshLibrary();
    void ToggleFilters(object sender, RoutedEventArgs e) => LibraryFacets.Visibility = LibraryFacets.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    void MoreClick(object sender, RoutedEventArgs e) { libraryLimit += 50; _ = RefreshLibrary(false); }
    void ResetFilters(object sender, RoutedEventArgs e)
    {
        updatingFilters = true;
        SearchBox.Clear(); FavoritesOnly.IsChecked = false;
        foreach (var combo in new[] { LibrarySort, LibraryFilter, SourceFilter, DateFilter, DurationFilter, TagFilter, GameFilter }) combo.SelectedIndex = 0;
        updatingFilters = false; FilterLibrary();
    }
    static CaptureFile[] ScanLibrary(string output, string[] advanced, CancellationToken token, List<string> skipped)
    {
        var files = new Dictionary<string,CaptureFile>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new[] { output }.Concat(advanced).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                bool extra = root != output;
                if (!Directory.Exists(root)) continue;
                if (!RecoveryCatalog.Regular(root)) { skipped.Add(root); continue; }
                foreach (var path in extra ? Directory.EnumerateFiles(root) : ReplayFolders.LibraryFiles(root))
                {
                    token.ThrowIfCancellationRequested();
                    var f = new FileInfo(path);
                    bool image = f.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase);
                    if ((!image && !f.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)) || f.Name.Contains(".partial.", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (!f.Exists || f.Length == 0 || f.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        string game = extra || string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), f.DirectoryName, StringComparison.OrdinalIgnoreCase) ? "" : f.Directory!.Name;
                        string source = extra ? "Advanced" : game == ReplayFolders.TrimmedFolder ? "Trimmed" :
                            f.Name.Contains("Replay", StringComparison.OrdinalIgnoreCase) ? "Replay" :
                            f.Name.Contains("Recovered", StringComparison.OrdinalIgnoreCase) ? "Recovered" :
                            f.Name.Contains("Recording", StringComparison.OrdinalIgnoreCase) ? "Manual" : "Other";
                        files.TryAdd(f.FullName, new(f.FullName, f.Name, f.Length, f.LastWriteTime, image, source, source == "Trimmed" ? "" : game));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(path); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(root); }
        }
        return files.Values.OrderByDescending(f => f.Date).ToArray();
    }
    void PopulateFilters()
    {
        void Options(ComboBox box, string all, IEnumerable<string> items)
        {
            string? old = box.SelectedIndex > 0 ? box.SelectedItem as string : null;
            box.ItemsSource = items.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).Prepend(all).ToArray();
            box.SelectedIndex = old == null ? 0 : Math.Max(0, box.Items.IndexOf(old));
        }
        updatingFilters = true;
        try
        {
            Options(GameFilter, "All games", catalog!.Select(f => f.Game));
            Options(TagFilter, "All tags", catalog!.SelectMany(f => Mark(f)?.Tags ?? []));
        }
        finally { updatingFilters = false; }
    }
    int skippedCount;
    async Task RefreshLibrary(bool scan = true, bool debounce = false)
    {
        CancelLibraryWork();
        if (scan) catalog = null;
        if (LibraryPage.Visibility != Visibility.Visible) return;
        LoadCollection();
        libraryWork = new();
        var token = libraryWork.Token;
        try
        {
            if (debounce) await Task.Delay(120, token);
            if (catalog == null)
            {
                StopPreviews();
                string output = settings.OutputDirectory;
                string[] advanced = IncludeAdvanced.IsChecked == true ? [settings.QuickVideosDirectory, settings.EffectiveQuickStills] : [];
                LibrarySummary.Text = "Reading capture folders…";
                var skipped = new List<string>();
                var files = await Task.Run(() => ScanLibrary(output, advanced, token, skipped), token);
                token.ThrowIfCancellationRequested();
                durations.Clear();
                catalog = files.Select(f => Mark(f) is { } m ? f with { Source = m.Source } : f).ToArray();
                skippedCount = skipped.Count;
                PopulateFilters();
                _ = PruneCache();
            }
            bool index = DurationFilter.SelectedIndex > 0 || LibrarySort.SelectedIndex == 3;
            RenderLibrary();
            if (!index) return;
            var videos = catalog.Where(f => !f.Image && !durations.ContainsKey(f.Path)).ToArray();
            var cached = await Task.Run(() =>
            {
                var found = new Dictionary<string,double>();
                foreach (var f in videos)
                {
                    token.ThrowIfCancellationRequested();
                    if (CachedDuration(f) is double d && double.IsFinite(d) && d > 0) found[f.Path] = d;
                }
                return found;
            }, token);
            token.ThrowIfCancellationRequested();
            foreach (var item in cached) durations[item.Key] = item.Value;
            RenderLibrary();
            int count = 0;
            foreach (var f in videos)
            {
                token.ThrowIfCancellationRequested();
                if (!PreviewsAllowed || !ready) break;
                if (durations.ContainsKey(f.Path)) continue;
                await LoadDetails(f, new TextBlock(), token);
                token.ThrowIfCancellationRequested();
                if (++count % 25 == 0) RenderLibrary();
            }
            if (!token.IsCancellationRequested) RenderLibrary();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) LibrarySummary.Text = "Could not load library. " + ex.Message; }
    }
    CaptureFile[] QueryLibrary()
    {
        string search = SearchBox.Text.Trim();
        int type = LibraryFilter.SelectedIndex, date = DateFilter.SelectedIndex, length = DurationFilter.SelectedIndex;
        string? game = GameFilter.SelectedIndex > 0 ? GameFilter.SelectedItem as string : null;
        string? tag = TagFilter.SelectedIndex > 0 ? TagFilter.SelectedItem as string : null;
        string? source = SourceFilter.SelectedIndex > 0 ? (SourceFilter.SelectedItem as ComboBoxItem)?.Content as string : null;
        bool favorites = FavoritesOnly.IsChecked == true;
        var today = DateTime.Today;
        bool Matches(CaptureFile f)
        {
            if (type == 1 && f.Image || type == 2 && !f.Image || game != null && f.Game != game || source != null && source != f.Source) return false;
            int age = (today - f.Date.Date).Days;
            if (date == 1 && age != 0 || date == 2 && age >= 7 || date == 3 && age >= 30 || date == 4 && age < 30) return false;
            var mark = Mark(f);
            if (favorites && mark?.Favorite != true || tag != null && mark?.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase) != true) return false;
            if (search.Length > 0 && !f.Name.Contains(search, StringComparison.OrdinalIgnoreCase) && !f.Game.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                mark?.Tags.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)) != true) return false;
            if (length == 0) return true;
            if (f.Image) return false;
            if (!durations.TryGetValue(f.Path, out double d)) return length == 4;
            return length switch { 1 => d < 60, 2 => d >= 60 && d < 300, 3 => d >= 300, _ => false };
        }
        var view = catalog!.Where(Matches);
        return (LibrarySort.SelectedIndex switch
        {
            1 => view.OrderBy(f => f.Date), 2 => view.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase),
            3 => view.OrderByDescending(f => durations.GetValueOrDefault(f.Path, -1)), 4 => view.OrderByDescending(f => f.Bytes), _ => view
        }).ToArray();
    }
    void RenderLibrary()
    {
        if (catalog == null) return;
        var matches = QueryLibrary();
        shown = matches.Take(libraryLimit).ToArray();
        chosen.IntersectWith(shown);
        StopPreviews(); LibraryList.Children.Clear();
        foreach (var f in shown) LibraryList.Children.Add(FileRow(f));
        if (shown.Length == 0) LibraryList.Children.Add(new TextBlock { Text = catalog.Length == 0 ? "Your saved captures will appear here." : "Nothing matches. Try Reset or change your search." });
        MoreButton.Visibility = matches.Length > shown.Length ? Visibility.Visible : Visibility.Collapsed;
        int unknown = catalog.Count(f => !f.Image && !durations.ContainsKey(f.Path));
        LibrarySummary.Text = $"{shown.Length} shown  ·  {matches.Length} matches  ·  {catalog.Length} captures  ·  {catalog.Sum(f => f.Bytes) / 1048576d:N1} MB" +
            (unknown > 0 && (DurationFilter.SelectedIndex > 0 || LibrarySort.SelectedIndex == 3) ? $"  ·  {unknown} durations unknown" : "") +
            (skippedCount > 0 ? $"  ·  {skippedCount} inaccessible" : "");
        UpdateBatch();
    }
}
