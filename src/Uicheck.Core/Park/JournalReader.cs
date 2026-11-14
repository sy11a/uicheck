using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Park;

/// <summary>
/// The reader of a journal (decision 0002 B8): one line of JSON per command, read strictly.
/// The reader only reads: the file is opened for reading and shared with a host that may
/// still append to it. A journal that does not load gives one line, and that line never
/// carries the text of the journal.
/// </summary>
public static class JournalReader
{
    /// <summary>
    /// The number of bytes a journal may hold.
    /// </summary>
    public const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// The number of bytes a line of a journal may hold, its end of line aside.
    /// </summary>
    public const int MaxLineBytes = 64 * 1024;

    /// <summary>
    /// The number of lines a journal may hold.
    /// </summary>
    public const int MaxLines = 2000;

    // The size of one read of the file.
    private const int ChunkBytes = 64 * 1024;

    /// <summary>
    /// Reads the steps of a journal.
    /// </summary>
    /// <param name="path">The path of the journal.</param>
    /// <returns>The steps, or the line that says why the journal did not load.</returns>
    public static JournalResult Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        byte[]? bytes;
        try
        {
            if (!IsRegularFile(path, out long length))
            {
                return NoJournal(path);
            }

            // A pipe or a device shows no size: such a path is never opened, so that the open
            // never waits on a pipe. An empty journal holds no step either.
            bytes = length is 0 ? [] : ReadLimited(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return NoJournal(path);
        }

        return bytes is null ? TooLarge() : Parse(bytes);
    }

    // The answer of a journal that is not there or is no regular file.
    private static JournalResult NoJournal(string path) =>
        JournalResult.Failed("no journal: " + PageText.LocalPath(System.IO.Path.GetFileName(path)));

    // Tells whether the path is a regular file, looked at before it is opened: there, not a
    // directory, not a link or another reparse point. The size comes out with it.
    private static bool IsRegularFile(string path, out long length)
    {
        length = 0;
        if (path.Length is 0)
        {
            return false;
        }

        FileInfo info = new(path);
        if (info.LinkTarget is not null || !info.Exists ||
            info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            info.Attributes.HasFlag(FileAttributes.Directory))
        {
            return false;
        }

        length = info.Length;
        return true;
    }

    // The bytes of the file, read from the opened stream up to the limit: null when the
    // file holds more.
    private static byte[]? ReadLimited(string path)
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite,
        };

        using FileStream stream = new(path, options);
        using MemoryStream memory = new();
        byte[] chunk = new byte[ChunkBytes];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            memory.Write(chunk, 0, read);
            if (memory.Length > MaxBytes)
            {
                return null;
            }
        }

        return memory.ToArray();
    }

    // The steps of the bytes of the journal: one step per line, an empty last line aside.
    private static JournalResult Parse(byte[] bytes)
    {
        List<ParkStep> steps = [];
        ReadOnlyMemory<byte> rest = bytes;
        int number = 0;
        while (!rest.IsEmpty)
        {
            number++;
            if (number > MaxLines)
            {
                return TooLarge();
            }

            int end = rest.Span.IndexOf((byte)'\n');
            ReadOnlyMemory<byte> line = end < 0 ? rest : rest[..end];
            rest = end < 0 ? ReadOnlyMemory<byte>.Empty : rest[(end + 1)..];

            ParkStep? step = line.Length > MaxLineBytes ? null : JournalLine.Parse(line, number);
            if (step is null)
            {
                return BadLine(number);
            }

            steps.Add(step);
        }

        return JournalResult.Loaded(steps);
    }

    // The answer of a journal over its limits.
    private static JournalResult TooLarge() => JournalResult.Failed("bad journal: too large");

    // The answer of a line that is not a line of the journal.
    private static JournalResult BadLine(int number) =>
        JournalResult.Failed(string.Create(CultureInfo.InvariantCulture, $"bad journal: line {number}"));
}
