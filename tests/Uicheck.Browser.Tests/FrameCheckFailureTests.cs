using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Browser.Tests;

// The answer of a command whose check of a frame the driver refused (its engine is not registered): the host drives
// every page with the engine, so the failure comes from a command of the tests named as the command it stands for, a
// command of the browser like any other, run in the session by the probe of the lab. The answer is command failed with
// the name of the command, exit 3, at once; the text of the failure never reaches it, the driver is not asked whether
// it still answers (the failure explains itself), and the page of the session stays.
public sealed class FrameCheckFailureTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Theory]
    [InlineData("frame")]
    [InlineData("get")]
    public async Task Failure_OfTheCheckOfAFrame_IsCommandFailedAtOnceAndThePageStaysAsync(string name)
    {
        string s = "frame-check-" + name;
        Assert.Equal(0, (await _lab.AskAsync(s, "open", "/")).Code);
        int contexts = _lab.Counting!.OpenedContexts;
        int checks = _lab.Counting.DriverChecks;
        _lab.Probe = async (session, cancellationToken) =>
            await new RefusedCheckCommand(_lab.Browser, name).RunAsync(session, [], cancellationToken);

        HostReply failed = await _lab.AskAsync(s, "__probe");
        HostReply next = await _lab.AskAsync(s, "get", "css:#desc");

        Assert.Equal(("command failed: " + name, 3), (failed.Line, failed.Code));
        Assert.Equal(checks, _lab.Counting.DriverChecks);
        Assert.Equal(0, next.Code);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
        Assert.Equal(contexts, _lab.Counting.OpenedContexts);
    }

    // A command of the browser whose check of a frame the driver refused.
    private sealed class RefusedCheckCommand(IHostBrowser host, string name) : BrowserCommand(host)
    {
        public override string Name => name;

        protected override Task<Answer> RunInPageAsync(HostSession session, string[] args, CancellationToken cancellationToken) =>
            throw new FrameCheckException("the driver refused the check of a frame: Unknown engine \"uicheck-reach\"");
    }
}
