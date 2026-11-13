using System.Text;

namespace Uicheck.Core.Park;

/// <summary>
/// The files the park and the helpers of a parked test write: always made new (never an
/// overwrite, no check-then-write race, never through a link), for the user alone on Unix,
/// UTF-8 without a byte order mark.
/// </summary>
public static class ParkFile
{
    // The UTF-8 of a parked test: no byte order mark.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// The options of a file made new for the user alone: the open fails when anything of
    /// the name is there, a link included.
    /// </summary>
    /// <returns>The options of the stream.</returns>
    public static FileStreamOptions CreateNewOptions()
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    // Writes the text to a new file; false when the file is there already.
    internal static bool TryWriteNew(string path, string text)
    {
        try
        {
            using FileStream stream = new(path, CreateNewOptions());
            stream.Write(_utf8.GetBytes(text));
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another file of the name came first: it is never overwritten.
            return false;
        }
    }

    /// <summary>
    /// Tells whether the path is a symbolic link or another reparse point; the look does
    /// not follow it.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when the path is a link.</returns>
    public static bool IsLink(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        FileInfo info = new(path);
        if (info.LinkTarget is not null)
        {
            return true;
        }

        if (!info.Exists && !Directory.Exists(path))
        {
            return false;
        }

        return info.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }
}
