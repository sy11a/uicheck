using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Check;

// The helpers of the evidence and report tests (docs/cases/0003-feedback-loop, sections 2.7, 2.9): a check compiled at a
// time of its own (so two runs of one check get two verdict names), a run of it through scripted hosts whose every request
// is also written to the journal of its session as the real host writes it, the pictures a fake shot answers with, and
// the evidence items of a check document.
internal static class CheckEvidenceKit
{
    internal const string OpenOk = "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"b1\"";
    internal const string Status = "get Order.Status";
    internal const string Total = "get Order.Total";
    internal const string Shown = "p\"Open\"";
    internal const string Other = "p\"On Hold\"";
    internal const string Stalled = "site timeout: http://h/SO301000";
    internal const string LoginLost = "login expired: run uicheck login lab";

    // An evidence item of a check document.
    internal static string Ev(string id, string after = "s2", string addr = "Order.Status") =>
        "{\"id\":\"" + id + "\",\"after\":\"" + after + "\",\"addr\":\"" + addr + "\"}";

    // The key evidence with its items, as a member of a check document (no leading comma).
    internal static string Evidence(params string[] items) => "\"evidence\":[" + string.Join(',', items) + "]";

    internal static string Limits(int attempts, int backoff)
    {
        return "\"limits\":{\"attempts\":" + attempts.ToString(CultureInfo.InvariantCulture)
            + ",\"backoff_s\":" + backoff.ToString(CultureInfo.InvariantCulture) + "}";
    }

    // The hosts of a plan with an open and a read of Order.Status that wants Open, every session answering it Open.
    internal static CheckHosts Green() => new CheckHosts().On("open SO301000", OpenOk).On(Status, Shown);

    // The answer of a shot of the host for a picture it wrote.
    internal static string ShotLine(string picture) => picture + " 160x22 tokens=6";

    // The out folder of the session of an attempt, where the host's shot writes its picture: <state>/out/check-<id>-<n>.
    // A picture anywhere else is never taken (review 2, finding 13).
    internal static string OutOf(string state, int attempt = 1, string id = "c1") =>
        Path.Combine(state, "out", HostPaths.SafeName(CheckContract.Session(id, attempt)));

    // A picture as a shot writes it: the PNG signature and bytes of a fill (never decoded by the controller).
    internal static string Picture(string directory, string name, byte fill, int length = 64)
    {
        _ = Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Enumerable.Repeat(fill, length)];
        File.WriteAllBytes(path, bytes);
        return path;
    }

    internal static string Sha256Of(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    // The check compiled at a time and with a nonce of its own; the file, when given, is where the check was read from.
    internal static CompiledCheck CompiledAt(string json, DateTimeOffset now, string nonce = PlanKit.Nonce, string? file = null)
    {
        CheckReadResult result = CheckJson.Read(Encoding.UTF8.GetBytes(json), site: null, now, new FakeParser(), nonce, file);
        Assert.True(result.Check is not null, result.Refusal);
        return result.Check;
    }

    // A run of a compiled check in a state directory; the journal of every session is written as the host writes it.
    internal static async Task<Ran> RunAsync(CompiledCheck check, string state, CheckHosts hosts, double jitter = 0)
    {
        HostJournal journal = new(state, hosts.Clock);
        CheckOutcome outcome = await CheckController.RunAsync(
            check,
            state,
            session => new JournaledHost(hosts.For(session), journal, session),
            hosts.Clock,
            hosts.Delays,
            () => jitter,
            asks: null,
            TestContext.Current.CancellationToken);
        Assert.True(outcome.VerdictPath is not null, string.Join('\n', outcome.Lines));
        return new Ran(outcome, JsonDocument.Parse(await File.ReadAllBytesAsync(outcome.VerdictPath, TestContext.Current.CancellationToken)));
    }

    internal static async Task<Ran> RunAsync(string json, string state, CheckHosts hosts, double jitter = 0)
    {
        Ran ran = await RunAsync(CompiledAt(json, PlanKit.Now), state, hosts, jitter);
        return ran;
    }

    // The evidence entries of the verdict file.
    internal static JsonElement[] EvidenceOf(Ran ran) => [.. ran.Verdict.RootElement.GetProperty("evidence").EnumerateArray()];

    internal static JsonElement[] AttemptsOf(Ran ran) => [.. ran.Verdict.RootElement.GetProperty("attempts").EnumerateArray()];

    internal static string? TextOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // Line 1 of a check run without its verdict path (two state directories give two paths).
    internal static string Unpathed(string line)
    {
        int at = line.LastIndexOf(" verdict ", StringComparison.Ordinal);
        return at < 0 ? line : line[..at];
    }

    // A check run: its outcome and its verdict file.
    internal sealed class Ran(CheckOutcome outcome, JsonDocument verdict) : IDisposable
    {
        public CheckOutcome Outcome => outcome;

        public int Exit => outcome.Exit;

        public string First => outcome.Lines[0];

        public IReadOnlyList<string> Lines => outcome.Lines;

        public JsonDocument Verdict => verdict;

        public string VerdictPath => outcome.VerdictPath!;

        // The words of the verdict file.
        public (string Verdict, string? Reason, string Next) Words =>
            (verdict.RootElement.GetProperty("verdict").GetString()!, verdict.RootElement.GetProperty("reason").GetString(), verdict.RootElement.GetProperty("next").GetString()!);

        public void Dispose() => verdict.Dispose();
    }

    // A scripted host whose every request and answer is written to the journal of its session, as the host does
    // (HostJournal, one JSON line per command).
    private sealed class JournaledHost(IPlanHost inner, HostJournal journal, string session) : IPlanHost
    {
        public async Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            HostReply reply = await inner.SendAsync(command, args, cancellationToken);
            _ = journal.Write(session, command, [.. args], address: null, locator: null, reply.Line, reply.Code, mark: 0);
            return reply;
        }
    }
}
