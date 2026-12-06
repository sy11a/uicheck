using System.Text.RegularExpressions;
using Uicheck.Acuui;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The reads the layer makes for an open, each in a lab of its own (the layer keeps the site map and the probed screens
// for the life of the host) on a clock the test moves: a form screen is probed once per host and never reads the site
// map; a dashboard id reads the site map once; an id the map does not list reads it once more, only when the map is
// 10 s old; a site map that cannot be read refuses the id and is not kept.
public sealed partial class AcuuiSiteMapFlowTests
{
    private const string SiteMapPath = "/" + DashboardLab.SiteMapPath;
    private const string Unknown = "DBNONE01";

    [GeneratedRegex("^opened SO301000 build=p\"[0-9a-f]{8}\"$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex OpenedForm { get; }

    private static async Task<(LabHost Lab, ManualTime Time)> StartAsync()
    {
        ManualTime time = new();
        LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new AcuuiLayer(time)));
        return (lab, time);
    }

    private static string Lower(string guid) => guid.ToLowerInvariant();

    // The reads of the site map since the given count of the log.
    private static int SiteMapReads(LabHost lab, int seen) =>
        lab.Fixture.RequestLog.Skip(seen).Count(request => request.Path is SiteMapPath);

    // The GETs of the page of a screen id that are no navigation (the probe of the layer) since the given count.
    private static int Probes(LabHost lab, int seen, string screen) =>
        lab.Fixture.RequestLog.Skip(seen).Count(request => request.Path == "/Scripts/Screens/" + screen + ".html" && !request.Navigation);

    // The navigations of the page since the given count of the log: the login probe of the host left out.
    private static int Navigations(LabHost lab, int seen) =>
        lab.Fixture.RequestLog.Skip(seen).Count(request => request.Navigation && !request.Path.StartsWith("/__login/", StringComparison.Ordinal));

    // A form screen opens as it always did, reads no site map, and is probed once for the host, whatever the session.
    [Fact]
    public async Task Open_AFormScreen_IsProbedOncePerHostAndReadsNoSiteMapAsync()
    {
        (LabHost lab, _) = await StartAsync();
        await using (lab)
        {
            int seen = lab.Fixture.RequestLog.Count;

            HostReply first = await lab.AskAsync("f-1", "open", "SO301000");
            HostReply second = await lab.AskAsync("f-2", "open", "SO301000");
            HostReply query = await lab.AskAsync("f-2", "open", "SO301000?OrderType=SO");

            Assert.Matches(OpenedForm, first.Line);
            Assert.Equal(0, first.Code);
            Assert.Matches(OpenedForm, second.Line);
            Assert.Equal(0, query.Code);
            Assert.DoesNotContain(";", query.Line, StringComparison.Ordinal);
            Assert.Equal(1, Probes(lab, seen, "SO301000"));
            Assert.Equal(0, SiteMapReads(lab, seen));
        }
    }

    // An id the site map does not list: refused, no navigation; the site map is read once (its first read), read again
    // once when it is 10 s old, and not again while that read is young.
    [Fact]
    public async Task Open_AnIdNoOneServes_IsRefusedAfterOneRereadOfAnOldMapAsync()
    {
        (LabHost lab, ManualTime time) = await StartAsync();
        await using (lab)
        {
            HostReply start = await lab.AskAsync("u", "open", "/__controls");
            Assert.True(start.Code is 0, start.Line);
            int seen = lab.Fixture.RequestLog.Count;

            HostReply fresh = await lab.AskAsync("u", "open", Unknown);
            int freshReads = SiteMapReads(lab, seen);
            time.Advance(TimeSpan.FromSeconds(11));
            int old = lab.Fixture.RequestLog.Count;
            HostReply afterAge = await lab.AskAsync("u", "open", Unknown);
            int oldReads = SiteMapReads(lab, old);
            int young = lab.Fixture.RequestLog.Count;
            HostReply again = await lab.AskAsync("u", "open", Unknown);
            int youngReads = SiteMapReads(lab, young);

            HostReply refused = new("no screen or dashboard for " + Unknown, 3);
            Assert.Equal(refused, fresh);
            Assert.Equal(refused, afterAge);
            Assert.Equal(refused, again);
            Assert.Equal((1, 1, 0), (freshReads, oldReads, youngReads));
            Assert.Equal(3, Probes(lab, seen, Unknown));
            Assert.Equal(0, Navigations(lab, seen));
        }
    }

    // A dashboard added to the site map after its first read is found by the reread of a miss, once the map is 10 s old;
    // a dashboard of the map read before opens without a probe.
    [Fact]
    public async Task Open_ADashboardAddedAfterTheFirstRead_IsFoundByTheRereadAsync()
    {
        (LabHost lab, ManualTime time) = await StartAsync();
        await using (lab)
        {
            HostReply first = await lab.AskAsync("l", "open", DashboardLab.CustomerViewId);
            Assert.True(first.Code is 0, first.Line);
            await lab.Fixture.AddLateDashboardAsync();
            int seen = lab.Fixture.RequestLog.Count;

            HostReply known = await lab.AskAsync("l", "open", DashboardLab.SecondId);
            HostReply young = await lab.AskAsync("l", "open", DashboardLab.LateId);
            int youngReads = SiteMapReads(lab, seen);
            time.Advance(TimeSpan.FromSeconds(10));
            int old = lab.Fixture.RequestLog.Count;
            HostReply late = await lab.AskAsync("l", "open", DashboardLab.LateId);

            Assert.Equal(0, known.Code);
            Assert.Equal(0, Probes(lab, seen, DashboardLab.SecondId));
            Assert.Equal(new HostReply("no screen or dashboard for " + DashboardLab.LateId, 3), young);
            Assert.Equal(0, youngReads);
            Assert.Equal(
                new HostReply("opened " + DashboardLab.LateId + " dashboard=p\"" + DashboardLab.LateTitle + "\" guid=" + Lower(DashboardLab.LateGuid), 0),
                late);
            Assert.Equal(1, SiteMapReads(lab, old));
            Assert.Contains(
                lab.Fixture.RequestLog.Skip(old),
                request => request.Navigation && request.Path is "/" + DashboardLab.PagePath && request.Query == "?id=" + Lower(DashboardLab.LateGuid));
        }
    }

    // A site map that answers 500 cannot be read: the id is refused without a navigation, and the failed read is not
    // kept. It is not run again for 10 s, so the URL of a dashboard opened meanwhile reads no map and opens with its title
    // unknown; once the failure is 10 s old the next open reads the map again.
    [Fact]
    public async Task Open_WhileTheSiteMapAnswers500_IsNotReadableAndNotKeptAsync()
    {
        (LabHost lab, ManualTime time) = await StartAsync();
        await using (lab)
        {
            HostReply start = await lab.AskAsync("e", "open", "/__controls");
            Assert.True(start.Code is 0, start.Line);
            await lab.Fixture.FailSiteMapAsync();
            int seen = lab.Fixture.RequestLog.Count;

            HostReply failed = await lab.AskAsync("e", "open", DashboardLab.CustomerViewId);
            int navigations = Navigations(lab, seen);
            int afterFailed = lab.Fixture.RequestLog.Count;
            HostReply url = await lab.AskAsync("e", "open", DashboardLab.PagePath + "?id=" + DashboardLab.CustomerViewGuid);
            int urlReads = SiteMapReads(lab, afterFailed);
            await lab.Fixture.ResetSwitchesAsync();
            time.Advance(TimeSpan.FromSeconds(10));
            HostReply repaired = await lab.AskAsync("e", "open", DashboardLab.CustomerViewId);

            Assert.Equal(new HostReply("site map not readable", 3), failed);
            Assert.Equal(0, navigations);
            Assert.Equal(0, urlReads);
            Assert.Equal(0, url.Code);
            Assert.EndsWith(" dashboard=unknown guid=" + Lower(DashboardLab.CustomerViewGuid), url.Line, StringComparison.Ordinal);
            Assert.Equal(0, repaired.Code);
            Assert.Contains("dashboard=p\"" + DashboardLab.CustomerViewTitle + "\"", repaired.Line, StringComparison.Ordinal);
        }
    }

    // A screen id a probe found served opens as the screen for the life of the host, even when a site map read since
    // lists a dashboard for it: no probe, no read of the map, no dashboard tag, and the build of the screen page in the
    // answer.
    [Fact]
    public async Task Open_AProbedScreenTheMapListsLaterAsADashboard_StillOpensTheScreenAsync()
    {
        (LabHost lab, _) = await StartAsync();
        await using (lab)
        {
            HostReply first = await lab.AskAsync("s", "open", DashboardLab.ScreenId);
            await lab.Fixture.ShadowScreenAsync();
            HostReply url = await lab.AskAsync("s", "open", DashboardLab.PagePath + "?id=" + DashboardLab.ShadowGuid);
            int seen = lab.Fixture.RequestLog.Count;

            HostReply again = await lab.AskAsync("s", "open", DashboardLab.ScreenId);

            Assert.Matches(OpenedForm, first.Line);
            // The map the URL read lists the dashboard of the screen id.
            Assert.EndsWith(" dashboard=p\"" + DashboardLab.ShadowTitle + "\" guid=" + Lower(DashboardLab.ShadowGuid), url.Line, StringComparison.Ordinal);
            Assert.Equal(0, again.Code);
            Assert.Matches(OpenedForm, again.Line);
            Assert.Equal(0, Probes(lab, seen, DashboardLab.ScreenId));
            Assert.Equal(0, SiteMapReads(lab, seen));
        }
    }

    // Every GET the layer makes itself, the probe of a screen and the read of the site map, asks for no compression.
    [Fact]
    public async Task Open_TheGetsOfTheLayer_AskForNoCompressionAsync()
    {
        (LabHost lab, _) = await StartAsync();
        await using (lab)
        {
            int seen = lab.Fixture.RequestLog.Count;

            HostReply screen = await lab.AskAsync("c", "open", DashboardLab.ScreenId);
            HostReply dashboard = await lab.AskAsync("c", "open", DashboardLab.CustomerViewId);
            List<FixtureRequest> gets =
            [
                .. lab.Fixture.RequestLog.Skip(seen).Where(request => !request.Navigation
                    && (request.Path is SiteMapPath
                        || request.Path == "/Scripts/Screens/" + DashboardLab.ScreenId + ".html"
                        || request.Path == "/Scripts/Screens/" + DashboardLab.CustomerViewId + ".html")),
            ];

            Assert.Equal(0, screen.Code);
            Assert.Equal(0, dashboard.Code);
            Assert.Equal(3, gets.Count);
            Assert.All(gets, request => Assert.Equal("identity", request.AcceptEncoding));
        }
    }

    // A site map one byte over 8 MiB (sent without a length) cannot be read.
    [Fact]
    public async Task Open_WhileTheSiteMapIsTooLarge_IsNotReadableAsync()
    {
        (LabHost lab, _) = await StartAsync();
        await using (lab)
        {
            await lab.Fixture.PadSiteMapAsync();
            int seen = lab.Fixture.RequestLog.Count;

            HostReply open = await lab.AskAsync("b", "open", DashboardLab.CustomerViewId);

            Assert.Equal(new HostReply("site map not readable", 3), open);
            Assert.Equal(1, SiteMapReads(lab, seen));
            Assert.Equal(0, Navigations(lab, seen));
        }
    }

    // The login ended on the site: the site map redirects to the login page, which the layer does not follow.
    [Fact]
    public async Task Open_AfterTheLoginEnded_TheRedirectedSiteMapIsNotReadableAsync()
    {
        (LabHost lab, _) = await StartAsync();
        await using (lab)
        {
            HostReply start = await lab.AskAsync("o", "open", "/__controls");
            Assert.True(start.Code is 0, start.Line);
            lab.Fixture.InvalidateLoginSessions();
            int seen = lab.Fixture.RequestLog.Count;

            HostReply open = await lab.AskAsync("o", "open", DashboardLab.CustomerViewId);

            Assert.Equal(new HostReply("site map not readable", 3), open);
            Assert.Equal(1, SiteMapReads(lab, seen));
            Assert.DoesNotContain(lab.Fixture.RequestLog.Skip(seen), request => request.Path is "/__login/home" && !request.Navigation);
        }
    }
}
