using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A click whose handler keeps the page busy longer than the click may take (the #slow button of the reads lab, 11 s
// against the 10 s of the click): the act cannot tell whether the click was delivered, and says so in fixed words with
// the exit of a timeout. One test, in a lab of its own, and bounded: the page is busy for the whole of it.
public sealed class ActTimeoutTests
{
    private const int Limit = 90_000;

    [Fact(Timeout = Limit)]
    public async Task Act_AClickWhoseHandlerOutlastsTheClick_SaysTheClickMayHaveBeenDeliveredAsync()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("slow", "open", FixtureServer.ReadsPath)).Code);

        HostReply reply = await lab.AskAsync("slow", "act", "css:#slow")
            .WaitAsync(TimeSpan.FromSeconds(60), TimeProvider.System, cancellationToken);

        Assert.Equal("timeout: act (the click may have been delivered: check before repeating)", reply.Line);
        Assert.Equal(4, reply.Code);
    }
}
