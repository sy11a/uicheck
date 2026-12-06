using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The seal of the checks of a frame, without a browser. The first check with a seal that lets the frame be read asks
// its document with the word that marks it; every later check with the seal asks with the word that finds the mark; a
// check that refused the frame marks nothing, so the next check marks. A seal belongs to the frame it marked: a check of
// another frame with it fails at once, without a call. The region of a tree read without a session carries the seal of
// its checks: a check of a region no tree resolved is refused as a wrong argument, and a region whose seal never marked
// a document (it was resolved in the main frame) is refused in any other frame as one that moved to another origin,
// without a call of the browser.
public sealed class FrameSealScopeTests
{
    private const string Main = "http://127.0.0.1:5000/__frames";

    private const string Near = "http://127.0.0.1:5000/__frames/doc/near";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FakePage Page()
    {
        FakePage page = FakePage.Make(Main);
        _ = page.Frame.Set("Url", Main);
        return page;
    }

    // A frame of the main frame, at the URL near; its check answers the verdict the box gives (true: yes) for the plain
    // words and for the words of a seal, as the engine does in a document that never changes, and each ask goes to the
    // calls as its word: "yes", "no", "mark" or "held".
    private static IFrame Child(FakePage page, Verdict reached, List<string> calls)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("Url", Near).Set("IsDetached", value: false)
            .OnCall("Locator", args =>
            {
                string selector = (string)args[0]!;
                string word = selector switch
                {
                    FrameReach.Reached => "yes",
                    FrameReach.NotReached => "no",
                    _ when SealWords.IsMark(selector) => "mark",
                    _ when SealWords.IsHeld(selector) => "held",
                    _ => throw new InvalidOperationException("no selector of the check: " + selector),
                };
                (ILocator locator, FakeBag answer) = FakeBag.Make<ILocator>();
                _ = answer.On("CountAsync", () =>
                {
                    lock (calls)
                    {
                        calls.Add(word);
                    }

                    bool yes = word is not "no";
                    return Task.FromResult(yes == reached.Value ? 1 : 0);
                });
                return locator;
            });
        return frame;
    }

    // The first check with a seal marks, the next ones ask for the mark, and both carry one mark.
    [Fact]
    public async Task AccessAsync_ASeal_MarksFirstAndAsksForTheMarkAfterAsync()
    {
        FakePage page = Page();
        List<string> calls = [];
        Verdict reached = new() { Value = true };
        IFrame frame = Child(page, reached, calls);
        FrameSeal seal = new();

        FrameAccess first = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);
        FrameAccess second = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);
        FrameAccess third = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);

        Assert.Equal((FrameAccess.Readable, FrameAccess.Readable, FrameAccess.Readable), (first, second, third));
        Assert.Equal(["mark", "held", "held"], calls);
    }

    // A check that refused the frame marks nothing: the next check with the seal marks the document it lets read.
    [Fact]
    public async Task AccessAsync_ASealWhoseFirstCheckRefused_MarksAtTheNextCheckAsync()
    {
        FakePage page = Page();
        List<string> calls = [];
        Verdict reached = new() { Value = false };
        IFrame frame = Child(page, reached, calls);
        FrameSeal seal = new();

        FrameAccess refused = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);
        reached.Value = true;
        FrameAccess read = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);
        FrameAccess again = await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct);

        Assert.Equal((FrameAccess.CrossOrigin, FrameAccess.Readable, FrameAccess.Readable), (refused, read, again));
        Assert.Equal(["mark", "no", "mark", "held"], calls);
    }

    // One seal on two frames: the check of the second frame fails at once, and asks it nothing.
    [Fact]
    public async Task AccessAsync_OneSealOnTwoFrames_ThrowsWithoutACallAsync()
    {
        FakePage page = Page();
        List<string> firstCalls = [];
        List<string> secondCalls = [];
        Verdict reached = new() { Value = true };
        IFrame first = Child(page, reached, firstCalls);
        IFrame second = Child(page, reached, secondCalls);
        FrameSeal seal = new();

        Assert.Equal(FrameAccess.Readable, await FrameScope.AccessAsync(first, seal, PageCall.Bound, new LookupClock(), Ct));
        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await FrameScope.AccessAsync(second, seal, PageCall.Bound, new LookupClock(), Ct));
        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await FrameScope.RefusalAsync(second, "css:#who", seal, Ct));

        Assert.Equal(["mark"], firstCalls);
        Assert.Empty(secondCalls);
    }

    // The main frame is never checked, so a seal never marks it: its checks ask nothing, and the seal stays free.
    [Fact]
    public async Task AccessAsync_TheMainFrame_LeavesTheSealUnmarkedAsync()
    {
        FakePage page = Page();
        List<string> calls = [];
        Verdict reached = new() { Value = true };
        IFrame frame = Child(page, reached, calls);
        FrameSeal seal = new();

        Assert.Null(await FrameScope.RefusalAsync((IFrame)page.Frame.Self, "css:#who", seal, Ct));
        Assert.Equal(FrameAccess.Readable, await FrameScope.AccessAsync(frame, seal, PageCall.Bound, new LookupClock(), Ct));

        Assert.Equal(["mark"], calls);
    }

    // A locator no tree resolved is a wrong argument of the check of a region; the frame is never asked.
    [Fact]
    public async Task FrameRefusalAsync_ALocatorNoTreeResolved_ThrowsAsync()
    {
        FakePage page = Page();
        List<string> calls = [];
        Verdict reached = new() { Value = true };
        IFrame frame = Child(page, reached, calls);
        (ILocator stranger, FakeBag _) = FakeBag.Make<ILocator>();

        ArgumentException thrown = await Assert.ThrowsAsync<ArgumentException>(
            async () => await TreeCommand.FrameRefusalAsync(frame, "css:#who", stranger, Ct));

        Assert.Equal("located", thrown.ParamName);
        Assert.Empty(calls);
    }

    // The region of a tree resolved in the main frame carries a seal that marked no document. Checked in the main frame,
    // it is readable; checked in another frame, it is refused as one that moved to another origin, exit 3, and that
    // frame is never asked (its fake has no member but its parent, so any call fails the test).
    [Fact]
    public async Task FrameRefusalAsync_ARegionWhoseSealMarkedNoDocument_IsCrossOriginInAnotherFrameWithoutACallAsync()
    {
        FakePage page = Page();
        (ILocator region, FakeBag regionBag) = FakeBag.Make<ILocator>();
        _ = regionBag.On("CountAsync", () => Task.FromResult(1)).On("WaitForAsync", () => Task.CompletedTask);
        _ = page.Frame.On("Locator", () => region);
        ILocator? located = null;

        Answer tree = await TreeCommand.RunOnPageAsync(
            (IFrame)page.Frame.Self,
            layer: null,
            "css:#r",
            address =>
            {
                located = address.Locator;
                return Task.FromResult(new Answer("tree", ExitCode.Ok));
            },
            Ct);
        (IFrame other, FakeBag otherBag) = FakeBag.Make<IFrame>();
        _ = otherBag.Set("ParentFrame", page.Frame.Self);

        Answer? inMain = await TreeCommand.FrameRefusalAsync((IFrame)page.Frame.Self, "css:#r", located!, Ct);
        Answer? inOther = await TreeCommand.FrameRefusalAsync(other, "css:#r", located!, Ct);

        Assert.Equal(("tree", ExitCode.Ok), (tree.Line, tree.Code));
        Assert.Same(region, located);
        Assert.Null(inMain);
        Assert.Equal(("frame cross-origin: css:#r", ExitCode.Unavailable), (inOther?.Line, inOther?.Code));
    }

    // A verdict a test turns: true is yes.
    private sealed class Verdict
    {
        public bool Value { get; set; }
    }
}
