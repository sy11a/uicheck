using System.Globalization;
using System.Xml;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// Reads the test results file the built-in <c>trx</c> logger of the test runner writes: per
/// <c>TestRun/Results/UnitTestResult</c> the name, the outcome, the duration and the first line
/// of <c>Output/ErrorInfo/Message</c>. The file is data of a child process: no DTD, no
/// resolver, a cap on its size and on its results, and anything else than the known shape is
/// no results, never an exception. The output, the stack trace and the paths of the file never
/// leave the reader.
/// </summary>
public static class TrxReader
{
    /// <summary>
    /// The largest file the reader reads.
    /// </summary>
    public const long MaxBytes = 16L * 1024 * 1024;

    /// <summary>
    /// The most results one file may hold.
    /// </summary>
    public const int MaxResults = 2000;

    // The namespace of a test results file.
    private const string Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    // The longest first line of a message the reader keeps: the answer quotes far less.
    private const int MaxMessage = 1024;

    // The suffix of the method of a parked test, and the namespace of the parked tests.
    private const string MethodSuffix = "Async";
    private const string ParkedNamespace = "Parked";

    /// <summary>
    /// Reads one test results file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The results, or <see cref="TrxReport.NoResults"/>.</returns>
    public static TrxReport Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            // Only a regular file with bytes in it is opened: a pipe or a device shows no size,
            // and its open would wait.
            const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
            FileInfo info = new(path);
            if (ParkFile.IsLink(path) || !info.Exists || (info.Attributes & NotRegular) is not FileAttributes.None
                || info.Length is 0 or > MaxBytes)
            {
                return TrxReport.NoResults;
            }

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Read(stream);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return TrxReport.NoResults;
        }
    }

    /// <summary>
    /// Reads one test results file from a stream: at most <see cref="MaxBytes"/> bytes.
    /// </summary>
    /// <param name="stream">The stream of the file; it stays open.</param>
    /// <returns>The results, or <see cref="TrxReport.NoResults"/>.</returns>
    public static TrxReport Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            using MemoryStream copy = new();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                copy.Write(chunk, 0, read);
                if (copy.Length > MaxBytes)
                {
                    return TrxReport.NoResults;
                }
            }

            copy.Position = 0;
            return Parse(copy);
        }
        catch (Exception exception) when (
            exception is XmlException or IOException or InvalidOperationException or
            NotSupportedException or ArgumentException or FormatException)
        {
            // A file of another shape, a DTD or an entity that cannot be resolved.
            return TrxReport.NoResults;
        }
    }

    // Reads the results out of the document.
    private static TrxReport Parse(Stream stream)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = false,
        };

        using XmlReader reader = XmlReader.Create(stream, settings);
        if (reader.MoveToContent() is not XmlNodeType.Element || !Is(reader, "TestRun"))
        {
            return TrxReport.NoResults;
        }

        List<TrxResult> results = [];
        bool inResults = false;
        while (reader.Read())
        {
            if (reader.NodeType is not XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth is 1)
            {
                inResults = Is(reader, "Results");
            }
            else if (reader.Depth is 2 && inResults && Is(reader, "UnitTestResult"))
            {
                if (results.Count == MaxResults)
                {
                    return TrxReport.NoResults;
                }

                results.Add(ReadResult(reader, results.Count + 1));
            }
        }

        return TrxReport.Of(results);
    }

    // Reads one result; the reader is left on its end.
    private static TrxResult ReadResult(XmlReader reader, int number)
    {
        string? className = ClassOf(reader.GetAttribute("testName"));
        // A test that timed out, errored or was aborted did not pass.
        TrxOutcome outcome = reader.GetAttribute("outcome") switch
        {
            "Passed" => TrxOutcome.Passed,
            "Failed" or "Error" or "Timeout" or "Aborted" => TrxOutcome.Failed,
            _ => TrxOutcome.Skipped,
        };
        TimeSpan duration = DurationOf(reader.GetAttribute("duration"));

        string? message = null;
        using (XmlReader result = reader.ReadSubtree())
        {
            // The subtree starts on the result itself: Output at depth 1, ErrorInfo at 2,
            // Message at 3.
            string?[] path = new string?[3];
            while (result.Read())
            {
                if (result.NodeType is not XmlNodeType.Element || result.Depth is < 1 or > 3)
                {
                    continue;
                }

                path[result.Depth - 1] = Is(result, string.Empty) ? result.LocalName : null;
                bool isMessage = result.Depth is 3 && message is null
                    && path is ["Output", "ErrorInfo", "Message"]
                    && Is(result, "Message");
                if (isMessage)
                {
                    message = FirstLine(result.ReadElementContentAsString());
                }
            }
        }

        string name = className ?? string.Create(CultureInfo.InvariantCulture, $"test{number}");
        return new TrxResult(name, outcome, duration, message) { HasClassName = className is not null };
    }

    // Tells whether the reader stands on an element of the namespace of the file and of the
    // given name; an empty name asks for the namespace alone.
    private static bool Is(XmlReader reader, string localName)
    {
        return string.Equals(reader.NamespaceURI, Namespace, StringComparison.Ordinal)
            && (localName.Length is 0 || string.Equals(reader.LocalName, localName, StringComparison.Ordinal));
    }

    // The class of a parked test out of the name of its result: the name is the method, the
    // class and the method, or the namespace, the class and the method; the method is
    // <Class>Async. Null for any other name.
    private static string? ClassOf(string? testName)
    {
        if (string.IsNullOrEmpty(testName))
        {
            return null;
        }

        string[] parts = testName.Split('.');
        string method = parts[^1];
        string? className = parts.Length switch
        {
            1 when method.EndsWith(MethodSuffix, StringComparison.Ordinal) => method[..^MethodSuffix.Length],
            2 => parts[0],
            3 when string.Equals(parts[0], ParkedNamespace, StringComparison.Ordinal) => parts[1],
            _ => null,
        };

        return className is not null && RunName.IsClassName(className)
            && string.Equals(method, className + MethodSuffix, StringComparison.Ordinal)
            ? className
            : null;
    }

    // The duration of a result, written d.hh:mm:ss.fffffff; zero when it is missing or bad.
    private static TimeSpan DurationOf(string? text)
    {
        return TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out TimeSpan duration)
            && duration >= TimeSpan.Zero
            ? duration
            : TimeSpan.Zero;
    }

    // The first line of the message that holds more than whitespace, cut; null when none does.
    private static string? FirstLine(string message)
    {
        foreach (string line in message.Split('\n', '\r'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                return line.Length <= MaxMessage ? line : line[..MaxMessage];
            }
        }

        return null;
    }
}
