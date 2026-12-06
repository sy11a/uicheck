using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The wait for a dashboard whose document must be checked, on a page without a browser, when no read of the navigation
// entry ever answers: every read gives no result and is read again, or the one read never answers. At the 20 s bound of the layer,
// with the check still due, the wait answers that the document was not checked; it never ends ready. Each test runs the
// whole bound.
public sealed class DashboardNotCheckedBoundTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");
    private static readonly Answer _notChecked = new("screen not ready: DB000031 document not checked: open it again", ExitCode.Timeout);

    // The bound a wait is stopped at, far past the 20 s of the layer.
    private static readonly TimeSpan _stop = TimeSpan.FromSeconds(90);

    // A started watch of a page that opened dashboard G and dropped its query in place: the check is due.
    private static (WatchPage Page, DashboardWatch Watch) Dropped()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = new(page.Page, _root, dashboard => dashboard == _guid ? _a : null, new ManualTime());
        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        return (page, watch);
    }

    // The wait, stopped far past the bound of the layer.
    private static async Task<Answer?> ReadyAsync(WatchPage page, DashboardWatch watch)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(_stop);
        Answer? answer = await DashboardPage.ReadyAsync(page.Page, watch, _root, stop.Token);
        return answer;
    }

    [Fact]
    public async Task ReadyAsync_WhenNoReadIsTaken_ReadsAgainAndAtTheBoundAnswersNotCheckedAsync()
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        page.Entry = Page + "?id=" + G;
        page.OnEntry = _ => WatchCdp.Reply.Failed;

        Answer? answer = await ReadyAsync(page, watch);

        Assert.Equal(_notChecked, answer);
        Assert.True(page.Entries >= 2);
        Assert.Equal(0, page.Fingerprints);
        Assert.True(watch.NeedsCheck(out _));
        Assert.Equal(page.Sessions.Count, page.Detaches);
    }

    [Fact]
    public async Task ReadyAsync_WhenTheReadNeverAnswers_AtTheBoundAnswersNotCheckedAsync()
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        page.Entry = Page + "?id=" + G;
        page.OnEntry = _ => WatchCdp.Reply.Hung;

        Answer? answer = await ReadyAsync(page, watch);

        Assert.Equal(_notChecked, answer);
        Assert.True(page.Entries >= 1);
        Assert.Equal(0, page.Fingerprints);
        Assert.True(watch.NeedsCheck(out _));
        Assert.Equal(page.Sessions.Count, page.Detaches);
    }
}
