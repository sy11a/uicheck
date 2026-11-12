using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Uicheck.Core.Host;

/// <summary>
/// The journal of the sessions of a site: one line of JSON per command (decision 0002
/// B8). The journal belongs to the user alone, and a line that cannot be written never
/// fails the command that wrote it.
/// </summary>
public sealed class HostJournal
{
    // The mode of the directory of the journal: the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The mode of a file of the journal: the user alone.
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // The name of the file of a session.
    private const string Extension = ".jsonl";

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly TimeProvider _time;

    /// <summary>
    /// Starts the journal of a site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="time">The clock of the host.</param>
    public HostJournal(string stateDirectory, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(time);

        _directory = Path.Combine(stateDirectory, "journal");
        _time = time;
    }

    /// <summary>
    /// Writes the line of one command in the journal of a session.
    /// </summary>
    /// <param name="session">The name of the session.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="address">The address the command resolved; null when it resolved none.</param>
    /// <param name="locator">The locator the command resolved; null when it resolved none.</param>
    /// <param name="answer">The answer of the command, as it went to the client.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="mark">The number of the mark of the session.</param>
    /// <returns>True when the line was written.</returns>
    public bool Write(
        string session,
        string command,
        string[] args,
        string? address,
        string? locator,
        string answer,
        int code,
        int mark) =>
        Write(session, command, (ReadOnlySpan<string>)args, address, locator, answer, code, mark);

    /// <summary>
    /// Writes the line of one command in the journal of a session.
    /// </summary>
    /// <param name="session">The name of the session.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="address">The address the command resolved; null when it resolved none.</param>
    /// <param name="locator">The locator the command resolved; null when it resolved none.</param>
    /// <param name="answer">The answer of the command, as it went to the client.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="mark">The number of the mark of the session.</param>
    /// <returns>True when the line was written.</returns>
    public bool Write(
        string session,
        string command,
        ReadOnlySpan<string> args,
        string? address,
        string? locator,
        string answer,
        int code,
        int mark)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(answer);

        try
        {
            MakeDirectory();
            string path = Path.Combine(_directory, HostPaths.SafeName(session) + Extension);
            byte[] bytes = _utf8.GetBytes(Line(
                _time.GetUtcNow(),
                command,
                args,
                address,
                locator,
                answer,
                code,
                mark) + "\n");

            FileStreamOptions options = new()
            {
                Mode = FileMode.Append,
                Access = FileAccess.Write,
                Share = FileShare.Read,
            };

            if (!OperatingSystem.IsWindows())
            {
                // The file of the journal is made for the user alone.
                options.UnixCreateMode = OwnerOnlyFile;
            }

            using FileStream stream = new(path, options);
            stream.Write(bytes);
            stream.Flush();
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or JsonException)
        {
            // The journal is a convenience: the command still keeps its answer.
            return false;
        }
    }

    // The directory of the journal: it belongs to the user alone.
    private void MakeDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
            return;
        }

        Directory.CreateDirectory(_directory, OwnerOnlyDirectory);
        File.SetUnixFileMode(_directory, OwnerOnlyDirectory);
    }

    // The line of the journal: one line of JSON, with the fields in the order of the
    // decision.
    private static string Line(
        DateTimeOffset time,
        string command,
        ReadOnlySpan<string> args,
        string? address,
        string? locator,
        string answer,
        int code,
        int mark)
    {
        JournalLine line = new()
        {
            Time = time.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            Command = command,
            Args = args.ToArray(),
            Address = address,
            Locator = locator,
            Answer = answer,
            Code = code,
            Mark = mark,
        };

        return JsonSerializer.Serialize(line);
    }

    // The line of the journal: the fields keep the names of the decision.
    private sealed class JournalLine
    {
        [JsonPropertyName("t")]
        public required string Time { get; init; }

        [JsonPropertyName("cmd")]
        public required string Command { get; init; }

        [JsonPropertyName("args")]
        public required string[] Args { get; init; }

        [JsonPropertyName("addr")]
        public string? Address { get; init; }

        [JsonPropertyName("locator")]
        public string? Locator { get; init; }

        [JsonPropertyName("answer")]
        public required string Answer { get; init; }

        [JsonPropertyName("code")]
        public required int Code { get; init; }

        [JsonPropertyName("mark")]
        public required int Mark { get; init; }
    }
}
