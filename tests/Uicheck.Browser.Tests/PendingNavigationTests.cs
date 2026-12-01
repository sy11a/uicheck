using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A commit is a new document only when its URL is the URL of the navigation of the main frame on its way (its last
// redirect hop). A change of the URL in place by the old document while that navigation is on its way leaves it
// waiting, and a navigation that never comes (answered 204) never makes a later change in place a new document. The
// server of the fixture sets the order: the old document changes its URL only once the server has the request of the
// navigation, and the held navigation is answered only once the old document has changed its URL.
public sealed class PendingNavigationTests
{
    private const string Open = "open";
    private const string Query = "?id=1";
    private const string Nav = FixtureServer.NavPath;

    // The longest the page may take to show the document a navigation led to.
    private static readonly TimeSpan _navigationWait = TimeSpan.FromSeconds(15);

    private static string Origin(LabHost lab) => lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);

    private static string Restarted(LabHost lab, string path) =>
        "page restarted: reopened " + Origin(lab) + path + ", marks lost; ";

    // The queries the requests of a path came with, in their order.
    private static string[] Queries(LabHost lab, string path) =>
        [.. lab.Fixture.RequestLog.Where(request => request.Path == path).Select(request => request.Query)];

    private static int Requests(LabHost lab, string path) => lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // No answer shows the query of the page.
    private static void NoQueryShown(params HostReply[] replies) =>
        Assert.All(replies, reply => Assert.DoesNotContain("id=1", reply.Line, StringComparison.Ordinal));

    // The session on the page of the navigation lab, loaded with its query, which it keeps.
    private static async Task<HostReply> OpenWithQueryAsync(LabHost lab, string session)
    {
        HostReply open = await lab.AskAsync(session, Open, Nav + Query);
        Assert.Equal(0, open.Code);
        HostReply served = await lab.AskAsync(session, "get", "css:#served");
        Assert.Contains("with query", served.Line, StringComparison.Ordinal);
        Assert.Equal([Query], Queries(lab, Nav));
        return open;
    }

    // Reads an element until it shows the text: the page has come where the test led it.
    private static async Task<HostReply> ShowsAsync(LabHost lab, string session, string css, string text)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply reply = await lab.AskAsync(session, "get", css);
            if ((reply.Code is 0 && reply.Line.Contains(text, StringComparison.Ordinal))
                || TimeProvider.System.GetElapsedTime(start) >= _navigationWait)
            {
                Assert.True(reply.Code is 0, reply.Line);
                Assert.Contains(text, reply.Line, StringComparison.Ordinal);
                return reply;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    // Reads the request log until the page posted to the path.
    private static async Task PostedAsync(LabHost lab, string path)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            int posted = Requests(lab, path);
            if (posted > 0 || TimeProvider.System.GetElapsedTime(start) >= _navigationWait)
            {
                Assert.Equal(1, posted);
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    // The held navigation to the bare path, the change in place of the old document while it was held, and the new
    // document on the bare path.
    private static async Task<HostReply> SlowNavigationAsync(LabHost lab, string session, string button)
    {
        HostReply act = await lab.AskAsync(session, "act", "css:" + button);
        Assert.Equal(0, act.Code);
        _ = await ShowsAsync(lab, session, "css:#served", "bare");

        // the old document changed its URL before the server answered the navigation
        Assert.Equal(1, Requests(lab, FixtureServer.NavReplacedPath));
        Assert.Equal([Query, string.Empty], Queries(lab, Nav));
        return act;
    }

    [Fact]
    public async Task SlowNavigationToTheBarePath_OldDocumentChangesItsUrlMeanwhile_RestartComesBackBareAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await OpenWithQueryAsync(lab, "n");
        HostReply act = await SlowNavigationAsync(lab, "n", "#slow-same");

        Assert.Equal("page gone", (await lab.AskAsync("n", "__page-gone")).Line);
        HostReply restarted = await lab.AskAsync("n", "get", "css:#served");

        Assert.Equal(0, restarted.Code);
        Assert.StartsWith(Restarted(lab, Nav), restarted.Line, StringComparison.Ordinal);
        Assert.Contains("bare", restarted.Line, StringComparison.Ordinal);
        Assert.Equal([Query, string.Empty, string.Empty], Queries(lab, Nav));
        NoQueryShown(open, act, restarted);
    }

    [Fact]
    public async Task SlowNavigationToTheBarePath_OldDocumentChangesItsUrlMeanwhile_CacheClearReopensBareAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await OpenWithQueryAsync(lab, "n");
        HostReply act = await SlowNavigationAsync(lab, "n", "#slow-same");

        HostReply clear = await lab.AskAsync("n", "cache", "clear");
        HostReply served = await lab.AskAsync("n", "get", "css:#served");

        Assert.Equal(0, clear.Code);
        Assert.Equal("cache cleared origin=" + Origin(lab) + " context=new", clear.Line);
        Assert.Contains("bare", served.Line, StringComparison.Ordinal);
        Assert.Equal([Query, string.Empty, string.Empty], Queries(lab, Nav));
        NoQueryShown(open, act, clear, served);
    }

    [Fact]
    public async Task SlowNavigationToTheBarePath_OldDocumentChangesItsUrlToThatBarePath_RestartComesBackBareAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await OpenWithQueryAsync(lab, "n");
        HostReply act = await SlowNavigationAsync(lab, "n", "#slow-bare");

        Assert.Equal("page gone", (await lab.AskAsync("n", "__page-gone")).Line);
        HostReply restarted = await lab.AskAsync("n", "get", "css:#served");

        Assert.Equal(0, restarted.Code);
        Assert.StartsWith(Restarted(lab, Nav), restarted.Line, StringComparison.Ordinal);
        Assert.Contains("bare", restarted.Line, StringComparison.Ordinal);
        Assert.Equal([Query, string.Empty, string.Empty], Queries(lab, Nav));
        NoQueryShown(open, act, restarted);
    }

    [Fact]
    public async Task NavigationAnsweredNoContent_ThenQueryDroppedInPlace_RestartComesBackWithTheQueryAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await OpenWithQueryAsync(lab, "n");

        // the page reads nothing once its frame asked for a document that never comes, so the request log tells that
        // the old document dropped its query
        HostReply act = await lab.AskAsync("n", "act", "css:#nocontent");
        await PostedAsync(lab, FixtureServer.NavReplacedPath);
        Assert.Equal(1, Requests(lab, FixtureServer.NavNoContentPath));

        Assert.Equal("page gone", (await lab.AskAsync("n", "__page-gone")).Line);
        HostReply restarted = await lab.AskAsync("n", "get", "css:#served");

        Assert.Equal(0, act.Code);
        Assert.Equal(0, restarted.Code);
        Assert.StartsWith(Restarted(lab, Nav), restarted.Line, StringComparison.Ordinal);
        Assert.Contains("with query", restarted.Line, StringComparison.Ordinal);
        Assert.Equal([Query, Query], Queries(lab, Nav));
        NoQueryShown(open, act, restarted);
    }

    [Fact]
    public async Task RedirectsEndingOnTheBarePath_RestartComesBackBareAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await OpenWithQueryAsync(lab, "n");

        HostReply act = await lab.AskAsync("n", "act", "css:#redirect");
        HostReply bare = await ShowsAsync(lab, "n", "css:#served", "bare");
        Assert.Equal(1, Requests(lab, FixtureServer.NavRedirectPath));
        Assert.Equal(1, Requests(lab, FixtureServer.NavHopPath));

        Assert.Equal("page gone", (await lab.AskAsync("n", "__page-gone")).Line);
        HostReply restarted = await lab.AskAsync("n", "get", "css:#served");

        Assert.Equal(0, act.Code);
        Assert.Equal(0, restarted.Code);
        Assert.StartsWith(Restarted(lab, Nav), restarted.Line, StringComparison.Ordinal);
        Assert.Contains("bare", restarted.Line, StringComparison.Ordinal);
        Assert.Equal([Query, string.Empty, string.Empty], Queries(lab, Nav));
        // the restart reopened the bare path itself, not a hop of the redirects
        Assert.Equal(1, Requests(lab, FixtureServer.NavRedirectPath));
        NoQueryShown(open, act, bare, restarted);
    }
}
