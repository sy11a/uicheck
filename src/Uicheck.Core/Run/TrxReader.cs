using System.Globalization;
using System.Xml;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// Reads the test results file the built-in <c>trx</c> logger of the test runner writes: per
/// <c>TestRun/Results/UnitTestResult</c> the class, the outcome, the duration and the first line
/// of <c>Output/ErrorInfo/Message</c> (for a failed <c>Assert.That</c> of NUnit 4, its
/// expected and actual values instead of its code). The class of a result comes from its
/// definition, <c>TestRun/TestDefinitions/UnitTest/TestMethod</c> joined by <c>testId</c>:
/// <c>className="Parked.&lt;Class&gt;"</c> and <c>name="&lt;Class&gt;Async"</c>; a result
/// without such a definition has none. The file is data of a child process: no DTD, no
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

    // The start of the first line of a failed assert of NUnit 4, and the labels of its values.
    private const string AssertStart = "Assert.";
    private const string ExpectedStart = "Expected:";
    private const string ActualStart = "But was:";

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

        List<Pending> results = [];
        TestDefinitions definitions = new();
        bool inResults = false;
        bool inDefinitions = false;
        while (reader.Read())
        {
            if (reader.NodeType is not XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth is 1)
            {
                inResults = Is(reader, "Results");
                inDefinitions = Is(reader, "TestDefinitions");
            }
            else if (reader.Depth is 2 && inResults && Is(reader, "UnitTestResult"))
            {
                if (results.Count == MaxResults)
                {
                    return TrxReport.NoResults;
                }

                results.Add(ReadResult(reader));
            }
            else if (inDefinitions && !definitions.Read(reader))
            {
                return TrxReport.NoResults;
            }
        }

        List<TrxResult> named = [with(results.Count)];
        foreach (Pending result in results)
        {
            string? className = definitions.ClassOf(result.TestId);
            string name = className ?? string.Create(CultureInfo.InvariantCulture, $"test{named.Count + 1}");
            named.Add(new TrxResult(name, result.Outcome, result.Duration, result.Message) { HasClassName = className is not null });
        }

        return TrxReport.Of(named);
    }

    // Reads one result; the reader is left on its end.
    private static Pending ReadResult(XmlReader reader)
    {
        string? testId = reader.GetAttribute("testId");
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

        return new Pending(testId, outcome, duration, message);
    }

    // Tells whether the reader stands on an element of the namespace of the file and of the
    // given name; an empty name asks for the namespace alone.
    private static bool Is(XmlReader reader, string localName)
    {
        return string.Equals(reader.NamespaceURI, Namespace, StringComparison.Ordinal)
            && (localName.Length is 0 || string.Equals(reader.LocalName, localName, StringComparison.Ordinal));
    }

    // The class of a parked test out of its definition: the fully qualified class is
    // Parked.<Class> and the method <Class>Async. Null for anything else (another namespace,
    // a nested class, a test case with arguments).
    private static string? ClassOf(string? fullClassName, string? method)
    {
        const string Prefix = ParkedNamespace + ".";
        if (fullClassName is null || method is null || !fullClassName.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string className = fullClassName[Prefix.Length..];
        return RunName.IsClassName(className)
            && string.Equals(method, className + MethodSuffix, StringComparison.Ordinal)
            ? className
            : null;
    }

    // One result before its class is known: the definitions follow the results in the file.
    private sealed record Pending(string? TestId, TrxOutcome Outcome, TimeSpan Duration, string? Message);

    // The definitions of the tests of the file, read element by element under TestDefinitions:
    // per UnitTest (depth 2) its id, and the class of its one TestMethod (depth 3). An id
    // defined twice, or a UnitTest with two methods, has no class: no result of it counts.
    private sealed class TestDefinitions
    {
        private readonly Dictionary<string, string?> _classes = [with(StringComparer.Ordinal)];
        private string? _unitTest;
        private bool _methodRead;

        // Takes one element under TestDefinitions; false when the file defines too many tests.
        internal bool Read(XmlReader reader)
        {
            if (reader.Depth is 2)
            {
                _unitTest = null;
                _methodRead = false;
                string? id = Is(reader, "UnitTest") ? reader.GetAttribute("id") : null;
                if (id is null)
                {
                    return true;
                }

                if (!_classes.TryAdd(id, value: null))
                {
                    // A second definition of the id: neither one names the class.
                    _classes[id] = null;
                    return true;
                }

                _unitTest = id;
                return _classes.Count <= MaxResults;
            }

            if (reader.Depth is not 3 || _unitTest is null || !Is(reader, "TestMethod"))
            {
                return true;
            }

            _classes[_unitTest] = _methodRead
                ? null
                : TrxReader.ClassOf(reader.GetAttribute("className"), reader.GetAttribute("name"));
            _methodRead = true;
            return true;
        }

        // The class of the test of the id; null when the id is missing or names no class.
        internal string? ClassOf(string? testId) =>
            testId is not null && _classes.TryGetValue(testId, out string? className) ? className : null;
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
    // NUnit 4 starts the message of a failed Assert.That with the code of the assert
    // ("  Assert.That(actual, Is.EqualTo(expected))"), then "  Expected: <x>" and
    // "  But was:  <y>": the values are then taken, "expected <x> but was <y>", each cut.
    private static string? FirstLine(string message)
    {
        string[] lines = message.Split('\n', '\r');
        string? first = Array.Find(lines, line => !string.IsNullOrWhiteSpace(line));
        if (first is null)
        {
            return null;
        }

        if (first.TrimStart().StartsWith(AssertStart, StringComparison.Ordinal))
        {
            string? expected = ValueAfter(lines, ExpectedStart);
            string? actual = ValueAfter(lines, ActualStart);
            if (expected is not null && actual is not null)
            {
                return "expected " + Cut(expected) + " but was " + Cut(actual);
            }
        }

        return Cut(first);
    }

    // What stands after the label on the first line that starts with it, trimmed; null when
    // no line does.
    private static string? ValueAfter(string[] lines, string label)
    {
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith(label, StringComparison.Ordinal))
            {
                return trimmed[label.Length..].Trim();
            }
        }

        return null;
    }

    // The text cut to the longest line the reader keeps.
    private static string Cut(string text) => text.Length <= MaxMessage ? text : text[..MaxMessage];
}
