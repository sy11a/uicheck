using System.Text;

namespace Uicheck.Core.Run;

/// <summary>
/// The errors of a build in the log of the test runner: how many, and the first one in a file
/// directly under <c>parked/</c>, as <c>parked/&lt;Name&gt;.cs(l,c) CSnnnn</c>. The path is
/// relative to the directory of the park and the code is the id alone: the message of the
/// compiler is never read out, it may quote the parked code.
/// </summary>
public sealed class BuildErrors
{
    /// <summary>
    /// The most bytes of the log that are read.
    /// </summary>
    public const long MaxLogBytes = 8L * 1024 * 1024;

    // The mark of an error in a line of the log: <origin>: error <code>: <message>.
    private const string ErrorMark = ": error ";

    // The directory of the accepted tests and the extension of their files.
    private const string ParkedName = "parked";
    private const string SourceExtension = ".cs";

    // The longest code id and position the reader takes.
    private const int MaxCode = 16;
    private const int MaxNumber = 9;

    private BuildErrors(int count, string? first)
    {
        Count = count;
        First = first;
    }

    /// <summary>
    /// The number of distinct error lines of the log (a build writes each error twice: once
    /// when it happens, once in its summary).
    /// </summary>
    public int Count { get; }

    /// <summary>
    /// The first error in a file directly under <c>parked/</c>, for example
    /// <c>parked/SalesOrderSave.cs(12,5) CS0103</c>; null when no error lies there.
    /// </summary>
    public string? First { get; }

    /// <summary>
    /// Reads the errors out of a log: at most <see cref="MaxLogBytes"/> bytes of it.
    /// </summary>
    /// <param name="log">The stream of the log; it stays open.</param>
    /// <param name="parkDir">The directory of the park the build ran in.</param>
    /// <returns>The errors of the build.</returns>
    public static BuildErrors Read(Stream log, string parkDir)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(parkDir);

        byte[] buffer = new byte[MaxLogBytes];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = log.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        string parked = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(parkDir, ParkedName)));
        HashSet<string> errors = [with(StringComparer.Ordinal)];
        string? first = null;
        foreach (string raw in Encoding.UTF8.GetString(buffer, 0, total).Split('\n'))
        {
            // The node of the build goes before the line is counted: the summary writes the
            // error without it.
            string line = WithoutNode(raw.Trim()).Trim();
            int mark = line.IndexOf(ErrorMark, StringComparison.Ordinal);
            string? code = mark < 0 ? null : CodeAt(line, mark + ErrorMark.Length);
            if (code is null || !errors.Add(line))
            {
                continue;
            }

            first ??= Location(line[..mark], parked, code);
        }

        return new BuildErrors(errors.Count, first);
    }

    // The code id after the mark: letters, then digits, then a colon. Null when another text
    // stands there.
    private static string? CodeAt(string line, int start)
    {
        int end = line.IndexOf(':', start);
        if (end < 0 || end - start is < 2 or > MaxCode)
        {
            return null;
        }

        string code = line[start..end];
        int letters = 0;
        while (letters < code.Length && char.IsAsciiLetterUpper(code[letters]))
        {
            letters++;
        }

        bool digits = letters < code.Length && RunName.IsDigits(code.AsSpan(letters));
        return letters > 0 && digits ? code : null;
    }

    // The error as the answer shows it when its origin is a file directly under parked/:
    // <file>(<line>,<column>) or <file>(<line>,<column>,<line>,<column>). Null otherwise.
    private static string? Location(string origin, string parked, string code)
    {
        int open = origin.LastIndexOf('(');
        if (open <= 0 || !origin.EndsWith(')'))
        {
            return null;
        }

        string[] numbers = origin[(open + 1)..^1].Split(',');
        if (numbers.Length is not (2 or 4) || !numbers.All(number => IsNumber(number)))
        {
            return null;
        }

        string file = origin[..open];
        string? name = Path.IsPathFullyQualified(file) ? FullParkedName(file, parked) : RelativeParkedName(file);
        if (name?.EndsWith(SourceExtension, StringComparison.Ordinal) is not true
            || !RunName.IsClassName(name[..^SourceExtension.Length]))
        {
            return null;
        }

        return $"{ParkedName}/{name}({numbers[0]},{numbers[1]}) {code}";
    }

    // The name of a file given by its full path when the file lies directly under parked/;
    // null otherwise.
    private static string? FullParkedName(string file, string parked)
    {
        string full = Path.GetFullPath(file);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetDirectoryName(full), parked, comparison)
            ? Path.GetFileName(full)
            : null;
    }

    // The name of a file given relative to the park, as parked/<name> with either separator;
    // null for any other relative path (one that climbs, or not directly under parked/).
    private static string? RelativeParkedName(string file)
    {
        if (file.Length <= ParkedName.Length + 1
            || !file.StartsWith(ParkedName, StringComparison.Ordinal)
            || file[ParkedName.Length] is not ('/' or '\\'))
        {
            return null;
        }

        string name = file[(ParkedName.Length + 1)..];
        return name.AsSpan().ContainsAny('/', '\\') ? null : name;
    }

    // The line without the number of the build node in front of it (1>).
    private static string WithoutNode(string line)
    {
        int arrow = line.IndexOf('>', StringComparison.Ordinal);
        return arrow > 0 && RunName.IsDigits(line.AsSpan(0, arrow))
            ? line[(arrow + 1)..]
            : line;
    }

    // Tells whether the text is a short plain number.
    private static bool IsNumber(string text) =>
        text.Length is > 0 and <= MaxNumber && RunName.IsDigits(text);
}
