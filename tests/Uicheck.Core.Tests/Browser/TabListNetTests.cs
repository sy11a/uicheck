using System.Globalization;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The net tables of the tabs, fed by the network events of the context: an event of a page that is no tab yet is held
// with the top frame of its request and handed to the tab of that page when it is added; every event is stamped with
// the generation of the tables (one more per mark), and a table takes no event older than itself. The context, the
// pages, their frames and their requests are fakes.
public sealed class TabListNetTests
{
    private const string Base = "http://h.example/";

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

    // The requests of a table as "path state": the status, pending or failed.
    private static string[] Rows(Tab tab) => [.. tab.Net.Entries.Select(entry => entry.Url.AbsolutePath + " " + State(entry))];

    // The open tab of a page.
    private static Tab TabOf(TabList tabs, FakePage page) => tabs.Open.Single(open => ReferenceEquals(open.Page, page.Page));

    private static string State(Uicheck.Core.Host.NetEntry entry)
    {
        if (entry.Failed)
        {
            return "failed";
        }

        return entry.Pending ? "pending" : entry.Status.ToString(CultureInfo.InvariantCulture);
    }

    // The events of the current page go to its table at once.
    [Fact]
    public void Net_TheEventsOfATab_GoToItsTable()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakeBag request = FakeNet.Request(first.Frame, Base + "api/a");

        context.Request(request.Self);
        string[] before = Rows(tabs.Open[0]);
        context.Response(FakeNet.Response(request).Self);

