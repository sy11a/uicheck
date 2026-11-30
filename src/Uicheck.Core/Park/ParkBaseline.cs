namespace Uicheck.Core.Park;

// The baseline picture of a marked shot step: the picture the journal names is copied
// beside the test only when it is a regular file inside the out directory of the state, no
// larger than 32 MB. Anything else gives no baseline: the first run of the test writes one.
internal static class ParkBaseline
{
    // The largest picture that is copied.
    private const long MaxBytes = 32L * 1024 * 1024;

    // The extension of a picture of the shot command.
    private const string Extension = ".png";

    // The path of the picture a shot answer names: "<path> <w>x<h> tokens=<n>". Null when
    // the answer names no picture.
    internal static string? PicturePath(string answer)
    {
        int tokens = answer.LastIndexOf(" tokens=", StringComparison.Ordinal);
        if (tokens <= 0)
        {
            return null;
        }

        int size = answer.LastIndexOf(' ', tokens - 1);
        if (size <= 0)
        {
            return null;
        }

        string path = answer[..size];
        return path.EndsWith(Extension, StringComparison.Ordinal) ? path : null;
    }

    // Copies the picture to the target, made new; false when no baseline was written.
    internal static bool Copy(string? source, string outDirectory, string target)
    {
        if (source is null || !Path.IsPathFullyQualified(source))
        {
            return false;
        }

        try
        {
            return CopyInside(Path.GetFullPath(source), Path.GetFullPath(outDirectory), target);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The picture cannot be read or the target is taken: no baseline.
            return false;
        }
    }

    // The copy of a picture whose whole path is known.
    private static bool CopyInside(string source, string outDirectory, string target)
    {
        string root = Path.TrimEndingDirectorySeparator(outDirectory);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!source.StartsWith(root + Path.DirectorySeparatorChar, comparison) || HasLink(source, root))
        {
            return false;
        }

        // A pipe, a socket or a device has no size: only a regular file with bytes in it
        // is opened, so that the open never waits on a pipe.
        FileInfo info = new(source);
        if (!info.Exists || info.Length is <= 0 or > MaxBytes)
        {
            return false;
        }

        using FileStream input = new(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > MaxBytes)
        {
            return false;
        }

        using FileStream output = new(target, ParkFile.CreateNewOptions());
        input.CopyTo(output);
        return true;
    }

    // Tells whether the picture or a directory between it and the out directory, the out
    // directory itself included, is a link.
    private static bool HasLink(string source, string root)
    {
        string? path = source;
        while (path is not null && path.Length >= root.Length)
        {
            if (ParkFile.IsLink(path))
            {
                return true;
            }

            path = Path.GetDirectoryName(path);
        }

        return false;
    }
}
