using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Park;

/// <summary>
/// The reader of a journal: one line of JSON per command, read strictly.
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

    /// <summary>
    /// Reads the steps of the span of marks of a journal, one line at a time: the steps of
    /// the span alone are held, never the whole journal. The caps and the refusals are the
    /// ones of <see cref="Read"/>: the file, every line of it and the whole journal are
    /// counted as the whole read counts them, so a journal over its limits does not load,
    /// and a line that is not a line of the journal ends the read with the number of that
    /// line. A boundary that is null leaves its side of the span open.
    /// </summary>
    /// <param name="path">The path of the journal.</param>
    /// <param name="fromMark">The least mark of the span; null for the first line.</param>
    /// <param name="toMark">The greatest mark of the span; null for the last line.</param>
    /// <returns>The steps of the span, or the line that says why the journal did not load.</returns>
    public static JournalResult ReadSpan(string path, int? fromMark, int? toMark)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            if (!IsRegularFile(path, out long length))
            {
                return NoJournal(path);
            }

            // An empty journal holds no step either.
            if (length is 0)
            {
                return JournalResult.Loaded([]);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return NoJournal(path);
        }

        try
        {
            return SpanRead.Read(path, fromMark, toMark);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return NoJournal(path);
        }
    }

    // One read of the span of a journal: the file, opened for reading and shared with a
    // host that may still append to it, is read one chunk at a time, and only the steps of
    // the span are held. The file and every line of it are counted whatever the span keeps,
    // so the caps of the whole read hold.
    private sealed class SpanRead(int? fromMark, int? toMark)
    {
        private readonly List<ParkStep> _steps = [];
        private readonly List<byte> _line = [];
        private readonly int? _fromMark = fromMark;
        private readonly int? _toMark = toMark;
        private long _total;
        private int _number;

        // The span of a journal, read from its path.
        public static JournalResult Read(string path, int? fromMark, int? toMark)
        {
            FileStreamOptions options = new()
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite,
            };

            using FileStream stream = new(path, options);
            SpanRead span = new(fromMark, toMark);
            return span.Chunks(stream) ?? span.Finish();
        }

        // The chunks of the file, one read at a time; not null when a cap or a line ended
        // the read.
        private JournalResult? Chunks(FileStream stream)
        {
            byte[] chunk = new byte[ChunkBytes];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (_total + read > MaxBytes)
                {
                    return TooLarge();
                }

                _total += read;
                if (Lines(chunk.AsSpan(0, read)) is { } failed)
                {
                    return failed;
                }
            }

            return null;
        }

        // The lines of one chunk; not null when a cap or a line ended the read.
        private JournalResult? Lines(ReadOnlySpan<byte> chunk)
        {
            while (!chunk.IsEmpty)
            {
                int end = chunk.IndexOf((byte)'\n');
                if (end < 0)
                {
                    _line.AddRange(chunk);
                    return null;
                }

                _line.AddRange(chunk[..end]);
                chunk = chunk[(end + 1)..];
                _number++;
                if (_number > MaxLines)
                {
                    return TooLarge();
                }

                if (SpanLine() is { } failed)
                {
                    return failed;
                }

                _line.Clear();
            }

            return null;
        }

        // The read of the whole file: a journal that does not end with an end of line still
        // ends with its last line.
        private JournalResult Finish()
        {
            if (_line.Count is 0)
            {
                return JournalResult.Loaded(_steps);
            }

            _number++;
            if (_number > MaxLines)
            {
                return TooLarge();
            }

            return SpanLine() ?? JournalResult.Loaded(_steps);
        }

        // The line the read holds: parsed, and kept when its mark is in the span. Not null
        // when the line is not a line of the journal.
        private JournalResult? SpanLine()
        {
            if (_line.Count > MaxLineBytes)
            {
                return BadLine(_number);
            }

            ParkStep? step = JournalLine.Parse(_line.ToArray(), _number);
            if (step is null)
            {
                return BadLine(_number);
            }

            if (step.Mark < (_fromMark ?? int.MinValue) || step.Mark > (_toMark ?? int.MaxValue))
            {
                return null;
            }

            _steps.Add(step);
            return null;
        }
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
