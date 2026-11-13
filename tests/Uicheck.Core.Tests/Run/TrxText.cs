using System.Globalization;
using System.Text;

namespace Uicheck.Core.Tests.Run;

// The one builder of the test results files the tests write, in the shape the trx logger writes: per test its result
// under Results and its definition under TestDefinitions (UnitTest/TestMethod), joined by the id of the test. The
// reader counts a result only through its definition (className="Parked.<C>", name="<C>Async"). This file is compiled
// into Uicheck.Host.Tests too.
internal static class TrxText
{
    public const string Ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    // The default duration of a result.
    public const string Duration = "00:00:01.5000000";

    private static int _lastId;

    // A new id of a test, unique in this process, in the shape the logger writes (a GUID).
    public static string NewId() =>
        "00000000-0000-0000-0000-" + Interlocked.Increment(ref _lastId).ToString("x12", CultureInfo.InvariantCulture);

    // A parked test of the class C: the result and the definition Parked.C / CAsync. The message is text, escaped
    // here.
    public static TrxTest Parked(string className, string? outcome, string? message = null, string? duration = Duration) =>
        Defined("Parked." + className, className + "Async", outcome, message, duration);

    // A test whose definition names the class and the method given (null leaves the attribute out).
    public static TrxTest Defined(string? fullClassName, string? method, string? outcome, string? message = null, string? duration = Duration)
    {
        string id = NewId();
        return new TrxTest(Result(id, outcome, duration, message), Definition(id, fullClassName, method));
    }

    // A result alone: no definition names its id.
    public static TrxTest Undefined(string? outcome, string? message = null, string? duration = Duration) =>
        new(Result(NewId(), outcome, duration, message), Definition: string.Empty);

    // One result of the id (null leaves the id out). The message goes to Output/ErrorInfo/Message, escaped, beside an
    // output and a stack trace that must never leave the reader; the inner XML goes last.
    public static string Result(string? id, string? outcome, string? duration = Duration, string? message = null, string inner = "", string? testName = null)
    {
        StringBuilder result = new("    <UnitTestResult executionId=\"e\"");
        Attribute(result, "testId", id);
        Attribute(result, "testName", testName);
        _ = result.Append(" computerName=\"host\"");
        Attribute(result, "duration", duration);
        Attribute(result, "outcome", outcome);
        _ = result.Append(" testListId=\"l\">");
        if (message is not null)
        {
            _ = result.Append("<Output><StdOut>standard output</StdOut><ErrorInfo><Message>")
                .Append(Escape(message))
                .Append("</Message><StackTrace>   at Parked.Secret.Frame() in /home/x/parked/A.cs:line 3</StackTrace></ErrorInfo></Output>");
        }

        return result.Append(inner).Append("</UnitTestResult>").ToString();
    }

    // One definition of the id: a UnitTest with one TestMethod of the class and the method (null leaves it out).
    public static string Definition(string id, string? fullClassName, string? method)
    {
        StringBuilder definition = new("    <UnitTest name=\"n\" storage=\"/x/Parked.dll\"");
        Attribute(definition, "id", id);
        _ = definition.Append("><Execution id=\"e\" /><TestMethod codeBase=\"/x/Parked.dll\" adapterTypeName=\"executor://nunit3testexecutor/\"");
        Attribute(definition, "className", fullClassName);
        Attribute(definition, "name", method);
        return definition.Append(" /></UnitTest>").ToString();
    }

    // A whole document of the tests: their results, then their definitions, as the logger orders them.
    public static string Document(params TrxTest[] tests) =>
        Document([.. tests.Select(test => test.Result)], [.. tests.Select(test => test.Definition)]);

    // A whole document of the results and the definitions given.
    public static string Document(IEnumerable<string> results, IEnumerable<string> definitions)
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<TestRun id=\"6f1c\" name=\"run\" runUser=\"u\" xmlns=\"" + Ns + "\">\n"
            + "  <Times creation=\"2026-11-13T10:00:00.0000000+01:00\" />\n"
            + "  <TestSettings name=\"default\" id=\"1\" />\n"
            + "  <Results>\n"
            + string.Join('\n', results) + "\n"
            + "  </Results>\n"
            + "  <TestDefinitions>\n"
            + string.Join('\n', definitions.Where(definition => definition.Length > 0)) + "\n"
            + "  </TestDefinitions>\n"
            + "  <ResultSummary outcome=\"Completed\"><Counters total=\"1\" /></ResultSummary>\n"
            + "</TestRun>\n";
    }

    public static string Escape(string text)
    {
        return text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    // Appends the attribute, escaped; nothing when the value is null.
    private static void Attribute(StringBuilder element, string name, string? value)
    {
        if (value is null)
        {
            return;
        }

        _ = element.Append(' ').Append(name).Append("=\"").Append(Escape(value)).Append('"');
    }
}
