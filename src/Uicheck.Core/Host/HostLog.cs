using System.Globalization;
using System.Text;

namespace Uicheck.Core.Host;

/// <summary>
/// The log of the host: one line per request (decision 0002 B14). The line never holds the
/// values of the arguments: they may carry page text or secrets later.
/// </summary>
public sealed class HostLog : IDisposable
{
    private readonly FileStream _stream;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    // Tells a closed log from an open one: the lines that come in after the host left
    // go nowhere instead of throwing.
    private bool _closed;

    /// <summary>
    /// Opens the log of a host.
    /// </summary>
    /// <param name="path">The log file of the site.</param>
    /// <param name="time">The clock of the host.</param>
    public HostLog(string path, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(time);

        _time = time;
        _stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
    }

    /// <summary>
    /// Writes the line of one request.
    /// </summary>
    /// <param name="session">The session of the request.</param>
    /// <param name="command">The name of the command, or "?" when the host does not know it.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="milliseconds">The time the command took.</param>
    /// <param name="name">
    /// The name of a command the host does not know: it goes into the line as a cut-down
    /// word, so that a client cannot put a line of its own into the log.
    /// </param>
    public void Write(string session, string command, int code, long milliseconds, string? name = null)
    {
        if (Closed)
        {
            // The host left: the line goes nowhere.
            return;
        }

        string line = name is null
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{_time.GetUtcNow():yyyy-MM-ddTHH:mm:ss.fffZ} session={Clean(session)} cmd={Clean(command)} code={code} ms={milliseconds}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{_time.GetUtcNow():yyyy-MM-ddTHH:mm:ss.fffZ} session={Clean(session)} cmd={Clean(command)} name={Clean(name)} code={code} ms={milliseconds}");
        Append(line);
    }

    /// <summary>
    /// Writes a line of the host that is not a request: a broken channel, say.
    /// </summary>
    /// <param name="note">The text of the line.</param>
    public void WriteNote(string note)
    {
        if (Closed)
        {
            // The host left: the line goes nowhere.
            return;
        }

        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{_time.GetUtcNow():yyyy-MM-ddTHH:mm:ss.fffZ} note={Clean(note)}");
        Append(line);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _stream.Dispose();
        }
    }

    // True when the log is closed: the lines that come after that go nowhere instead of
    // throwing on a closed file.
    private bool Closed
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    // The line goes to the file under a lock: the requests of the host run at the same
    // time, and the file does not take two writers at once.
    private void Append(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
        lock (_gate)
        {
            if (_closed)
            {
                // The host left: the line goes nowhere instead of throwing.
                return;
            }

            _stream.Write(bytes, 0, bytes.Length);
            _stream.Flush();
        }
    }

    // The text of a line: the control characters go, so that nothing that reaches the
    // log can put a line of its own into it.
    private static string Clean(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder builder = new(text.Length);
        foreach (char character in text)
        {
            if (!char.IsControl(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }
}
