using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The 64 KB cap of the verdict file once the step records are gone (docs/cases/0003-feedback-loop, section 2.7; review
// 2, finding 9): the JSON writer escapes every non-ASCII character to six bytes, so a Cyrillic page read by eight routes
// of ten steps passes 64 KB. The lines of the route reads go first, then the reads, and truncated.routes says which;
// check report still reads the file. Over the cap with every cut made, no file is written and stdout says over-cap.
public sealed class CheckVerdictCapTests : IDisposable
{
    // A page value of Cyrillic letters: 80 characters, each \uXXXX in the verdict file.
    private static readonly string _cyrillic = string.Concat(Enumerable.Repeat("Жёлтый ", 12))[..80];

    private readonly TempDirectory _state = new();

    public CheckVerdictCapTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // Eight field routes of ten reads, every read agreeing on a Cyrillic value: verified-pass, the file within 64 KB,
    // the lines of the reads cut (each read kept with its want), and check report reads it as line 1 of the run.
    [Fact]
    public async Task Cap_ManyLongNonAsciiRouteReads_CutTheirLinesAndStayReadableAsync()
    {
        (string json, CheckHosts hosts) = Routes(premises: 0);

        using CheckRan ran = await RunAsync(_state.Path, json, hosts);

        Assert.Equal(("verified-pass", 0), (ran.Words.Verdict, ran.Exit));
        Assert.InRange(new FileInfo(ran.VerdictPath).Length, 1, CheckContract.MaxVerdictBytes);
        Assert.Equal("lines", ran.Root.GetProperty("truncated").GetProperty("routes").GetString());
        Assert.All(ran.Routes, route =>
        {
            JsonElement[] reads = [.. route.GetProperty("reads").EnumerateArray()];
            Assert.Equal(CheckContract.MaxRouteSteps, reads.Length);
            Assert.All(reads, read => Assert.Equal((JsonValueKind.Null, "pass"), (read.GetProperty("line").ValueKind, read.GetProperty("status").GetString())));
            Assert.All(reads, read => Assert.Equal(_cyrillic, read.GetProperty("want").GetString()));
        });
        AssertReadable(ran);
    }

    // The same with sixteen long Cyrillic premises: cutting the lines is not enough, the reads go (the routes and their
    // notes stay); still within 64 KB and readable.
    [Fact]
    public async Task Cap_StillOverAfterTheLines_CutsTheReadsAsync()
    {
        (string json, CheckHosts hosts) = Routes(premises: CheckContract.MaxPremises);

        using CheckRan ran = await RunAsync(_state.Path, json, hosts);

        Assert.Equal(("verified-pass", 0), (ran.Words.Verdict, ran.Exit));
        Assert.InRange(new FileInfo(ran.VerdictPath).Length, 1, CheckContract.MaxVerdictBytes);
        Assert.Equal("reads", ran.Root.GetProperty("truncated").GetProperty("routes").GetString());
        Assert.Equal(CheckContract.MaxRoutes, ran.Routes.Length);
        Assert.All(ran.Routes, route =>
        {
            Assert.Equal("agree", route.GetProperty("note").GetString());
            Assert.Empty(route.GetProperty("reads").EnumerateArray());
        });
        AssertReadable(ran);
    }

    // Over 64 KB with every cut made (sixteen long premises, eight shots of a long address over three attempts): no
    // verdict file, line 1 says verdict not written, a line says over-cap, and the exit is the verdict's own.
    [Fact]
    public async Task Cap_OverWithEveryCutMade_IsNotWrittenAndSaysOverCapAsync()
    {
        CheckOutcome outcome = await OverCapAsync();

        Assert.Null(outcome.VerdictPath);
        Assert.Equal(4, outcome.Exit);
        Assert.StartsWith("check c1: unverified ", outcome.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith(" verdict not written", outcome.Lines[0], StringComparison.Ordinal);
        Assert.Contains("verdict file not written: over-cap", outcome.Lines, StringComparer.Ordinal);
        string results = Path.Combine(_state.Path, "checks", "results");
        Assert.False(Directory.Exists(results) && Directory.EnumerateFiles(results, "*.json").Any(), results);
    }

    // The run of the over-cap row: the open stalls in every attempt, so its eight shots of a long address are not-run in
    // each of three attempts; sixteen long premises and a long claim.
    private async Task<CheckOutcome> OverCapAsync()
    {
        CheckHosts hosts = new CheckHosts().On("open SO301000", "site timeout: http://h/SO301000", 4);
        string addr = string.Concat(Enumerable.Repeat(_cyrillic, 4))[..PlanContract.MaxFieldChars];
        string evidence = "\"evidence\":["
            + string.Join(',', Enumerable.Range(1, CheckContract.MaxEvidence).Select(n => "{\"id\":\"e" + n.ToString(CultureInfo.InvariantCulture) + "\",\"after\":\"s2\",\"addr\":\"" + addr + "\"}"))
            + "],";
        string json = Doc(Premises(CheckContract.MaxPremises) + evidence + Limits(), claim: "\"" + Claim() + "\"");
        CheckOutcome outcome = await CheckController.RunAsync(
            Compiled(json, PlanKit.Nonce), _state.Path, session => hosts.For(session), hosts.Clock, hosts.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
        return outcome;
    }

    // check report reads the file: exit 0, its first line line 1 of the run without its path, within its cap.
    private void AssertReadable(CheckRan ran)
    {
        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: false);

        Assert.Equal(0, report.Exit);
        Assert.Equal(ran.VerdictPath, report.VerdictPath);
        Assert.Equal(ran.First[..ran.First.LastIndexOf(" verdict ", StringComparison.Ordinal)], report.Lines[0]);
        Assert.InRange(report.Lines.Sum(line => line.Length + 1), 1, CheckContract.MaxReportChars);
    }

    // The check of the cap rows: s2 reads Order.Status wanting Open; eight field routes for s2, each of ten reads of
    // Order.R<n> wanting the Cyrillic value, every host answering it; premises of long Cyrillic text when asked.
    private static (string Json, CheckHosts Hosts) Routes(int premises)
    {
        CheckHosts hosts = Green();
        List<string> routes = [];
        for (int route = 1; route <= CheckContract.MaxRoutes; route++)
        {
            List<string> reads = [];
            for (int read = 0; read < CheckContract.MaxRouteSteps; read++)
            {
                string n = ((route * 10) + read).ToString(CultureInfo.InvariantCulture);
                reads.Add(Get("v" + n, "Order.R" + n, _cyrillic));
                _ = hosts.On("get Order.R" + n, PageText.Quote(_cyrillic, 200));
            }

            routes.Add(Route("s2", "field", string.Join(',', reads)));
        }

        string json = Doc(Premises(premises) + Verify([.. routes]) + "," + Limits(), claim: "\"" + Claim() + "\"");
        return (json, hosts);
    }

    // The premises member (with its trailing comma) of n premises of long Cyrillic text and src; empty for none.
    private static string Premises(int count)
    {
        if (count is 0)
        {
            return string.Empty;
        }

        string text = string.Concat(Enumerable.Repeat(_cyrillic, 3))[..CheckContract.MaxPremiseTextChars];
        string src = string.Concat(Enumerable.Repeat(_cyrillic, 2))[..CheckContract.MaxSrcChars];
        return "\"premises\":["
            + string.Join(',', Enumerable.Range(1, count).Select(n => Premise("p" + n.ToString(CultureInfo.InvariantCulture), text, "code", src)))
            + "],";
    }

    private static string Claim() => string.Concat(Enumerable.Repeat(_cyrillic, 3))[..CheckContract.MaxClaimChars];
}
