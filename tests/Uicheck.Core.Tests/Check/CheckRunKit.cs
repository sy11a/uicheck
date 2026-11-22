using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Check;

// The helpers of the tests of the second routes, the fact index and its flags (docs/cases/0003-feedback-loop, sections
// 2.2, 2.3, 2.6, slices S6 and S7): a check compiled with a nonce of its own (two runs of one test never share a run id,
// so their verdict files differ), one run of the controller on scripted hosts and its verdict file, line 1 in its
// parts (flags and the note of a changed expectation included), and the lines of the fact index.
internal static partial class CheckRunKit
{
    // The names of the fact index in <state>/checks.
    internal const string IndexName = "facts.jsonl";
    internal const string RolledName = "facts.1.jsonl";

    // The answers of the scripted hosts.
    internal const string OpenOk = "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"b1\"";
    internal const string Status = "get Order.Status";
    internal const string Shown = "p\"Open\"";
    internal const string Other = "p\"On Hold\"";

    // A second address of the status (a field route) and the net route on the load answer of the screen.
    internal const string StatusText = "get Order.StatusText";
    internal const string NetAsk = "net *SO301000* Document.Status.value";
    internal const string NetOpen = "1 match: GET /api/screen/SO301000/load 200 40 B Document.Status.value=p\"Open\"";
    internal const string NetOther = "1 match: GET /api/screen/SO301000/load 200 40 B Document.Status.value=p\"On Hold\"";

    // Line 1 of a check run (section 2.3), with the note after a pass whose expectation changed and the flags.
    [GeneratedRegex(
        @"^check (?<id>\S+): (?<verdict>[a-z-]+)(?: \((?<after>[^)]*)\))?(?: (?<step>(?!reason=)(?!attempts=)\S+) (?<kind>(?!reason=)(?!attempts=)\S+))?(?: reason=(?<reason>\S+))? attempts=(?<n>\d+) next=(?<next>\S+)(?: flags=(?<flags>\S+))? verdict (?<path>\S+)$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex LineOne { get; }

    // The plain green hosts: the open, and Order.Status Open on every route.
    internal static CheckHosts Green() =>
        new CheckHosts().On("open SO301000", OpenOk).On(Status, Shown).On(StatusText, Shown).On(NetAsk, NetOpen);

    internal static string Limits(int attempts = 3) =>
        "\"limits\":{\"attempts\":" + attempts.ToString(CultureInfo.InvariantCulture) + ",\"backoff_s\":1}";

    // The verify key with its routes.
    internal static string Verify(params string[] routes) => "\"verify\":[" + string.Join(',', routes) + "]";

    // A net read of a route, with an expectation of value.
    internal static string NetRead(string id = "v1", string glob = "*SO301000*", string path = "Document.Status.value", string value = "Open") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"net\",\"glob\":\"" + glob + "\",\"path\":\"" + path + "\",\"expect\":{\"value\":\"" + value + "\"}}";

    // The route of a kind for s2 that agrees on the green hosts: net on the load answer, field on Order.StatusText, reopen
    // on Order.Status in a fresh session.
    internal static string RouteOf(string kind, string id = "v1", string value = "Open")
    {
        return kind switch
        {
            "net" => CheckKit.Route("s2", "net", NetRead(id, value: value)),
            "field" => CheckKit.Route("s2", "field", CheckKit.Get(id, "Order.StatusText", value)),
            _ => CheckKit.Route("s2", "reopen", CheckKit.Get(id, "Order.Status", value)),
        };
    }

    // The compiled check with a nonce of its own; the test fails with the refusal when it is refused.
    internal static CompiledCheck Compiled(string json, string nonce)
    {
        CheckReadResult result = CheckJson.Read(Encoding.UTF8.GetBytes(json), site: null, PlanKit.Now, new FakeParser(), nonce);
        Assert.True(result.Check is not null, result.Refusal);
        return result.Check;
    }

    // One run of the controller on the state directory: its outcome and its verdict file.
    internal static async Task<CheckRan> RunAsync(string state, string json, CheckHosts hosts, string nonce = PlanKit.Nonce)
    {
        CompiledCheck check = Compiled(json, nonce);
        CheckOutcome outcome = await CheckController.RunAsync(
            check, state, session => hosts.For(session), hosts.Clock, hosts.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
        Assert.True(outcome.VerdictPath is not null, string.Join('\n', outcome.Lines));
        byte[] bytes = await File.ReadAllBytesAsync(outcome.VerdictPath, TestContext.Current.CancellationToken);
        return new CheckRan(check, outcome, JsonDocument.Parse(bytes));
    }

    // Line 1 in its parts; the test fails when it does not have the form of section 2.3.
    internal static LineParts Parse(string line)
    {
        Match match = LineOne.Match(line);
        Assert.True(match.Success, line);
        return new LineParts(
            match.Groups["id"].Value,
            match.Groups["verdict"].Value,
            Group(match, "after"),
            Group(match, "step"),
            Group(match, "kind"),
            Group(match, "reason"),
            match.Groups["n"].Value,
            match.Groups["next"].Value,
            Group(match, "flags"),
            match.Groups["path"].Value);
    }

    // The fact index of a state directory, its lines as JSON (each line must read).
    internal static List<JsonDocument> IndexLines(string state, string name = IndexName)
    {
        string path = Path.Combine(state, "checks", name);
        Assert.True(File.Exists(path), path);
        List<JsonDocument> lines = [];
        foreach (string text in File.ReadAllLines(path))
        {
            Assert.False(string.IsNullOrEmpty(text), "an empty line in the index");
            lines.Add(JsonDocument.Parse(text));
        }

        return lines;
    }

    // The keys of a JSON object, in their order.
    internal static string[] Keys(JsonElement element) => [.. element.EnumerateObject().Select(property => property.Name)];

    // The directory <state>/checks made for the user alone, as the product makes it.
    internal static string MakeChecks(string state)
    {
        string checks = Path.Combine(state, "checks");
        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(checks);
        }
        else
        {
            _ = Directory.CreateDirectory(checks, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return checks;
    }

    private static string? Group(Match match, string name) => match.Groups[name].Success ? match.Groups[name].Value : null;
}
