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

        // One look at the entry, so a directory made between two looks (another filer making
        // the directory of the asks) never reads as a link: the attributes of a missing entry
        // are -1, every flag, so they are never mixed with a later look that finds it there.
        FileAttributes attributes;
        try
        {
            attributes = info.Attributes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An entry that cannot be looked at is no link, as before.
            return false;
        }

        return attributes != (FileAttributes)(-1) && attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    // The bytes of the regular file at the path, looked at and never opened; null when nothing
    // stands there. A directory, a link, or an entry that shows no size (a FIFO, a socket or a
    // device: .NET never tells their kind, and their open could wait) throws: it is never read.
    // With allowEmpty such an entry gives 0 instead, for a caller that never opens it.
    internal static long? RegularLength(string path, bool allowEmpty = false)
    {
        FileInfo info = new(path);
        if (info.LinkTarget is not null || Directory.Exists(path))
        {
            throw new IOException("no regular file stands at the path");
        }

        if (!info.Exists)
        {
            return null;
        }

        return info.Length > 0 || allowEmpty ? info.Length : throw new IOException("no regular file stands at the path");
    }

    // Throws when a link (dangling or not), a reparse point or a directory stands at the path a
    // file is renamed to; anything else passes here. This is no full "regular file" test: on Unix
    // .NET never sets FileAttributes.Device, so a FIFO, socket or device node passes. The real
    // guard for any entry that is no link is the rename without overwrite that follows (MoveFileEx
    // without MOVEFILE_REPLACE_EXISTING on Windows, link(2) failing with EEXIST on Unix), which
    // refuses whatever stands there. The look never follows a link: FileSystemInfo.LinkTarget reads
    // the link itself and is non-null for a dangling one too, where File.Exists is false on Windows
    // (a dangling link names no file there) and FileMode.CreateNew (CreateFileW CREATE_NEW) follows
    // the reparse point and makes its target. On Unix CreateNew is O_CREAT|O_EXCL, which fails on
    // any link: this check keeps both systems the same.
    internal static void RefuseLinkOrOther(string path)
    {
        const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
        FileInfo info = new(path);
        if (info.LinkTarget is not null)
        {
            throw new IOException("a link stands where the file goes");
        }

        // One look at the entry, so a directory made between two looks is never refused as
        // "no regular file" on the stale look of a missing entry: the attributes of a missing
        // entry are -1, every flag, and mean nothing stands there.
        FileAttributes attributes;
        try
        {
            attributes = info.Attributes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An entry that cannot be looked at passed here before too; the rename without
            // overwrite that follows refuses whatever stands there.
            return;
        }

        if (attributes == (FileAttributes)(-1) || (attributes & NotRegular) is FileAttributes.None)
        {
            return;
        }

        throw new IOException("no regular file stands where the file goes");
    }
}
