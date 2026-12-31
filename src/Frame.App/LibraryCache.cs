using System.Text.RegularExpressions;
using System.Windows;

namespace Frame.App;

public partial class MainWindow
{
    static readonly Regex CacheEntry = new(@"^(?:[A-F0-9]{24}\.(?:png|json)|[A-F0-9]{24}-share\.jpg|[A-F0-9]{20}-(?:tl\d+-\d+|share-[A-F0-9]{12})\.jpg)$", RegexOptions.IgnoreCase);
    string CacheFolder => Path.Combine(data, "Thumbnails");
    FileInfo[] CacheFiles()
    {
        var dir = new DirectoryInfo(CacheFolder);
        return !dir.Exists || !RecoveryCatalog.Regular(dir.FullName) ? [] :
            dir.GetFiles().Where(f => CacheEntry.IsMatch(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToArray();
    }
    static async Task WriteMetadata(string path, string json, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(tmp, json, token);
            token.ThrowIfCancellationRequested();
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    Task<int> PruneCache(IEnumerable<CaptureFile>? removed = null, bool clear = false) => Task.Run(() =>
    {
        int errors = 0;
        try
        {
            var keys = removed?.SelectMany(f => new[] { PreviewKey(f), ShareExportJob.CacheKey(f.Path, f.Bytes, f.Date.ToUniversalTime().Ticks) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
            long bytes = 0; int kept = 0;
            foreach (var file in CacheFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                if (!clear && keys?.Contains(file.Name.Split('-','.')[0]) != true && kept < 3000 && bytes + file.Length <= 256L * 1048576)
                { bytes += file.Length; kept++; continue; }
                try { file.Delete(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors++; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors++; }
        return errors;
    });
    void LibraryStorageClick(object sender, RoutedEventArgs e)
    {
        var dialog = CaptureDialog("Library storage", out var panel);
        Detail(panel, "Saved captures", true);
        foreach (var group in (catalog ?? []).GroupBy(f => f.Source))
            Detail(panel, $"{group.Key}   ·   {group.Count()} files   ·   {group.Sum(f => f.Bytes)/1048576d:N1} MB");
        Detail(panel, "Preview cache", true);
        var size = Detail(panel, "Calculating…");
        Detail(panel, "FRAME keeps up to 256 MB or 3,000 preview files. Clearing removes thumbnails and video details only. They rebuild on the next refresh.");
        async Task Measure()
        {
            try { var files = await Task.Run(CacheFiles); size.Text = $"{files.Length} files   ·   {files.Sum(f => f.Length)/1048576d:N1} MB"; }
            catch (Exception ex) { size.Text = ex.Message; }
        }
        var clear = ActionButton("Clear preview cache", () => { });
        clear.Click += async (_,_) =>
        {
            if (ShareExportJob.Busy) { size.Text = "Finish exporting first."; return; }
            if (!QuietDialog.Confirm(dialog, "Clear preview cache?", "Your captures, tags and favorites are preserved.", "Clear cache")) return;
            clear.IsEnabled = false;
            CancelLibraryWork(); StopPreviews();
            int errors = await PruneCache(clear:true);
            durations.Clear(); await Measure();
            if (errors > 0) size.Text += "   ·   Some files were busy. Try again later.";
            clear.IsEnabled = true;
        };
        panel.Children.Add(clear);
        panel.Children.Add(ActionButton("Close", dialog.Close));
        _ = Measure(); dialog.ShowDialog();
    }
}
