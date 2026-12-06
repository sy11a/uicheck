using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The read of the navigation entry over the protocol of the browser, against a fake session: the main frame, a world of
// the read named uicheck-entry in it, and the script evaluated in that world, by value; no script of the page runs it.
// The session is attached for the read and detached after it, whether the read answered, failed, ran out of time or
// was stopped.
public sealed class NavigationEntryTests
{
    private const string Url = "http://h:1/Scripts/Screens/Dashboard.html?id=6f9619ff-8b86-d011-b42d-00c04fc964ff";

    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadAsync_ReadsTheEntryInAWorldOfItsOwnAndDetachesAsync()
    {
        WatchPage page = WatchPage.Make();
        page.Entry = Url;

        string? entry = await NavigationEntry.ReadAsync(page.Page, 4097, _wait, Ct);

        Assert.Equal(Url, entry);
        WatchCdp session = Assert.Single(page.Sessions);
        Assert.Equal(1, session.Detaches);
        Assert.Equal(["Page.getFrameTree", "Page.createIsolatedWorld", "Runtime.evaluate"], session.Calls.Select(call => call.Method), StringComparer.Ordinal);
        Dictionary<string, object> world = session.Calls[1].Args!;
        Assert.Equal(WatchCdp.MainFrame, (string)world["frameId"]);
        Assert.Equal("uicheck-entry", (string)world["worldName"]);
        Dictionary<string, object> evaluate = session.Calls[2].Args!;
        Assert.Equal(WatchCdp.World, (int)evaluate["contextId"]);
        Assert.True((bool)evaluate["returnByValue"]);
        Assert.Contains("getEntriesByType('navigation')", (string)evaluate["expression"], StringComparison.Ordinal);
        Assert.Contains(".slice(0, 4097)", (string)evaluate["expression"], StringComparison.Ordinal);
        Assert.Equal(1, page.Entries);
    }

    [Fact]
    public async Task ReadAsync_OfALongerEntry_CutsItToTheBoundAsync()
    {
        WatchPage page = WatchPage.Make();
        page.Entry = Url + "#" + new string('x', 5000);

        string? entry = await NavigationEntry.ReadAsync(page.Page, 4097, _wait, Ct);

        Assert.Equal(4097, entry?.Length);
    }

    [Fact]
    public async Task ReadAsync_OfADocumentWithNoEntry_IsNullAsync()
    {
        WatchPage page = WatchPage.Make();
        page.Entry = null;

        string? entry = await NavigationEntry.ReadAsync(page.Page, 4097, _wait, Ct);

        Assert.Null(entry);
        Assert.Equal(1, page.Detaches);
    }

    // A read whose script threw, one the browser answered with no result, and an answer that is no string and no null:
    // not read.
    public static TheoryData<string> Unread => ["thrown", "failed", "number"];

    [Theory]
    [MemberData(nameof(Unread))]
    public async Task ReadAsync_OfAReadThatGaveNoEntry_FailsAndDetachesAsync(string kind)
    {
        WatchPage page = WatchPage.Make();
        page.OnEntry = _ => kind switch
        {
            "thrown" => WatchCdp.Reply.Thrown,
            "failed" => WatchCdp.Reply.Failed,
            _ => WatchCdp.Reply.Raw("{\"result\":{\"type\":\"number\",\"value\":1}}"),
        };

        _ = await Assert.ThrowsAsync<PlaywrightException>(async () => await NavigationEntry.ReadAsync(page.Page, 4097, _wait, Ct));

        Assert.Equal(1, page.Detaches);
    }

    // A read that never answers ends at the bound given.
    [Fact]
    public async Task ReadAsync_OfAReadThatNeverAnswers_RunsOutAtTheBoundAndDetachesAsync()
    {
        WatchPage page = WatchPage.Make();
        page.OnEntry = _ => WatchCdp.Reply.Hung;

        _ = await Assert.ThrowsAsync<TimeoutException>(async () =>
            await NavigationEntry.ReadAsync(page.Page, 4097, TimeSpan.FromMilliseconds(200), Ct));

        Assert.Equal(1, page.Detaches);
    }

    [Fact]
    public async Task ReadAsync_StoppedDuringTheRead_DetachesAsync()
    {
        WatchPage page = WatchPage.Make();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        page.OnEntry = read =>
        {
            Assert.Equal(1, read);
            _ = stop.CancelAsync();
            return WatchCdp.Reply.Hung;
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await NavigationEntry.ReadAsync(page.Page, 4097, _wait, stop.Token));

        Assert.Equal(1, page.Detaches);
    }
}
