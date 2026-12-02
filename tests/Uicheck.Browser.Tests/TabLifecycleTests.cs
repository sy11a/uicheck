using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The tabs across the life of a session, each test in a lab of its own: a restart of the page or of the browser keeps
// only the current tab's URL as the new t1 and counts the others as lost; a layer that follows pages is given the
// page of every tab once. Without the tabs, a restart says nothing of other tabs and the layer never sees a popup.
public sealed class TabLifecycleTests
{
    // Three tabs, the second current: the main page, the child of #open and a blank one.
    private static async Task ThreeTabsAsync(LabHost lab, string session)
    {
        Assert.Equal(0, (await AskAsync(lab, session, "open", FixtureServer.TabsPath)).Code);
        Assert.Equal(0, (await AskAsync(lab, session, "act", "css:#open")).Code);
        Assert.Equal(0, (await AskAsync(lab, session, "act", "css:#empty")).Code);
        _ = await TabsUntilAsync(lab, session, "3 tabs,");
        Assert.Equal(0, (await AskAsync(lab, session, "tab", "t2")).Code);
        Assert.Equal("p\"child open\"", Own((await AskAsync(lab, session, "get", "css:#who")).Line));
    }

    // The page of the session is gone: the next command reopens the current tab's URL (its query too) as t1, and says
    // that the two other tabs are lost.
    [Fact]
    public async Task PageRestart_KeepsTheCurrentTabsUrlAsT1_AndCountsTheOthersLostAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        const string s = "tabs-page-restart";
        await ThreeTabsAsync(lab, s);

        Assert.Equal("page gone", (await AskAsync(lab, s, "__page-gone")).Line);
        HostReply get = await AskAsync(lab, s, "get", "css:#who");
        HostReply tabs = await AskAsync(lab, s, "tabs");

        string child = Origin(lab) + FixtureServer.TabsChildPath;
        Assert.Equal(0, get.Code);
        Assert.Equal("page restarted: reopened " + child + ", marks lost; p\"child open\"; 2 other tabs lost", get.Line);
        Assert.Equal("1 tab, current t1: t1 " + child, tabs.Line);
    }

    // The browser is gone: the same, with the head of a restart of the browser.
    [Fact]
    public async Task BrowserRestart_KeepsTheCurrentTabsUrlAsT1_AndCountsTheOthersLostAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        const string s = "tabs-browser-restart";
        await ThreeTabsAsync(lab, s);

        lab.Counting!.Gone();
        HostReply get = await AskAsync(lab, s, "get", "css:#who");
        HostReply tabs = await AskAsync(lab, s, "tabs");

        string child = Origin(lab) + FixtureServer.TabsChildPath;
        Assert.Equal(0, get.Code);
        Assert.Equal("browser restarted: reopened " + child + ", marks lost; p\"child open\"; 2 other tabs lost", get.Line);
        Assert.Equal("1 tab, current t1: t1 " + child, tabs.Line);
    }

    // A layer that follows pages is given the page of every tab once: the page of the session, a popup the site opened
    // (once its first document came, so the fixture had served it already) and a new tab of the agent (before it loads
    // anything). The page of the probe of the login is never given.
    [Fact]
    public async Task Layer_IsGivenEveryTabsPageOnceAsync()
    {
        ListeningLayer layer = new();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));
        layer.Loads = () => lab.Fixture.RequestLog.Count(request => request.Navigation && request.Path.StartsWith(FixtureServer.TabsPath, StringComparison.Ordinal));
        const string s = "tabs-layer";

        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.TabsPath)).Code);
        Assert.Equal(0, (await AskAsync(lab, s, "act", "css:#open")).Code);
        _ = await TabsUntilAsync(lab, s, "2 tabs,");
        int beforeNew = layer.Loads();
        HostReply opened = await AskAsync(lab, s, "tab", "new", FixtureServer.TabsPath);
        HostReply tabs = await AskAsync(lab, s, "tabs");

        Assert.Equal(0, opened.Code);
        Assert.StartsWith("3 tabs, current t3: ", tabs.Line, StringComparison.Ordinal);
        Assert.Equal(3, layer.Calls.Count);
        Assert.Equal(3, layer.Calls.Select(call => call.Page).Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.Equal(0, layer.Calls[0].LoadsBefore);
        Assert.Equal(2, layer.Calls[1].LoadsBefore);
        Assert.Equal(beforeNew, layer.Calls[2].LoadsBefore);
    }

    // A layer that cannot follow a popup: the popup is closed and said as unfollowed; the session goes on.
    [Fact]
    public async Task Layer_ThatCannotFollowAPopup_HasItClosedAndSaidAsync()
    {
        ListeningLayer layer = new() { ThrowAfter = 1 };
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));
        const string s = "tabs-layer-fails";

        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.TabsPath)).Code);
        HostReply act = await AskAsync(lab, s, "act", "css:#open");
        (HostReply tabs, List<string> notes) = await TabsUntilAsync(lab, s, "1 tab,");
        List<string> all = [.. Notes(act.Line), .. notes];

        Assert.Equal(0, act.Code);
        Assert.Contains("closed tab t2 (unfollowed)", all, StringComparer.Ordinal);
        Assert.Equal("1 tab, current t1: t1 " + Origin(lab) + FixtureServer.TabsPath, Own(tabs.Line));
        Assert.Equal("p\"main\"", Own((await AskAsync(lab, s, "get", "css:#who")).Line));
    }

    // A layer that knows nothing, keeps every default of ISiteLayer, and follows pages: it notes each page it is given
    // and how many page loads of the lab the fixture had seen then; it fails on the pages after the first ThrowAfter.
    private sealed class ListeningLayer : ISiteLayer, IPageListener
    {
        private readonly Lock _lock = new();
        private readonly List<(object Page, int LoadsBefore)> _calls = [];

        public int ThrowAfter { get; init; } = int.MaxValue;

        public Func<int> Loads { get; set; } = () => -1;

        public IReadOnlyList<(object Page, int LoadsBefore)> Calls
        {
            get
            {
                lock (_lock)
                {
                    return [.. _calls];
                }
            }
        }

        public string Name => "listening";

        public bool ForSite(SiteProfile profile) => true;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);

        public void Listen(IPage page)
        {
            int count;
            lock (_lock)
            {
                _calls.Add((page, Loads()));
                count = _calls.Count;
            }

            if (count <= ThrowAfter)
            {
                return;
            }

            throw new InvalidOperationException("the layer could not follow the page");
        }
    }
}