        Assert.Equal(["/api/a pending"], before);
        Assert.Equal(["/api/a 200"], Rows(tabs.Open[0]));
    }

    // (b) The first requests of a popup come before its page: they are held, and its tab has them in order, with their
    // state, once the page is reported; their later ends reach the tab.
    [Fact]
    public void Early_TheRequestsOfAPopupBeforeItsPage_ReachItsTabInOrder()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");
        FakeBag document = FakeNet.Request(popup.Frame, Base + "popup");
        FakeBag fetch = FakeNet.Request(popup.Frame, Base + "api/early");

        context.Request(document.Self);
        context.Response(FakeNet.Response(document).Self);
        context.Request(fetch.Self);
        Assert.Equal(["t1"], tabs.Open.Select(tab => tab.Id), StringComparer.Ordinal);
        context.Report(popup);
        string[] handed = Rows(tabs.Open[1]);
        context.Response(FakeNet.Response(fetch, 201).Self);

        Assert.Equal(["/popup 200", "/api/early pending"], handed);
        Assert.Equal(["/popup 200", "/api/early 201"], Rows(tabs.Open[1]));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // (a) A mark between the held events and the page: the new tab's table holds nothing from before the mark, and the
    // later answer or failure of such a request stays out too.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Early_HeldEventsBeforeAMark_NeverShowAfterIt(bool answered)
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");
        FakeBag fetch = FakeNet.Request(popup.Frame, Base + "api/early");
        context.Request(fetch.Self);

        tabs.ResetAll(1);
        context.Report(popup);
        if (answered)
        {
            context.Response(FakeNet.Response(fetch).Self);
        }
        else
        {
            context.Failed(fetch.Self);
        }

        FakeBag after = FakeNet.Request(popup.Frame, Base + "api/after");
        context.Request(after.Self);

        Assert.Equal(["/api/after pending"], Rows(tabs.Open[1]));
    }

    // (c) The race of a drain with a mark, on the table: a request stamped older than the table is not added, and its
    // answer or failure is ignored even when stamped newer; a request of the table's own generation is added.
    [Fact]
    public void Recorder_AnEventOlderThanTheTable_IsNotAdded_AndItsEndIsIgnored()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        FakeBag old = FakeNet.Request(frame, Base + "api/old");
        FakeBag fresh = FakeNet.Request(frame, Base + "api/fresh");
        FakeBag failed = FakeNet.Request(frame, Base + "api/failed");

        recorder.Reset(5);
        recorder.AddRequest((Microsoft.Playwright.IRequest)old.Self, 4);
        recorder.AddResponse((Microsoft.Playwright.IResponse)FakeNet.Response(old).Self, 5);
        recorder.AddRequest((Microsoft.Playwright.IRequest)failed.Self, 4);
        recorder.FailRequest((Microsoft.Playwright.IRequest)failed.Self, 6);
        recorder.AddRequest((Microsoft.Playwright.IRequest)fresh.Self, 5);

        Assert.Equal(["/api/fresh"], recorder.Entries.Select(entry => entry.Url.AbsolutePath), StringComparer.Ordinal);
    }

    // (d) The events of a page whose tab went (closed, over the cap, discarded) or that the core claimed are dropped
    // and hold no slot: the held events of a popup still to come survive twenty such pages.
    [Fact]
    public void Early_EventsOfPagesThatAreNoTab_TakeNoHeldSlot()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");
        context.Request(FakeNet.Request(popup.Frame, Base + "api/kept").Self);
        int dropped = tabs.DroppedNetEvents;

        for (int index = 0; index < 20; index++)
        {
            string name = index.ToString(CultureInfo.InvariantCulture);
            FakePage gone = context.Open(Base + "gone" + name);
            FakePage claimed = FakePage.Make(Base + "claimed" + name);
            using (TabMaking window = tabs.BeginMaking())
            {
                window.Claim(claimed.Page);
            }

            if (index % 3 is 0)
            {
                gone.Close();
            }
            else if (index % 3 is 1)
            {
                tabs.Discard(gone.Page);
            }

            context.Request(FakeNet.Request(gone.Frame, Base + "api/late" + name).Self);
            context.Request(FakeNet.Request(claimed.Frame, Base + "api/claimed" + name).Self);
        }

        context.Report(popup);

        Tab tab = tabs.Open.Single(open => ReferenceEquals(open.Page, popup.Page));
        Assert.Equal(["/api/kept pending"], Rows(tab));
        Assert.Equal(dropped, tabs.DroppedNetEvents);
        Assert.All(tabs.Open.Where(open => !ReferenceEquals(open, tab)), open => Assert.DoesNotContain(Rows(open), row => row.Contains("/api/claimed", StringComparison.Ordinal)));
    }

    // (e) At most 16 frames are held: the oldest goes with its events, counted.
    [Fact]
    public void Early_PastSixteenFrames_TheOldestGoesCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        List<FakePage> popups = [.. Enumerable.Range(0, 17).Select(index => FakePage.Early(Base + "p" + index.ToString(CultureInfo.InvariantCulture)))];

        foreach (FakePage popup in popups)
        {
            context.Request(FakeNet.Request(popup.Frame, popup.Url).Self);
        }

        context.Report(popups[0]);
        context.Report(popups[16]);

        Assert.Equal(1, tabs.DroppedNetEvents);
        Assert.Empty(Rows(tabs.Open[1]));
        Assert.Equal(["/p16 pending"], Rows(tabs.Open[2]));
    }

    // (e) At most 500 events are held for one frame; the rest are counted and dropped.
    [Fact]
    public void Early_PastFiveHundredEventsOfAFrame_TheRestAreCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");

        for (int index = 0; index < 503; index++)
        {
            context.Request(FakeNet.Request(popup.Frame, Base + "api/" + index.ToString(CultureInfo.InvariantCulture)).Self);
        }

        context.Report(popup);

        Assert.Equal(3, tabs.DroppedNetEvents);
        Assert.Equal(500, tabs.Open[1].Net.Entries.Count);
        Assert.Equal("/api/499", tabs.Open[1].Net.Entries[^1].Url.AbsolutePath);
    }

    // (f) A request whose frame cannot be read and that is no navigation is dropped, and each of its events is counted;
    // the handler of the event does not fail.
    [Fact]
    public void Net_ARequestWhoseFrameThrows_IsDroppedAndEachEventCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag answered = FakeNet.Frameless(Base + "api/x", navigation: false);
        FakeBag failed = FakeNet.Frameless(Base + "api/y", navigation: false);

        context.Request(answered.Self);
        context.Response(FakeNet.Response(answered).Self);
        context.Request(failed.Self);
        context.Failed(failed.Self);

        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(4, tabs.DroppedNetEvents);
    }

    // The document request of a popup comes before its frame can be read: it is held and handed, first, to the tab whose
    // page is at its URL, with the events of the popup's frame behind it; its answer reaches that tab, before or after
    // the tab came.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frameless_TheDocumentOfAPopup_ReachesTheTabAtItsUrl(bool answeredEarly)
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        FakeBag fetch = FakeNet.Request(popup.Frame, Base + "api/early");

        context.Request(document.Self);
        if (answeredEarly)
        {
            context.Response(FakeNet.Response(document).Self);
        }

        context.Request(fetch.Self);
        context.Report(popup);
        Tab tab = tabs.Open.Single(open => ReferenceEquals(open.Page, popup.Page));
        string[] handed = Rows(tab);
        context.Response(FakeNet.Response(document, 203).Self);

        Assert.Equal([answeredEarly ? "/popup 200" : "/popup pending", "/api/early pending"], handed);
        Assert.Equal([answeredEarly ? "/popup 200" : "/popup 203", "/api/early pending"], Rows(tab));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A document request and the URL of its page compare without the fragment.
    [Fact]
    public void Frameless_TheUrlOfThePage_MatchesWithoutItsFragment()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup?q=1#top");
        FakeBag document = FakeNet.Frameless(Base + "popup?q=1", navigation: true);

        context.Request(document.Self);
        context.Response(FakeNet.Response(document).Self);
        context.Report(popup);

        Assert.Equal(["/popup 200"], Rows(tabs.Open[1]));
    }

    // A held document request goes to no tab at another URL; it stays held for the tab at its own URL.
    [Fact]
    public void Frameless_ATabAtAnotherUrl_GetsNothing_TheTabAtItsUrlDoes()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        context.Request(document.Self);

        FakePage other = context.Open(Base + "other");
        FakePage popup = context.Open(Base + "popup");

        Assert.Empty(Rows(tabs.Open.Single(open => ReferenceEquals(open.Page, other.Page))));
        Assert.Equal(["/popup pending"], Rows(tabs.Open.Single(open => ReferenceEquals(open.Page, popup.Page))));
        Assert.Empty(Rows(tabs.Open[0]));
    }

    // A request whose frame cannot be read and that is no navigation (a service worker's) is dropped and counted, not
    // held: a tab at its URL never gets it.
    [Fact]
    public void Frameless_ARequestThatIsNoNavigation_IsNotHeld()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag request = FakeNet.Frameless(Base + "popup", navigation: false);

        context.Request(request.Self);
        context.Response(FakeNet.Response(request).Self);
        FakePage popup = context.Open(Base + "popup");

        Assert.Empty(Rows(TabOf(tabs, popup)));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(2, tabs.DroppedNetEvents);
    }

    // At most 16 document requests are held without a frame: the oldest goes with its events, counted, before any page
    // comes; a later event of its request is counted and reaches no tab, and the oldest hold that stayed still reaches
    // its own.
    [Fact]
    public void Frameless_PastSixteenHolds_TheOldestGoesCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag[] documents = [.. Enumerable.Range(0, 17).Select(index => FakeNet.Frameless(Base + "p" + index.ToString(CultureInfo.InvariantCulture), navigation: true))];

        foreach (FakeBag document in documents)
        {
            context.Request(document.Self);
        }

        int evicted = tabs.DroppedNetEvents;
        context.Response(FakeNet.Response(documents[0]).Self);
        context.Response(FakeNet.Response(documents[16]).Self);
        FakePage newest = context.Open(Base + "p16");
        FakePage oldest = context.Open(Base + "p0");
        FakePage kept = context.Open(Base + "p1");

        Assert.Equal(1, evicted);
        Assert.Equal(2, tabs.DroppedNetEvents);
        Assert.Empty(Rows(TabOf(tabs, oldest)));
        Assert.Equal(["/p16 200"], Rows(TabOf(tabs, newest)));
        Assert.Equal(["/p1 pending"], Rows(TabOf(tabs, kept)));
    }

    // Two document requests at one URL, the first failed: the page at that URL takes the newest, so its tab shows the
    // document it has.
    [Fact]
    public void Frameless_TwoHoldsAtOneUrl_TheTabTakesTheNewest()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag failed = FakeNet.Frameless(Base + "popup", navigation: true);
        FakeBag answered = FakeNet.Frameless(Base + "popup", navigation: true);

        context.Request(failed.Self);
        context.Failed(failed.Self);
        context.Request(answered.Self);
        context.Response(FakeNet.Response(answered).Self);
        FakePage popup = context.Open(Base + "popup");

        Assert.Equal(["/popup 200"], Rows(TabOf(tabs, popup)));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A hold no page has taken yet stays through the page events of other pages and through a newer hold taken by its
    // page: the page later reported at its URL gets it, with the answer that came meanwhile; nothing is dropped.
    [Fact]
    public void Frameless_AHoldThatWaitedThroughOtherPages_StillReachesTheTabAtItsUrl()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag waiting = FakeNet.Frameless(Base + "waiting", navigation: true);
        context.Request(waiting.Self);
        FakePage other = context.Open(Base + "other");
        FakeBag fresh = FakeNet.Frameless(Base + "popup", navigation: true);
        context.Request(fresh.Self);

        FakePage popup = context.Open(Base + "popup");
        context.Response(FakeNet.Response(waiting).Self);
        FakePage late = context.Open(Base + "waiting");

        Assert.Equal(["/popup pending"], Rows(TabOf(tabs, popup)));
        Assert.Equal(["/waiting 200"], Rows(TabOf(tabs, late)));
        Assert.Empty(Rows(TabOf(tabs, other)));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A page the core adopts takes the hold at its URL like a page the site opened, and leaves the other holds waiting
    // for their own pages.
    [Fact]
    public void Frameless_AnAdoptedPage_TakesTheHoldAtItsUrl_AndLeavesTheOthers()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag waiting = FakeNet.Frameless(Base + "waiting", navigation: true);
        context.Request(waiting.Self);
        _ = context.Open(Base + "other");
        FakeBag made = FakeNet.Frameless(Base + "made", navigation: true);
        context.Request(made.Self);

        Tab adopted = tabs.Adopt(FakePage.Make(Base + "made").Page, current: false);
        FakePage late = context.Open(Base + "waiting");

        Assert.Equal(["/made pending"], Rows(adopted));
        Assert.Equal(["/waiting pending"], Rows(TabOf(tabs, late)));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A slow popup: its document request is held with no answer yet, another page is reported, and a second popup comes
    // and goes through with its own document and page. The slow popup's answer and then its page come last: its tab
    // shows its document with its status, the second its own, and nothing is dropped.
    [Fact]
    public void Frameless_ASlowPopupOvertakenByAnother_KeepsItsDocumentAndStatus()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag slow = FakeNet.Frameless(Base + "slow", navigation: true);
        context.Request(slow.Self);
        FakePage other = context.Open(Base + "other");
        FakeBag quick = FakeNet.Frameless(Base + "quick", navigation: true);
        context.Request(quick.Self);
        context.Response(FakeNet.Response(quick).Self);
        FakePage quickPage = context.Open(Base + "quick");

        context.Response(FakeNet.Response(slow, 201).Self);
        FakePage slowPage = context.Open(Base + "slow");

        Assert.Equal(["/slow 201"], Rows(TabOf(tabs, slowPage)));
        Assert.Equal(["/quick 200"], Rows(TabOf(tabs, quickPage)));
        Assert.Empty(Rows(TabOf(tabs, other)));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A request that tells neither a frame nor a service worker makes reading its frame fail with a null reference: it
    // is dropped and each of its events counted, even when it is a navigation, the handler of the event does not fail,
    // and a page later reported at its URL gets nothing.
    [Fact]
    public void Net_ARequestWhoseFrameFailsWithANullReference_IsDroppedAndEachEventCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        (Microsoft.Playwright.IRequest _, FakeBag request) = FakeBag.Make<Microsoft.Playwright.IRequest>();
        _ = request.Get("Frame", () => throw (Exception)Activator.CreateInstance(typeof(NullReferenceException), "no frame and no service worker")!)
            .Set("Url", Base + "popup").Set("Method", "GET").Set("ResourceType", "document")
            .Set("IsNavigationRequest", value: true).Set("RedirectedFrom", value: null);

        context.Request(request.Self);
        context.Response(FakeNet.Response(request).Self);
        context.Failed(request.Self);
        FakePage popup = context.Open(Base + "popup");

        Assert.Empty(Rows(TabOf(tabs, popup)));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(3, tabs.DroppedNetEvents);
    }

    // Popups opened in a burst on different URLs: their document requests first, then their pages, in any order. Every
    // tab gets its own document row, and nothing is dropped.
    [Theory]
    [InlineData("123")]
    [InlineData("132")]
    [InlineData("213")]
    [InlineData("231")]
    [InlineData("312")]
    [InlineData("321")]
    [InlineData("21")]
    public void Frameless_PopupsInABurst_EachKeepsItsDocument(string order)
    {
        (TabList tabs, FakeContext context, _) = Started();
        int count = order.Length;
        for (int index = 1; index <= count; index++)
        {
            FakeBag document = FakeNet.Frameless(Base + "p" + index.ToString(CultureInfo.InvariantCulture), navigation: true);
            context.Request(document.Self);
            context.Response(FakeNet.Response(document).Self);
        }

        List<(string Path, FakePage Page)> pages = [];
        foreach (char number in order)
        {
            string path = "/p" + number;
            pages.Add((path, context.Open(Base + path[1..])));
        }

        Assert.All(pages, page => Assert.Equal([page.Path + " 200"], Rows(TabOf(tabs, page.Page))));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A mark lets go of every hold without a frame, counted; a later answer or failure of such a request is counted and
    // reaches no tab, not even the one at its URL.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frameless_AMark_LetsGoOfTheHolds_AndTheirLaterEventsAreCounted(bool answered)
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        context.Request(document.Self);

        tabs.ResetAll(1);
        int atMark = tabs.DroppedNetEvents;
        if (answered)
        {
            context.Response(FakeNet.Response(document).Self);
        }
        else
        {
            context.Failed(document.Self);
        }

        FakePage popup = context.Open(Base + "popup");

        Assert.Equal(1, atMark);
        Assert.Equal(2, tabs.DroppedNetEvents);
        Assert.Empty(Rows(TabOf(tabs, popup)));
        Assert.Empty(Rows(tabs.Open[0]));
    }

    // A redirect hop after a mark whose first hop was held before it starts a hold of its own: the tab at its URL gets it.
    [Fact]
    public void Frameless_ARedirectHopAfterAMark_StartsANewHold()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag start = FakeNet.Frameless(Base + "start", navigation: true);
        context.Request(start.Self);

        tabs.ResetAll(1);
        FakeBag hop = FakeNet.Redirected(start, Base + "popup");
        context.Request(hop.Self);
        context.Response(FakeNet.Response(hop).Self);
        FakePage popup = context.Open(Base + "popup");

        Assert.Equal(["/popup 200"], Rows(TabOf(tabs, popup)));
        Assert.Equal(1, tabs.DroppedNetEvents);
    }

    // A page held while the core makes one takes its hold when it is reported: it keeps it through the page events of
    // other held pages, at the URL it had then even when its URL changed since, and its tab gets the document row at the
    // end of the making, with the answer that came meanwhile.
    [Fact]
    public void Frameless_AHeldPage_KeepsItsHoldUntilItsTabIsAdded()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        FakeBag next = FakeNet.Frameless(Base + "other", navigation: true);
        context.Request(document.Self);
        context.Request(next.Self);
        FakePage popup = FakePage.Make(Base + "popup");
        FakePage other = FakePage.Make(Base + "other");

        using (tabs.BeginMaking())
        {
            context.Report(popup);
            context.Report(other);
            popup.Url = Base + "moved";
            context.Response(FakeNet.Response(document).Self);
        }

        context.Response(FakeNet.Response(next, 201).Self);

        Assert.Equal(["/popup 200"], Rows(TabOf(tabs, popup)));
        Assert.Equal(["/other 201"], Rows(TabOf(tabs, other)));
        Assert.Equal(0, tabs.DroppedNetEvents);
    }

    // A held page that closes, that the core claims or that it discards before the making ends lets go of its hold,
    // counted; a later event of that request is counted and reaches no tab, and a later page at its URL gets nothing.
    [Theory]
    [InlineData("closed")]
    [InlineData("claimed")]
    [InlineData("discarded")]
    public void Frameless_AHeldPageThatBecomesNoTab_LetsGoOfItsHold(string how)
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        context.Request(document.Self);
        FakePage popup = FakePage.Make(Base + "popup");

        using (TabMaking window = tabs.BeginMaking())
        {
            context.Report(popup);
            if (how is "closed")
            {
                popup.Close();
            }
            else if (how is "claimed")
            {
                window.Claim(popup.Page);
            }
            else
            {
                tabs.Discard(popup.Page);
            }
        }

        context.Response(FakeNet.Response(document).Self);
        FakePage again = context.Open(Base + "popup");

        Assert.DoesNotContain(tabs.Open, open => ReferenceEquals(open.Page, popup.Page));
        Assert.Empty(Rows(TabOf(tabs, again)));
        Assert.Empty(Rows(tabs.Open[0]));
        Assert.Equal(2, tabs.DroppedNetEvents);
    }

    // A page refused over the cap of the held pages lets go of its hold and of the events held with its frame, counted;
    // a later event of its document request is counted, and its later requests are not held again: the held events of
    // a popup still to come survive sixteen such pages.
    [Fact]
    public void Frameless_APageRefusedOverTheCap_LetsGoOfItsHoldsAndIsNotHeldAgain()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage waiting = FakePage.Early(Base + "waiting");
        context.Request(FakeNet.Request(waiting.Frame, Base + "api/kept").Self);
        List<int> refusedEach = [];

        using (tabs.BeginMaking())
        {
            for (int index = 0; index < TabList.Cap; index++)
            {
                _ = context.Open(Base + "held" + index.ToString(CultureInfo.InvariantCulture));
            }

            for (int index = 0; index < 16; index++)
            {
                string name = index.ToString(CultureInfo.InvariantCulture);
                FakePage refused = FakePage.Early(Base + "refused" + name);
                FakeBag document = FakeNet.Frameless(Base + "refused" + name, navigation: true);
                context.Request(document.Self);
                context.Response(FakeNet.Response(document).Self);
                context.Request(FakeNet.Request(refused.Frame, Base + "api/early" + name).Self);
                int before = tabs.DroppedNetEvents;
                context.Report(refused);
                refusedEach.Add(tabs.DroppedNetEvents - before);
                context.Failed(document.Self);
                context.Request(FakeNet.Request(refused.Frame, Base + "api/late" + name).Self);
            }
        }

        context.Report(waiting);

        Assert.All(refusedEach, dropped => Assert.Equal(3, dropped));
        Assert.Equal(16 * 4, tabs.DroppedNetEvents);
        Assert.Equal(["/api/kept pending"], Rows(TabOf(tabs, waiting)));
        Assert.All(tabs.Open, open => Assert.DoesNotContain(Rows(open), row => row.Contains("refused", StringComparison.Ordinal) || row.Contains("/api/early", StringComparison.Ordinal) || row.Contains("/api/late", StringComparison.Ordinal)));
    }

    // A document request held before a mark never shows after it in the table of its tab, nor does its later answer.
    [Fact]
    public void Frameless_AHoldBeforeAMark_NeverShowsAfterIt()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage popup = FakePage.Early(Base + "popup");
        FakeBag document = FakeNet.Frameless(Base + "popup", navigation: true);
        context.Request(document.Self);

        tabs.ResetAll(1);
        context.Report(popup);
        context.Response(FakeNet.Response(document).Self);
        context.Request(FakeNet.Request(popup.Frame, Base + "api/after").Self);

        Assert.Equal(["/api/after pending"], Rows(tabs.Open[1]));
    }
}
