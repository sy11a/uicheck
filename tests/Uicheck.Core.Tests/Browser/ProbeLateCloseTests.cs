using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The page of the probe of the login whose close does not end, on a fake context: claimed with its popups in the window
// of its making, it stays claimed while its close goes on, so it is never a tab and the popups it reports after the
// window are still its own and closed; the list follows its close, and once it closed the pages of the site are tabs as
// usual. The probe gives up the close after its bound on the system clock (3 s), so each test waits it for real; the end
// of the close is the Close event of the page, which the test gives.
public sealed class ProbeLateCloseTests
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // A list of the tabs of a fake context with its first page adopted as the current one, after a probe of the login
    // that found the login alive and whose page's close never ended: the probe runs as a command of the host runs it, in
    // a window of making, its page claimed with its popups as it is made, and gives up the close after its bound (3 s of
    // the system clock). No note is left.
    private static async Task<(TabList Tabs, FakeContext Context, FakePage First, ProbePage Probe)> StartedAsync(CancellationToken cancellationToken)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = tabs.Adopt(first.Page, current: true);
        FakeMaking making = new();
        context.NewPage = making;
        ProbePage probe = ProbePage.Make(closeNeverEnds: true);
        probe.Fake.Opener(opener: null);
        TabMaking? window = tabs.BeginMaking();
        TabMaking open = window;
        Answer? answer;
        try
        {
            Task<Answer?> checking = LoginProbe.CheckAsync(
                context.Context,
                _profile,
                TimeSpan.FromSeconds(1),
                page => window?.ClaimWithPopups(page),
                made =>
                {
                    open.LetGo(made);
                    window = null;
                },
                cancellationToken);
            context.Report(probe.Fake);
            making.Complete(probe.Fake);
            answer = await checking;
        }
        finally
        {
            window?.Dispose();
        }

        Assert.Null(answer);
        Assert.Equal(1, probe.Closes);
        Assert.False(probe.Fake.IsClosed);
        _ = tabs.TakeNotes();
        return (tabs, context, first, probe);
    }

    private static string[] Ids(TabList tabs) => [.. tabs.Open.Select(tab => tab.Id)];

    // The notes the next answer would carry, as "t<n> opened|closed" joined by commas, then the counts of the notes
    // dropped and of the pages refused at the cap.
    private static string Notes(TabList tabs)
    {
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        string said = string.Join(',', notes.Select(note => note.Tab!.Id + (note.Opened ? " opened" : " closed")));
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{said} | dropped {dropped} | refused {refused}");
    }

    // The close of the probe page never ends: the page is no tab, and popups it reports after the window (each reported
    // to the context first, then by its opener's Popup event) are closed and never tabs, nor is a popup of a popup; no
    // note. The next page of the site is t2.
    [Fact(Timeout = 60_000)]
    public async Task Probe_APageWhoseCloseNeverEnds_StaysOutOfTheTabs_AndItsLaterPopupsAreClosedAsync()
    {
        (TabList tabs, FakeContext context, _, ProbePage probe) = await StartedAsync(TestContext.Current.CancellationToken);
        FakePage popup = FakePage.Make(Base + "popup");
        popup.Opener(probe.Fake);
        FakePage grand = FakePage.Make(Base + "grand");
        grand.Opener(popup);

        context.Report(popup);
        probe.Fake.Raise("Popup", popup.Page);
        context.Report(grand);
        popup.Raise("Popup", grand.Page);
        string[] ids = Ids(tabs);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        Assert.Equal(["t1"], ids);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal((1, 1), (popup.Closes, grand.Closes));
        Assert.Equal(1, probe.Closes);
        Assert.False(probe.Fake.IsClosed);
        Assert.Equal("t2", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }

    // The list follows the close of the probe page; once the close ended (long after it was given up), the page is still
    // no tab and leaves no note, a page of the site that tells its opener (the first page) is the next tab with its note,
    // and a popup the probe reported before it closed was closed.
    [Fact(Timeout = 60_000)]
    public async Task Probe_APageThatClosesLate_LeavesTheTabsAsUsualAsync()
    {
        (TabList tabs, FakeContext context, FakePage first, ProbePage probe) = await StartedAsync(TestContext.Current.CancellationToken);
        int followed = probe.Fake.Handlers("Close");
        FakePage popup = FakePage.Make(Base + "popup");
        popup.Opener(probe.Fake);
        context.Report(popup);
        probe.Fake.Raise("Popup", popup.Page);

        probe.Fake.Close();
        string[] closed = Ids(tabs);
        string quiet = Notes(tabs);
        FakePage site = FakePage.Make(Base + "site");
        site.Opener(first);
        context.Report(site);

        Assert.Equal(1, followed);
        Assert.Equal(["t1"], closed);
        Assert.Equal(" | dropped 0 | refused 0", quiet);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Same(site.Page, tabs.Open[1].Page);
        Assert.Equal("t2 opened | dropped 0 | refused 0", Notes(tabs));
        Assert.Equal((1, 0), (popup.Closes, site.Closes));
    }
}
