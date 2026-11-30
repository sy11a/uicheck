using Uicheck.Core.Park;
using Uicheck.Core.Run;

namespace Uicheck.Cli;

// The log of a run: the output and the errors of dotnet test, appended for each category, for
// the user alone, never through a link, and capped: past the cap the rest is dropped. Two
// pumps write to it at once, so each write takes the lock; a write after the end is dropped.
internal sealed class DotnetLog : IDisposable
{
    // The most bytes the log of a run holds: the reader of the build errors reads as many.
    internal const long MaxBytes = BuildErrors.MaxLogBytes;

    private readonly Lock _gate = new();
    private readonly FileStream? _stream;

    private DotnetLog(FileStream? stream) => _stream = stream;

    // Opens the log for appending; a log that cannot be opened takes nothing, and the run
    // goes on without its output.
    internal static DotnetLog Open(string path)
    {
        try
        {
            if (ParkFile.IsLink(path))
            {
                return new DotnetLog(stream: null);
            }

            FileStreamOptions options = new()
            {
                Mode = FileMode.Append,
                Access = FileAccess.Write,
                Share = FileShare.Read,

                // Each write goes to the file at once: the reader of the build errors and a
                // killed run find what was written.
                BufferSize = 0,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            return new DotnetLog(new FileStream(path, options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new DotnetLog(stream: null);
        }
    }

    // Appends the bytes up to the cap.
    internal void Write(ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            if (_stream?.CanWrite is not true)
            {
                return;
            }

            long room = MaxBytes - _stream.Length;
            if (room <= 0)
            {
                return;
            }

            try
            {
                _stream.Write(bytes.Length <= room ? bytes : bytes[..(int)room]);
            }
            catch (IOException)
            {
                // A full disk drops the rest of the log; the run itself goes on.
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stream?.Dispose();
        }
    }
}
