using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// The login probe tells a site that did not answer in time (site timeout, exit 4) from a failed connection, which
// goes once more after 2 s (site unavailable, exit 3, when the second try fails too). The probe runs here as
// `uicheck login <site> --check` runs it (SiteLogin.CheckAsync), on the login state of the lab and a probe URL of the
// row, with a short probe time. Counted in the requests of the probe page the fixture saw: the browser of the check is
// fresh, its connection to the site too, and it does not repeat a cut request by itself (it does on a connection it
// reused, see RetriedOpenTests): one try is one request.
public sealed class LoginProbeRetryTests
{
    // The probe time of a row that waits for a page that never comes, or for an element that is not there.
    private static readonly TimeSpan _short = TimeSpan.FromSeconds(1);

    // The probe time of a row whose page comes.
    private static readonly TimeSpan _page = TimeSpan.FromSeconds(5);

    // The pause before the second try.
    private static readonly TimeSpan _pause = TimeSpan.FromSeconds(2);

    private static string Origin(LabHost lab) => lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);

    private static int Requests(LabHost lab, string path) => lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // The probe of the lab on another page of it, with the login state the lab signed in with.
    private static async Task<(Answer Answer, TimeSpan Took)> CheckAsync(LabHost lab, string probe, string selector, TimeSpan timeout)
    {
        SiteProfile profile = LabProfile.Make(lab.Fixture.BaseAddress, withBuild: false) with
        {
            LoginProbe = new SiteLoginProbe { Url = lab.Url(probe), Selector = selector },
        };
        long start = TimeProvider.System.GetTimestamp();
        Answer answer = await SiteLogin.CheckAsync(profile, lab.Paths, timeout, TestContext.Current.CancellationToken);
        return (answer, TimeProvider.System.GetElapsedTime(start));
    }

    [Fact]
    public async Task Probe_APageThatDoesNotComeInTime_IsASiteTimeoutWithTheOriginOnlyAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);

        (Answer answer, _) = await CheckAsync(lab, "/__hold?token=secret", "#signed-in", _short);

        Assert.Equal(ExitCode.Timeout, answer.Code);
        Assert.Equal("site timeout: " + Origin(lab), answer.Line);
        Assert.DoesNotContain("__hold", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("token", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("?", answer.Line, StringComparison.Ordinal);
        // A timeout is no failed connection: no second try.
        Assert.Equal(1, Requests(lab, "/__hold"));
    }

    [Fact]
    public async Task Probe_TheFirstConnectionCut_GoesOnceMoreAfterThePauseAndTheLoginIsAliveAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        lab.Fixture.FlakyDrops = 1;

        (Answer answer, TimeSpan took) = await CheckAsync(lab, "/__flaky", "#up", _page);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal("login ok: lab", answer.Line);
        // The first try: the cut request; the second try: the answered one.
        Assert.Equal(2, Requests(lab, "/__flaky"));
        Assert.True(took >= _pause, took.ToString());
    }

    [Fact]
    public async Task Probe_EveryConnectionCut_TriesTwiceThenSiteUnavailableAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        lab.Fixture.FlakyDrops = int.MaxValue;

        (Answer answer, TimeSpan took) = await CheckAsync(lab, "/__flaky?token=secret", "#up", _page);

        Assert.Equal(ExitCode.Unavailable, answer.Code);
        Assert.Equal("site unavailable: " + Origin(lab), answer.Line);
        // Two tries, no third.
        Assert.Equal(2, Requests(lab, "/__flaky"));
        Assert.True(took >= _pause, took.ToString());
    }

    [Fact]
    public async Task Probe_TheFirstConnectionCutThenAPageThatNeverComes_IsASiteTimeoutAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        lab.Fixture.FlakyDrops = 1;
        lab.Fixture.FlakyHolds = true;

        (Answer answer, TimeSpan took) = await CheckAsync(lab, "/__flaky?token=secret", "#up", _short);

        Assert.Equal(ExitCode.Timeout, answer.Code);
        Assert.Equal("site timeout: " + Origin(lab), answer.Line);
        Assert.Equal(2, Requests(lab, "/__flaky"));
        Assert.True(took >= _pause, took.ToString());
    }

    [Fact]
    public async Task Probe_ThePageComesWithoutTheElement_IsLoginExpiredAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        lab.Fixture.InvalidateLoginSessions();
        int before = Requests(lab, "/__login/home");

        (Answer answer, _) = await CheckAsync(lab, "/__login/home", "#signed-in", _short);

        Assert.Equal(ExitCode.Unavailable, answer.Code);
        Assert.Equal("login expired: run uicheck login lab", answer.Line);
        // The page came: no second try.
        Assert.Equal(1, Requests(lab, "/__login/home") - before);
    }

    // The probe of the host, when a session starts, on a browser that is up already: a site that answers at once is not
    // made to wait for the pause. The pause of the product comes only between a first try that failed and the second
    // try (of the probe and of the open alike), so a paused probe or open asks the fixture for its page twice: the new
    // session's command asks for the probe page once and for its page once. Counted, not timed: the time of the
    // command depends on the load of the machine, the count does not.
    [Fact]
    public async Task Probe_AHealthySite_GoesOnceAndWithoutThePauseAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        HostReply warm = await lab.AskAsync("warm", "open", "/");
        Assert.Equal(0, warm.Code);
        int probes = Requests(lab, "/__login/home");
        int pages = Requests(lab, "/");

        HostReply fresh = await lab.AskAsync("fresh", "open", "/");

        Assert.Equal(0, fresh.Code);
        Assert.Equal(1, Requests(lab, "/__login/home") - probes);
        Assert.Equal(1, Requests(lab, "/") - pages);
    }
}
