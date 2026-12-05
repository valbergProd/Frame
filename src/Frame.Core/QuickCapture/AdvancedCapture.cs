// Ported from FRAME Advanced Capture 0.2.1 (src/AdvancedCapture.Core/AdvancedCapture.cs); namespace changed only.

namespace Frame.Core;

public static class AdvancedStorage
{
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FRAME", "Advanced"); // Advanced 0.2.1 Product.DefaultCaptureFolder (the old default; FRAME has no Product class)

    /// <summary>Syntax-only check. Returns a user-readable problem, or null when the path is acceptable.</summary>
    public static string? Validate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Choose a destination folder for Advanced Capture.";
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "The folder path contains characters Windows does not allow.";
        if (!Path.IsPathFullyQualified(path)) return "Choose an absolute folder path.";
        return null;
    }

    /// <summary>Creates the folder when missing and proves it is writable with a temporary file. Returns a user-readable problem, or null.</summary>
    public static string? Probe(string? path)
    {
        var problem = Validate(path);
        if (problem != null) return problem;
        try
        {
            Directory.CreateDirectory(path!);
            string probe = Path.Combine(path!, ".frame-write-test-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return null;
        }
        catch (UnauthorizedAccessException) { return "FRAME cannot write to this folder. Choose another location or check its permissions."; }
        catch (DirectoryNotFoundException) { return "The folder or its drive is not available."; }
        catch (PathTooLongException) { return "The folder path is too long."; }
        catch (NotSupportedException) { return "This folder path is not supported."; }
        catch (ArgumentException) { return "This folder path is not valid."; }
        catch (IOException e) { return "The folder cannot be used: " + e.Message; }
    }
}
