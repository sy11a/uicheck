using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The current frame of each tab, without a browser: a tab addresses the main frame of its page until a frame is made
// current; that frame stays current until another one is. No event of the page changes it: a new document of the main
// frame, a navigation within the document and a navigation of a child frame all keep it. Each tab has its own, and a
// tab that went takes none. TopAll sets every open tab at its top at once, and leaves a tab that went as it is.
public sealed class TabListFrameTests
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

    // A child frame of the main frame of a page.
    private static IFrame Child(FakePage page)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("IsDetached", value: false).Set("Url", Base + "inner");
        return frame;
    }

    // The main frame of the page asks for a new document and commits it, as the browser reports a navigation of the
    // page: its request first, then the navigation of the frame.
    private static void NewDocument(FakePage page, string url)
    {
        FakeBag request = FakeNet.Request(page.Frame, url).Set("IsNavigationRequest", value: true).Set("ResourceType", "document");
        page.Raise("Request", request.Self);
        _ = page.Frame.Set("Url", url);
        page.Raise("FrameNavigated", page.Frame.Self);
    }

    [Fact]
    public void CurrentFrame_NoTabYet_IsNull()
    {
        TabList tabs = new(new TabHooks());

        Assert.Null(tabs.CurrentFrame);
        Assert.Null(tabs.Current);
    }

    // Until a frame is made current, the tab addresses the main frame of its page; FrameOf says the main frame as null.
    [Fact]
    public void CurrentFrame_BeforeASwitch_IsTheMainFrameOfThePage()
    {
        (TabList tabs, _, FakePage first) = Started();

        Assert.Same(first.Frame.Self, tabs.CurrentFrame);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    [Fact]
    public void SetFrame_AFrameOfTheCurrentTab_IsItsCurrentFrame_UntilNullSetsTheTopBack()
    {
        (TabList tabs, _, FakePage first) = Started();
        Tab tab = tabs.Current!;
        IFrame child = Child(first);

        bool set = tabs.SetFrame(tab, child);
        IFrame? current = tabs.CurrentFrame;
        IFrame? of = tabs.FrameOf(tab);
        bool back = tabs.SetFrame(tab, frame: null);

        Assert.True(set);
        Assert.Same(child, current);
        Assert.Same(child, of);
        Assert.True(back);
        Assert.Null(tabs.FrameOf(tab));
        Assert.Same(first.Frame.Self, tabs.CurrentFrame);
    }

    // A tab that went takes no frame: the set answers false and changes nothing.
    [Fact]
    public void SetFrame_OnATabThatWent_IsFalse()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");
        Tab gone = tabs.Open[1];
        second.Close();

        bool set = tabs.SetFrame(gone, Child(second));

        Assert.False(set);
        Assert.Null(tabs.FrameOf(gone));
        Assert.Same(first.Frame.Self, tabs.CurrentFrame);
    }

    // The current tab went while another is open: there is no current tab, so no current frame either.
    [Fact]
    public void CurrentFrame_TheCurrentTabWent_IsNull()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        Assert.True(tabs.SetFrame(tabs.Current!, Child(first)));
        _ = context.Open(Base + "b");

        first.Close();

        Assert.Null(tabs.Current);
        Assert.Null(tabs.CurrentFrame);
    }

    // Each tab keeps its own frame: a switch of the tab addresses the frame of that tab, and the frame of the other one
    // is there again after a switch back.
    [Fact]
    public void SetFrame_IsPerTab()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");
        Tab one = tabs.Current!;
        Tab two = tabs.Open[1];
        IFrame child = Child(first);
        Assert.True(tabs.SetFrame(one, child));

        Assert.True(tabs.MakeCurrent(two));
        IFrame? onTwo = tabs.CurrentFrame;
        Assert.True(tabs.MakeCurrent(one));

        Assert.Same(second.Frame.Self, onTwo);
        Assert.Null(tabs.FrameOf(two));
        Assert.Same(child, tabs.CurrentFrame);
    }

    // A new document of the main frame keeps the frame current: the frame that went with the old document answers frame
    // gone until a command makes another one current, and the top of the new document is never read in its place.
    [Fact]
    public void NewDocument_OfTheMainFrame_KeepsTheFrame()
    {
        (TabList tabs, _, FakePage first) = Started();
        Tab tab = tabs.Current!;
        IFrame child = Child(first);
        Assert.True(tabs.SetFrame(tab, child));

        NewDocument(first, Base + "next");

        Assert.Same(child, tabs.FrameOf(tab));
        Assert.Same(child, tabs.CurrentFrame);
    }

    // A navigation within the document (history.pushState, a fragment) asks for no document: the frame stays.
    [Fact]
    public void NavigationWithinTheDocument_KeepsTheFrame()
    {
        (TabList tabs, _, FakePage first) = Started();
        Tab tab = tabs.Current!;
        IFrame child = Child(first);
        Assert.True(tabs.SetFrame(tab, child));

        _ = first.Frame.Set("Url", Base + "pushed");
        first.Raise("FrameNavigated", first.Frame.Self);

        Assert.Same(child, tabs.FrameOf(tab));
    }

    // A navigation of a child frame is no new document of the page: the frame stays.
    [Fact]
    public void NavigationOfAChildFrame_KeepsTheFrame()
    {
        (TabList tabs, _, FakePage first) = Started();
        Tab tab = tabs.Current!;
        IFrame child = Child(first);
        Assert.True(tabs.SetFrame(tab, child));

        first.Raise("FrameNavigated", child);

        Assert.Same(child, tabs.FrameOf(tab));
    }

    // The new document of one tab changes the frame of neither tab.
    [Fact]
    public void NewDocument_OfAnotherTab_KeepsTheFramesOfBothTabs()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");
        Tab one = tabs.Current!;
        Tab two = tabs.Open[1];
        IFrame child = Child(first);
        IFrame other = Child(second);
        Assert.True(tabs.SetFrame(one, child));
        Assert.True(tabs.SetFrame(two, other));

        NewDocument(second, Base + "b2");

        Assert.Same(child, tabs.FrameOf(one));
        Assert.Same(other, tabs.FrameOf(two));
    }

    // TopAll sets every open tab at its top and says that the current tab had a frame; the current tab stays current.
    [Fact]
    public void TopAll_EveryOpenTab_GoesToItsTop_AndSaysTheCurrentTabHadAFrame()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");
        Tab one = tabs.Current!;
        Tab two = tabs.Open[1];
        Assert.True(tabs.SetFrame(one, Child(first)));
        Assert.True(tabs.SetFrame(two, Child(second)));

        bool had = tabs.TopAll();

        Assert.True(had);
        Assert.Null(tabs.FrameOf(one));
        Assert.Null(tabs.FrameOf(two));
        Assert.Same(one, tabs.Current);
        Assert.Same(first.Frame.Self, tabs.CurrentFrame);
    }

    // The current tab is at its top: TopAll says no frame, and another tab in a frame still goes to its top.
    [Fact]
    public void TopAll_TheCurrentTabAtItsTop_IsFalse_AndAnotherTabGoesToItsTop()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        Tab two = tabs.Open[1];
        Assert.True(tabs.SetFrame(two, Child(second)));

        bool had = tabs.TopAll();

        Assert.False(had);
        Assert.Null(tabs.FrameOf(two));
    }

    // A tab that went is left as it is: it keeps the frame it had, and TopAll says nothing of it.
    [Fact]
    public void TopAll_ATabThatWent_IsLeftAsItIs()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        Tab gone = tabs.Open[1];
        IFrame other = Child(second);
        Assert.True(tabs.SetFrame(gone, other));
        second.Close();

        bool had = tabs.TopAll();

        Assert.False(had);
        Assert.Same(other, tabs.FrameOf(gone));
    }

    // The current tab went while another is open: there is no current tab, so TopAll says no frame; the open tab goes
    // to its top.
    [Fact]
    public void TopAll_TheCurrentTabWent_IsFalse_AndTheOpenTabGoesToItsTop()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        Assert.True(tabs.SetFrame(tabs.Current!, Child(first)));
        FakePage second = context.Open(Base + "b");
        Tab two = tabs.Open[1];
        Assert.True(tabs.SetFrame(two, Child(second)));
        first.Close();

        bool had = tabs.TopAll();

        Assert.False(had);
        Assert.Null(tabs.Current);
        Assert.Null(tabs.FrameOf(two));
    }

    [Fact]
    public void TopAll_NoTab_IsFalse()
    {
        TabList tabs = new(new TabHooks());

        Assert.False(tabs.TopAll());
    }

    [Fact]
    public void FrameOfAndSetFrame_NullTab_Throw()
    {
        (TabList tabs, _, _) = Started();

        _ = Assert.Throws<ArgumentNullException>(() => tabs.FrameOf(null!));
        _ = Assert.Throws<ArgumentNullException>(() => tabs.SetFrame(null!, frame: null));
    }
}
