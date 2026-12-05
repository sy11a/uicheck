using System.Text.Json;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck plan run` end to end on the calls lab of the site lab, signed in, as PlanRunFlowTests: a net step on an
// answer whose body the page never reads (#unread) waits for the body as long as the net command does, then reads the
// bare word pending. The value was not read, so the step fails as net, even when it expects not-json.
[Collection("console")]
public sealed class PlanNetFlowTests : IAsyncLifetime
{
    private const string Id = "calls-unread";

    private const string Session = "plan-" + Id;

    private const string Plan =
        "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"id\":\"" + Id + "\",\"steps\":["
        + "{\"id\":\"s1\",\"cmd\":\"net\",\"glob\":\"*__calls/ping*\",\"path\":\"pong\",\"expect\":{\"value\":\"not-json\"}}]}";

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    private SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    private int Requests() => Lab.Fixture.RequestedPaths.Count(seen => seen == FixtureServer.CallsPingPath);

    [Fact]
    public async Task PlanRun_ANetValueWhoseBodyNeverComesIn_FailsAsNetThoughItExpectsNotJsonAsync()
    {
        Assert.Equal(0, (await Lab.AskAsync(Session, "open", FixtureServer.CallsPath)).Code);
        int before = Requests();
        Assert.Equal(0, (await Lab.AskAsync(Session, "act", "css:#unread")).Code);
        for (int attempt = 0; attempt < 200 && Requests() <= before; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(Requests() > before, "the fixture never saw the request of #unread");
        await Task.Delay(500, TestContext.Current.CancellationToken);

        (int code, string[] lines) = Run(Plan);

        Assert.Equal(1, code);
        Assert.Matches("^plan " + Id + @": 0/1 pass 1 fail \(s1 net\) 0 skip \d+\.\ds exit 1" + CliSandbox.ResultTailPattern("lab", Id), lines[0]);
        using JsonDocument result = JsonDocument.Parse(
            await File.ReadAllBytesAsync(_sandbox.ResultPathOf("lab", lines[0]), TestContext.Current.CancellationToken));
        JsonElement s1 = Assert.Single(result.RootElement.GetProperty("steps").EnumerateArray());
        Assert.Equal(("s1", "fail", "net"), (s1.GetProperty("id").GetString(), s1.GetProperty("status").GetString(), s1.GetProperty("why").GetString()));
        Assert.EndsWith(" pong=pending", s1.GetProperty("answer").GetString(), StringComparison.Ordinal);
    }

    // One plan run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) Run(string plan)
    {
        string file = Path.Combine(_sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, plan);
        (int code, string output, string error) = _sandbox.Run(["plan", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
