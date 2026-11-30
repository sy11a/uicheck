using System.Globalization;
using System.Runtime.ExceptionServices;
using Uicheck.Cli.Tests;
using Xunit;

namespace Uicheck.Cli.Fault.Tests;

// The one run the rows of CheckRunCutSaveFlowTests assert on: a lab of its own, the cut save switched on, the site
// stalled, and one check of an open of TB301000, a set, a save, a stall and a read, while a watcher counts the save
// requests 5 s after the stall was asked for. The first row that asks starts it (in its own test context, so a lab that
// cannot start here skips the row); the other gets the same outcome. The lab lives until the class is done.
public sealed class CutSaveRun : IAsyncDisposable
{
    internal const string SavePath = "/api/screen/TB301000/save";

    private const string Claim = "Zq9claim the fixture answers";

    private SignedInLab? _lab;
    private (int Code, string[] Lines, int? DuringStall)? _outcome;
    private ExceptionDispatchInfo? _failed;

    internal CliSandbox Sandbox { get; } = new();

    internal SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    internal string Results => Path.Combine(Sandbox.StateOf("lab"), "plans", "results");

    // The outcome of the run: its exit code, its stdout lines, and the save requests counted during the stall. The rows
    // of the class run one at a time; a run that failed (or skipped) fails (or skips) every row the same way.
    internal async Task<(int Code, string[] Lines, int? DuringStall)> RanAsync()
    {
        _failed?.Throw();
        if (_outcome is null)
        {
            try
            {
                _outcome = await RunAsync();
            }
            catch (Exception exception)
            {
                _failed = ExceptionDispatchInfo.Capture(exception);
                throw;
            }
        }

        return _outcome.Value;
    }

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        Sandbox.Dispose();
    }

    private static string Stall(string id) => "{\"id\":\"" + id + "\",\"cmd\":\"open\",\"addr\":\"/__stall\"}";

    private static string Limits(int attempts, int backoff)
    {
        return "\"limits\":{\"attempts\":" + attempts.ToString(CultureInfo.InvariantCulture)
            + ",\"backoff_s\":" + backoff.ToString(CultureInfo.InvariantCulture) + "}";
    }

    // A plan of the site lab.
    private static string Plan(string id, string targets, string steps, string more)
    {
        return "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"id\":\"" + id + "\",\"targets\":[" + targets + "]" + more
            + ",\"steps\":[" + steps + "]}";
    }

    // A check of the site lab around a plan, with more keys (JSON members, no leading comma).
    private static string Check(string id, string plan, string more) =>
        "{\"contract\":\"uicheck-check/1\",\"id\":\"" + id + "\",\"claim\":\"" + Claim + "\"," + more + ",\"plan\":" + plan + "}";

    private async Task<(int Code, string[] Lines, int? DuringStall)> RunAsync()
    {
        _lab = await SignedInLab.StartAsync(Sandbox);
        int? duringStall = null;
        string check = await CutSaveCheckAsync();
        using CancellationTokenSource stop = new();
        Task watcher = Task.Run(
            async () =>
            {
                while (!stop.IsCancellationRequested && !Lab.Fixture.RequestedPaths.Contains("/__stall", StringComparer.Ordinal))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, CancellationToken.None);
                }

                if (stop.IsCancellationRequested)
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(5), TimeProvider.System, CancellationToken.None);
                duringStall = Lab.Fixture.RequestedPaths.Count(path => path is SavePath);
            },
            CancellationToken.None);
        string file = Path.Combine(Sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(file, check, TestContext.Current.CancellationToken);
        (int code, string output, string error) = Sandbox.Run(["check", "run", file]);
        await stop.CancelAsync();
        await watcher;

        // Nothing goes to stderr.
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries), duringStall);
    }

    // The cut save switched on, the site stalled, and the check of an open of TB301000, a set, a save, a stall and a read.
    private async Task<string> CutSaveCheckAsync()
    {
        await Lab.Fixture.CutSaveAnswerAsync();
        Lab.Fixture.StallDelay = TimeSpan.FromMinutes(2);
        string steps = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"TB301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"{desc}\"},"
            + "{\"id\":\"s3\",\"cmd\":\"act\",\"addr\":\"Save\"}," + Stall("s4") + ","
            + "{\"id\":\"s5\",\"cmd\":\"get\",\"addr\":\"Order.Description\",\"expect\":{\"value\":\"{desc}\"}}";
        string plan = Plan("cut-plan", "\"TB301000\",\"/__stall\"", steps, ",\"data\":{\"desc\":\"lab {nonce}\"}");
        return Check("so-cut", plan, "\"before\":\"none\"," + Limits(3, 1));
    }
}
