using System.IO;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using D = System.Drawing;

namespace Frame.App;

/// <summary>
/// Reads the text in a picture with the OCR engine that is built into Windows (Windows.Media.Ocr: offline, nothing is sent anywhere). It works on anything that is on the
/// screen: ordinary text, text in images, a paused or playing video frame. The language is the first one of the user's Windows display languages that has OCR installed
/// (English is part of every Windows); a small area is enlarged 1.5 times first, which reads small UI text best.
/// </summary>
static class TextCapture
{
    /// <summary>The OCR language in use, or null when Windows has no OCR language installed.</summary>
    public static string? Language => Engine()?.RecognizerLanguage.DisplayName;

    static OcrEngine? engine;
    static OcrEngine? Engine() => engine ??= OcrEngine.TryCreateFromUserProfileLanguages() ?? (OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } any ? OcrEngine.TryCreateFromLanguage(any) : null);

    /// <summary>The text in the picture, one line per text line (empty when there is none). Throws InvalidOperationException when Windows has no OCR language.</summary>
    public static async Task<string> Read(D.Bitmap picture)
    {
        var ocr = Engine() ?? throw new InvalidOperationException("Windows has no text recognition language installed. Add a language with \"Optical character recognition\" in Windows Settings › Time & language › Language.");
        // Small text is read better when it is somewhat larger (1.5 x read every word of 14 px UI text; 2-3 x merged words); the engine accepts at most MaxImageDimension pixels per side.
        double scale = Math.Clamp(Math.Min(1.5, 1600.0 / Math.Max(picture.Width, picture.Height)), 1, 1.5);
        scale = Math.Min(scale, OcrEngine.MaxImageDimension / (double)Math.Max(picture.Width, picture.Height));
        using var sized = scale > 1.05 ? Resize(picture, scale) : null;
        var source = sized ?? picture;
        using var png = new MemoryStream(); source.Save(png, D.Imaging.ImageFormat.Png); png.Position = 0;
        var decoder = await BitmapDecoder.CreateAsync(png.AsRandomAccessStream());
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await ocr.RecognizeAsync(bitmap);
        return Join(result.Lines.Select(l => l.Words.Select(w => w.Text)), ocr.RecognizerLanguage.LanguageTag);
    }

    /// <summary>Lines of words as text: words joined by spaces (no spaces for Chinese and Japanese, which do not use them), lines by line breaks.</summary>
    internal static string Join(IEnumerable<IEnumerable<string>> lines, string languageTag)
    {
        string space = languageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || languageTag.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "" : " ";
        return string.Join(Environment.NewLine, lines.Select(words => string.Join(space, words)).Where(l => l.Length > 0));
    }

    static D.Bitmap Resize(D.Bitmap picture, double scale)
    {
        var bigger = new D.Bitmap(Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)), D.Imaging.PixelFormat.Format32bppArgb);
        using var g = D.Graphics.FromImage(bigger);
        g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = D.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(picture, 0, 0, bigger.Width, bigger.Height);
        return bigger;
    }
}
