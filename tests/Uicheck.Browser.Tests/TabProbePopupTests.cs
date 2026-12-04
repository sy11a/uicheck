using Uicheck.Core.Host;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The probe of the login on a page that opens popups as soon as it runs: a plain popup, one opened with noopener, and
// one that opens a popup of its own. The probe page shows its element only once each of the four told the fixture its
// document loaded, so the probe cannot end before every popup ran in its page, however slow the browser. The page of
// the probe is the core's own, and so is every page it opens and every page those open: none is ever a tab of the
// session, and no answer names one. In a lab of its own, whose profile probes that page.
public sealed class TabProbePopupTests
{
    // The time the list of the tabs is read after the first answer: a popup the browser reports late shows in it.
    private static readonly TimeSpan _watch = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task Probe_ThePopupsOfTheProbePageAndTheirs_NeverBecomeTabsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            shape: profile => profile with
            {
                LoginProbe = new SiteLoginProbe { Url = new Uri(profile.BaseUrl, FixtureServer.TabsProbePath), Selector = "#signed-in" },
            });
        const string s = "probe-popups";
        string main = Origin(lab) + FixtureServer.TabsPath;

        HostReply open = await AskAsync(lab, s, "open", FixtureServer.TabsPath);

        Assert.True(open.Code is 0, open.Line);
        List<string> notes = [.. Notes(open.Line)];
        string[] loaded = [.. lab.Fixture.RequestLog
            .Where(request => request.Path == FixtureServer.TabsProbeLoadedPath)
            .Select(request => request.Query[..request.Query.IndexOf('&', StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["?n=grand", "?n=noopener", "?n=parent", "?n=plain"], loaded);

        long began = TimeProvider.System.GetTimestamp();
        List<string> lists = [];
        do
        {
            HostReply tabs = await AskAsync(lab, s, "tabs");
            notes.AddRange(Notes(tabs.Line));
            lists.Add(Own(tabs.Line));
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
        while (TimeProvider.System.GetElapsedTime(began) < _watch);

        Assert.Empty(notes);
        Assert.All(lists, list => Assert.Equal("1 tab, current t1: t1 " + main, list));
    }
}
