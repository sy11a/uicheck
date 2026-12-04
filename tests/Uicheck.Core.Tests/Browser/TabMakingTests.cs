using Uicheck.Core.Browser;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The pages the core makes and keeps to itself, on a fake context: a page of tab new whose making nobody waits for any
// more is held in the window of its making until it is let go (claimed and closed), so it never becomes a tab and no
// note names it, and a page the site opens meanwhile becomes a tab when the window ends; a page the page of the probe
// of the login opens, and a page that one opens, is let go as it comes. The making of the context is a task the test
// completes; the popups are the Popup events of the fake pages, which the test raises. The hold of a making nobody waits
// for runs on the system clock (the close timeout, 3 s): a test that outlives it waits that time for real.
public sealed class TabMakingTests
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // A list of the tabs of a fake context with its first page adopted as the current one.
    private static (TabList Tabs, FakeContext Context, FakePage First) Started()
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = tabs.Adopt(first.Page, current: true);
        return (tabs, context, first);
    }

    private static string[] Ids(TabList tabs) => [.. tabs.Open.Select(tab => tab.Id)];

    // The notes the next answer would carry, as "t<n> opened|closed".
    private static string[] Notes(TabList tabs)
    {
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        Assert.Equal((0, 0), (dropped, refused));
        return [.. notes.Select(note => note.Tab!.Id + (note.Opened ? " opened" : " closed"))];
    }

    // A tab new whose wait the token stopped before the making ended: the command fails with the cancellation, and the
    // making goes on.
    private static async Task NewStoppedAsync(TabList tabs, FakeContext context, FakeMaking making)
    {
        context.NewPage = making;
        using CancellationTokenSource stop = new();
        await stop.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TabCommand.NewAsync(tabs, tab => tabs.MakeCurrent(tab), context.Context, _profile, layer: null, "/new", stop.Token));
    }

    // Waits for the tab of a number: it comes when the window of the making ends (the clock of the wait never fires).
    private static async Task<Tab> TabAsync(TabList tabs, int number, CancellationToken cancellationToken)
    {
        Tab? tab = await tabs.FindAsync(number, TimeSpan.FromSeconds(1), new StillClock(), cancellationToken);
        return tab!;
    }

    // ---- tab new whose making nobody waits for ----

    // The token stops the wait, then the context reports the page (with no opener, as the browser reports a page the core
    // made) and a popup of the site: the page is never a tab and is let go once the making ends, and the popup is the
    // next tab with its note. The page is held whether it comes within the hold of the window (3 s of the system clock)
    // or after it (the making is abandoned then), so the outcome does not hang on how soon the report comes.
    [Fact(Timeout = 60_000)]
    public async Task New_StoppedBeforeThePageWasReported_ThePageIsNeverATab_APopupOfTheSiteIsAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeMaking making = new();
        await NewStoppedAsync(tabs, context, making);
        FakePage page = FakePage.Make("about:blank");
        page.Opener(opener: null);
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.OnClose(() => closed.TrySetResult());

        context.Report(page);
        FakePage popup = context.Open(Base + "popup");
        bool wasATab = tabs.Open.Any(tab => ReferenceEquals(tab.Page, page.Page));
        making.Complete(page);
        Tab next = await TabAsync(tabs, 2, TestContext.Current.CancellationToken);
        await closed.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.False(wasATab);
        Assert.Same(popup.Page, next.Page);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal(["t2 opened"], Notes(tabs));
        Assert.Equal((1, 0), (page.Closes, popup.Closes));
    }

    // A making that ends only after the hold (the close timeout, 3 s of the system clock): the window ends without the
    // page, a popup of the site held in it becomes a tab then, and the page is still let go when it comes; reported after
    // that, it is left alone.
    [Fact(Timeout = 30_000)]
    public async Task New_AMakingThatEndsAfterTheHold_ItsPageIsStillLetGoAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeMaking making = new();
        await NewStoppedAsync(tabs, context, making);
        FakePage popup = context.Open(Base + "popup");
        string[] held = Ids(tabs);
        Tab next = await TabAsync(tabs, 2, TestContext.Current.CancellationToken);
        FakePage page = FakePage.Make("about:blank");
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.OnClose(() => closed.TrySetResult());

        making.Complete(page);
        await closed.Task.WaitAsync(TestContext.Current.CancellationToken);
        context.Report(page);

        Assert.Equal(["t1"], held);
        Assert.Same(popup.Page, next.Page);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal(["t2 opened"], Notes(tabs));
        Assert.Equal(1, page.Closes);
    }

    // ---- the popups of the probe page ----

    // The page of the probe claims its popups and theirs: a popup reported to the context before its opener's event (held
    // in the window), one reported after it, and a popup of a popup are each closed, and none is ever a tab or a note.
    [Fact]
    public void ClaimWithPopups_ThePopupsOfTheProbeAndTheirs_AreClosedAndNeverTabs()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage probe = FakePage.Make(Base + "__login/home");
        FakePage popup = FakePage.Make(Base + "popup");
        FakePage grand = FakePage.Make(Base + "grand");
        FakePage early = FakePage.Make(Base + "early");

        using (TabMaking window = tabs.BeginMaking())
        {
            context.Report(probe);
            window.ClaimWithPopups(probe.Page);
            context.Report(popup);
            probe.Raise("Popup", popup.Page);
            context.Report(grand);
            popup.Raise("Popup", grand.Page);
            probe.Raise("Popup", early.Page);
            context.Report(early);
        }

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Empty(Notes(tabs));
        Assert.Equal((1, 1, 1), (popup.Closes, grand.Closes, early.Closes));
        Assert.Equal(0, probe.Closes);
    }

    // A popup of the probe page that the context reports after the window ended is a tab for a moment; its opener's event
    // lets it go, and the note of the tab goes with it.
    [Fact]
    public void ClaimWithPopups_APopupThatComesAfterTheWindow_IsLetGoWithItsNote()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage probe = FakePage.Make(Base + "__login/home");
        using (TabMaking window = tabs.BeginMaking())
        {
            window.ClaimWithPopups(probe.Page);
        }

        FakePage late = context.Open(Base + "late");
        probe.Raise("Popup", late.Page);

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Empty(Notes(tabs));
        Assert.Equal(1, late.Closes);
    }

    // A page the core claims without its popups keeps the old rule: a popup it opens is a page of the site.
    [Fact]
    public void Claim_APopupOfAPageClaimedAlone_IsATabOfTheSite()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage made = FakePage.Make(Base + "made");
        FakePage popup = FakePage.Make(Base + "popup");

        using (TabMaking window = tabs.BeginMaking())
        {
            window.Claim(made.Page);
            context.Report(popup);
            made.Raise("Popup", popup.Page);
        }

        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal(["t2 opened"], Notes(tabs));
        Assert.Equal(0, popup.Closes);
    }

    // A clock that never moves and whose timers never fire: a wait on it ends only by what it waits for.
    private sealed class StillClock : TimeProvider
    {
        public override long GetTimestamp() => 0;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new NoTimer();

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
