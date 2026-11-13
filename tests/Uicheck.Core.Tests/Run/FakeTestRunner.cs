using System.Text;
using Uicheck.Core.Run;

namespace Uicheck.Core.Tests.Run;

// A runner of `dotnet test` that starts nothing: each call is kept, a look at the world is taken at the call (by
// the test's own probe), and the behaviour of the test answers it: it may write a TRX or a log and give an exit
// code, or wait for the cancel of the run. A look at the child a run lock names is kept and answers what the test
// set.
internal sealed class FakeTestRunner(Func<TestRunRequest, CancellationToken, Task<TestRunOutcome>> behave) : ITestRunner
{
    // A runner whose behaviour answers at once.
    public FakeTestRunner(Func<TestRunRequest, TestRunOutcome> answer)
        : this((request, _) => Task.FromResult(answer(request)))
    {
    }

    public List<TestRunRequest> Requests { get; } = [];

    // What the probe saw at each call.
    public List<string> Seen { get; } = [];

    public Func<TestRunRequest, string>? Probe { get; init; }

    // What the look at a child of a run lock answers; it never kills (the runner has no kill of such a child).
    public bool Running { get; init; }

    // Each look at a child of a run lock the run asked for, with the number of calls made before it.
    public List<(TestRunChild Child, int CallsBefore)> Looks { get; } = [];

    public bool IsRunning(TestRunChild child)
    {
        Looks.Add((child, Requests.Count));
        return Running;
    }

    // Each call writes a TRX of one passed result per parked class of its category in the copy (the class is the
    // name of the file), exit 0.
    public static FakeTestRunner Passing() => new((request, _) => Task.FromResult(WriteTrx(request, [.. PassedResults(request)])));

    // The classes of the copy parked in the category of the request, by the name of their file, in name order.
    public static IReadOnlyList<string> ParkedClasses(TestRunRequest request)
    {
        const string Filter = "Category=";
        string category = request.Arguments.Single(argument => argument.StartsWith(Filter, StringComparison.Ordinal))[Filter.Length..];
        string parked = Path.Combine(request.WorkingDirectory, "parked");
        if (!Directory.Exists(parked))
        {
            return [];
        }

        string line = "[Category(\"" + category + "\")]";
        return
        [
            .. Directory.GetFiles(parked, "*.cs")
                .Where(file => File.ReadAllLines(file).Any(text => string.Equals(text.TrimEnd('\r'), line, StringComparison.Ordinal)))
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .Order(StringComparer.Ordinal),
        ];
    }

    public async Task<TestRunOutcome> RunAsync(TestRunRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (Probe is not null)
        {
            Seen.Add(Probe(request));
        }

        return await behave(request, cancellationToken);
    }

    // One test of a TRX: the result of the parked class and its definition (Parked.<C>, <C>Async).
    public static TrxTest Result(string className, string outcome, string? message = null) =>
        TrxText.Parked(className, outcome, message);

    // Writes a TRX of the tests to the place the request names; exit 0 when every result passed, else 1.
    public static TestRunOutcome WriteTrx(TestRunRequest request, params TrxTest[] results)
    {
        File.WriteAllText(request.TrxPath, Trx(results));
        return Exit(request, results.Any(result => result.Failed) ? 1 : 0);
    }

    // A whole TRX of the tests: their results and their definitions.
    public static string Trx(params TrxTest[] results) => TrxText.Document(results);

    // Appends the text to the log of the run, as the output of dotnet comes: UTF-8 without a byte order mark.
    public static void Log(TestRunRequest request, string text) =>
        File.AppendAllText(request.LogPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    // The outcome of a run that ended with the exit code.
    public static TestRunOutcome Exit(TestRunRequest request, int code) =>
        new(Started: true, code, Killed: false, request.TrxPath, request.LogPath);

    // The outcome of a run that was killed.
    public static TestRunOutcome Killed(TestRunRequest request) =>
        new(Started: true, ExitCode: null, Killed: true, request.TrxPath, request.LogPath);

    // One passed result per parked class of the category of the request.
    private static IEnumerable<TrxTest> PassedResults(TestRunRequest request) =>
        ParkedClasses(request).Select(name => Result(name, "Passed"));
}
