using D = System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Frame.App;

public static class Screenshot
{
    public static D.Bitmap Grab(Box bounds)
    {
        var bmp = new D.Bitmap(bounds.Width, bounds.Height, D.Imaging.PixelFormat.Format32bppArgb);
        try { using var g = D.Graphics.FromImage(bmp); g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, new D.Size(bounds.Width, bounds.Height), D.CopyPixelOperation.SourceCopy); return bmp; }
        catch { bmp.Dispose(); throw; }
    }
    public static BitmapSource Source(D.Bitmap bitmap)
    {
        using var stream = new MemoryStream(); bitmap.Save(stream, D.Imaging.ImageFormat.Png); stream.Position = 0;
        var source = new BitmapImage(); source.BeginInit(); source.CacheOption = BitmapCacheOption.OnLoad; source.StreamSource = stream; source.EndInit(); source.Freeze(); return source;
    }
    /// <summary>Quick capture (from FRAME Advanced Capture 0.2.1): shows the selection overlay at once; <paramref name="late"/> (the slow accessibility lookup) is added when ready. Null when cancelled.</summary>
    public static Box? Select(Task<Candidate[]>? late = null)
    {
        using var overlay = new SelectionOverlay([]);
        overlay.Shown += async (_, _) =>
        {
            if (late == null) return;
            try { var found = await late.WaitAsync(TimeSpan.FromSeconds(3)); if (!overlay.IsDisposed) overlay.SetAccessible(found); } catch (Exception e) when (e is TimeoutException or AggregateException or InvalidOperationException) { }
        };
        return overlay.ShowDialog() == System.Windows.Forms.DialogResult.OK ? overlay.Selection : null;
    }
    public static async Task<(string Path, bool Copied)> Save(Box bounds, string directory, bool clipboard = true)
    {
        using var bmp = Grab(bounds); string path = Files.Reserve(directory, "Screenshot", "png");
        try { using var stream = File.Open(path, FileMode.Truncate); bmp.Save(stream, D.Imaging.ImageFormat.Png); stream.Flush(true); }
        catch { File.Delete(path); throw; }
        if (!clipboard) return (path, false);
        try
        {
            var image = Source(bmp);
            await CopyWithRetry(() => System.Windows.Clipboard.SetImage(image));
            return (path, true);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or InvalidOperationException or IOException)
        {
            DiagnosticLog.Warning("screenshot", "Saved, but clipboard copy failed", e);
            return (path, false);
        }
    }
    internal static async Task CopyWithRetry(Action copy)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { copy(); return; }
            catch (System.Runtime.InteropServices.COMException) when (attempt < 5) { await Task.Delay(60); }
        }
    }
}

public sealed class AnnotationWindow : Window
{
    readonly InkCanvas canvas;
    readonly BitmapImage original;
    readonly string path;
    public AnnotationWindow(string path)
    {
        this.path = path; Title = "FRAME · Annotate"; Width = 1000; Height = 720; Background = (Brush)Application.Current.Resources["Background"];
        original = new(); original.BeginInit(); original.CacheOption = BitmapCacheOption.OnLoad; original.UriSource = new Uri(path); original.EndInit();
        var root = new DockPanel { Margin = new Thickness(20) }; var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) }; DockPanel.SetDock(actions, Dock.Top); root.Children.Add(actions);
        canvas = new InkCanvas { Width = original.PixelWidth, Height = original.PixelHeight, Background = new ImageBrush(original), DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Cyan, Width = 5, Height = 5 } };
        void Button(string title, Action action) { var b = new Button { Content = title, Margin = new Thickness(0, 0, 10, 0) }; b.Click += (_, _) => action(); actions.Children.Add(b); }
        Button("Pen", () => { canvas.EditingMode = InkCanvasEditingMode.Ink; canvas.DefaultDrawingAttributes.IsHighlighter = false; canvas.DefaultDrawingAttributes.Width = canvas.DefaultDrawingAttributes.Height = 5; }); Button("Highlighter", () => { canvas.EditingMode = InkCanvasEditingMode.Ink; canvas.DefaultDrawingAttributes.IsHighlighter = true; canvas.DefaultDrawingAttributes.Width = canvas.DefaultDrawingAttributes.Height = 22; });
        Button("Eraser", () => canvas.EditingMode = InkCanvasEditingMode.EraseByStroke); Button("Undo", () => { if (canvas.Strokes.Count > 0) canvas.Strokes.RemoveAt(canvas.Strokes.Count - 1); });
        Button("Save a copy", Save); Button("Copy", () => Clipboard.SetImage(Render()));
        root.Children.Add(new Viewbox { Child = canvas, Stretch = Stretch.Uniform }); Content = root;
    }
    RenderTargetBitmap Render() { var result = new RenderTargetBitmap(original.PixelWidth, original.PixelHeight, 96, 96, PixelFormats.Pbgra32); result.Render(canvas); return result; }
    void Save() { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Render())); var output = Files.Reserve(Path.GetDirectoryName(path)!, "Annotated", "png"); using var f = File.Open(output, FileMode.Truncate); encoder.Save(f); Title = "FRAME · Copy saved"; }
}
