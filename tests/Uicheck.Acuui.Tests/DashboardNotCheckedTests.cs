using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The wait for a dashboard whose document must be checked, on a page without a browser. A document whose navigation
// entry the layer does not take (none, longer than 4,096 characters, no absolute URL) can never pass the check: the wait
// answers at once that the document was not checked, well before the 20 s of the layer, and never ready. A read that
// failed or ran out of time, or one the page navigated during, says nothing of the document: it is read again.
public sealed class DashboardNotCheckedTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");

    // The site map names the dashboard.
    private static readonly Dictionary<Guid, DashboardIdentity> _listed = new() { [_guid] = _a };

    // The longest a wait that must answer at once may take here before it is stopped: half the 20 s of the layer, with
    // room for a loaded machine. A wait that ran to the bound of the layer is stopped first and fails the test.
    private static readonly TimeSpan _atOnce = TimeSpan.FromSeconds(10);

    // A started watch of a page that opened dashboard G and dropped its query in place: the check is due.
    private static (WatchPage Page, DashboardWatch Watch) Dropped()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = new(page.Page, _root, dashboard => _listed.GetValueOrDefault(dashboard), new ManualTime());
        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        return (page, watch);
    }

    // The wait, stopped after half the bound of the layer.
    private static async Task<Answer?> ReadyAtOnceAsync(WatchPage page, DashboardWatch watch)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(_atOnce);
        Answer? answer = await DashboardPage.ReadyAsync(page.Page, watch, _root, stop.Token);
        return answer;
    }

    // An entry the layer does not take: longer than 4,096 characters (the read gives one character more), none, or no
    // absolute URL.
    public static TheoryData<string, string?> Unusable
    {
        get
        {
            return new()
            {
                { "long", Page + "?id=" + G + "#" + new string('x', 4096) },
                { "none", null },
                { "relative", "Scripts/Screens/Dashboard.html?id=" + G },
                { "not a url", "not a url" },
            };
        }
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task ReadyAsync_WithAnEntryTheLayerDoesNotTake_AnswersNotCheckedAtOnceAsync(string kind, string? entry)
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        page.Entry = entry;

        Answer? answer = await ReadyAtOnceAsync(page, watch);

        Assert.Equal(new Answer("screen not ready: DB000031 document not checked: open it again", ExitCode.Timeout), answer);
        Assert.True(page.Entries is 1, kind);
        Assert.Equal(0, page.Fingerprints);
        Assert.True(watch.NeedsCheck(out _));
        Assert.True(watch.IsTrusted());
    }

    // An entry of exactly 4,096 characters is taken: the check passes and the dashboard is ready.
    [Fact]
    public async Task ReadyAsync_WithAnEntryOfTheLongestLength_IsReadyAsync()
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        const string Head = Page + "?id=" + G + "#";
        page.Entry = Head + new string('x', 4096 - Head.Length);

        Answer? answer = await ReadyAtOnceAsync(page, watch);

        Assert.Null(answer);
        Assert.Equal(1, page.Entries);
        Assert.False(watch.NeedsCheck(out _));
    }

    // Reads the browser answered with no result, that ran out of time or whose script threw are read again; the read that answers the
    // document the watch saw begin passes the check, and the dashboard is ready.
    [Fact]
    public async Task ReadyAsync_AfterReadsThatFailedOrRanOut_ReadsAgainAndIsReadyAsync()
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        page.Entry = Page + "?id=" + G;
        page.OnEntry = read => read switch
        {
            1 => WatchCdp.Reply.Failed,
            2 => WatchCdp.Reply.TimedOut,
            3 => WatchCdp.Reply.Thrown,
            _ => null,
        };

        Answer? answer = await ReadyAtOnceAsync(page, watch);

        Assert.Null(answer);
        Assert.Equal(4, page.Entries);
        Assert.False(watch.NeedsCheck(out _));
        Assert.True(watch.IsTrusted());
    }

    // The page navigated while the entry was read: an entry the layer does not take says nothing of the document shown
    // now, so it is read again instead of answering not checked.
    [Fact]
    public async Task ReadyAsync_WhenThePageNavigatesDuringARead_ReadsAgainAsync()
    {
        (WatchPage page, DashboardWatch watch) = Dropped();
        page.Entry = Page + "?id=" + G;
        page.OnEntry = read =>
        {
            if (read is not 1)
            {
                return null;
            }

            page.InPlace(Page);
            return WatchCdp.Reply.Value(url: null);
        };

        Answer? answer = await ReadyAtOnceAsync(page, watch);

        Assert.Null(answer);
        Assert.Equal(2, page.Entries);
        Assert.False(watch.NeedsCheck(out _));
        Assert.True(watch.IsTrusted());
    }

    // No check is due: the entry is never read, whatever it would answer.
    [Fact]
    public async Task ReadyAsync_WithNoCheckDue_DoesNotReadTheEntryAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = new(page.Page, _root, dashboard => _listed.GetValueOrDefault(dashboard), new ManualTime());
        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        page.Entry = null;

        Answer? answer = await ReadyAtOnceAsync(page, watch);

        Assert.Null(answer);
        Assert.Equal(0, page.Entries);
        Assert.Empty(page.Sessions);
    }

    [Fact]
    public void NotChecked_OfADashboardWithAScreenId_NamesTheScreenId()
    {
        Assert.Equal(
            new Answer("screen not ready: DB000031 document not checked: open it again", ExitCode.Timeout),
            DashboardPage.NotChecked(_a));
    }

    [Fact]
    public void NotChecked_OfADashboardWithOnlyItsGuid_NamesTheGuid()
    {
        Assert.Equal(
            new Answer("screen not ready: dashboard " + G + " document not checked: open it again", ExitCode.Timeout),
            DashboardPage.NotChecked(new DashboardIdentity(Guid.ParseExact(G.ToUpperInvariant(), "D"), Screen: null, Title: null)));
    }

    // A screen id the layer does not take as one is not shown: the GUID names the dashboard.
    [Fact]
    public void NotChecked_OfADashboardWhoseScreenIdIsNoScreenId_NamesTheGuid()
    {
        Assert.Equal(
            new Answer("screen not ready: dashboard " + G + " document not checked: open it again", ExitCode.Timeout),
            DashboardPage.NotChecked(new DashboardIdentity(_guid, "not an id", Title: null)));
    }

    [Fact]
    public void NotChecked_OfNoDashboard_NamesNone()
    {
        Assert.Equal(
            new Answer("screen not ready: dashboard document not checked: open it again", ExitCode.Timeout),
            DashboardPage.NotChecked(dashboard: null));
    }

    [Fact]
    public void NotChecked_HasTheExitCodeOfNotReady() =>
        Assert.Equal(DashboardPage.NotReady(_a).Code, DashboardPage.NotChecked(_a).Code);
}
