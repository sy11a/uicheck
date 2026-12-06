using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The lookup of a frame at the end of its wait, without a browser: the page holds one frame element of the id in its
// main frame. A lookup that decided nothing by the end of the wait answers its timeout, never that no frame is there: a
// frame that matched and went, a frame that is there but not in the frames of the page the pass copied, a frame element
// whose frame the browser did not tell in the time the pass had left. The pass never runs past its time by much: each
// look at the frame of a frame element gets the time the pass has left, and none starts once it has none. The lookup
// and the slow frame elements run on a virtual clock (LookupClock): each test waits out the wait of an address (5 s) of
// that clock, and none waits it in real time.
public sealed class FrameLookupDeadlineTests
{
    private const string Base = "http://h.example/";

    // The time the browser takes to tell that a frame element has no frame, in the test of the slow elements.
    private static readonly TimeSpan _slowTell = TimeSpan.FromMilliseconds(900);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A list of the tabs of a fake context with its first page adopted as the current one.
    private static (TabList Tabs, FakePage Page) Started()
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage page = FakePage.Make(Base + "main");
        _ = page.Frame.Set("Url", Base + "main");
        _ = tabs.Adopt(page.Page, current: true);
        return (tabs, page);
    }

    // A child frame of the main frame of a page, whose document has loaded; or whose wait for its load is the one given.
    private static IFrame Child(FakePage page, bool detached, Func<Task>? load = null)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("IsDetached", detached).Set("Url", Base + "inner")
            .On("WaitForLoadStateAsync", load ?? (() => Task.CompletedTask));
        return frame;
    }

    // A frame element whose frame the browser tells as the function gives it; its let-go ends at once.
    private static IElementHandle Element(Func<Task<IFrame?>> content)
    {
        (IElementHandle element, FakeBag bag) = FakeBag.Make<IElementHandle>();
        _ = bag.On("ContentFrameAsync", content).On("DisposeAsync", () => ValueTask.CompletedTask);
        return element;
    }

    // The main frame of the page matches the elements given on every query; the page has the frames given.
    private static void Holds(FakePage page, IReadOnlyList<IFrame> frames, IReadOnlyList<IElementHandle> elements)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("ElementHandlesAsync", () => Task.FromResult<IReadOnlyList<IElementHandle>>(elements));
        _ = page.Frame.On("Locator", () => locator);
        page.Frames = frames;
    }

    // The browser tells that the frame element has no frame, after a while of the clock the lookup runs on.
    private static async Task<IFrame?> NoFrameLaterAsync(LookupClock clock)
    {
        await Task.Delay(_slowTell, clock, Ct);
        return null;
    }

    // The outcome of frame #x in the current tab, on the clock given: its line and exit, or "timeout" when the command
    // answers its timeout; and the time of the clock it took.
    private static async Task<(string Outcome, TimeSpan Took)> SwitchAsync(TabList tabs, LookupClock clock)
    {
        string outcome = await clock.RunAsync(
            async () =>
            {
                try
                {
                    Answer answer = await FrameCommand.SwitchAsync(tabs, tabs.Current!, "#x", layer: null, profile: null, clock, Ct);
                    return answer.Line + " exit " + answer.Code;
                }
                catch (TimeoutException)
                {
                    return "timeout";
                }
            },
            Ct);

        return (outcome, clock.Ended);
    }

    // The time a lookup took lies in the window of a lookup that waited out its wait, on a page of the frames given.
    private static void InWindow(TimeSpan took, int frames) =>
        Assert.InRange(took, FrameLookupWindow.Least, FrameLookupWindow.Of(frames));

    // The frame element's frame is in the frames of the page but went: it matched, and went, on every look. Its load is
    // never waited for (it would never come; here the wait ends only with the test), so it is looked for again at once
    // each time. The lookup decided nothing: a timeout once the wait is over, and the tab stays at its top. The test's
    // own bound ends a lookup that waits for the load.
    [Fact(Timeout = 30_000)]
    public async Task Switch_TheMatchWentAtTheEndOfTheWait_IsATimeoutAsync()
    {
        (TabList tabs, FakePage page) = Started();
        int loads = 0;
        CancellationToken testEnds = TestContext.Current.CancellationToken;
        IFrame went = Child(page, detached: true, async () =>
        {
            _ = Interlocked.Increment(ref loads);
            TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (testEnds.Register(() => ended.TrySetResult()))
            {
                await ended.Task;
            }
        });
        IFrame[] frames = [(IFrame)page.Frame.Self, went];
        Holds(page, frames, [Element(() => Task.FromResult<IFrame?>(went))]);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, new LookupClock());

        Assert.Equal("timeout", outcome);
        Assert.Equal(0, Volatile.Read(ref loads));
        InWindow(took, frames.Length);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // The frame element's frame is attached, but the frames of the page never hold it (it came after the copy of each
    // pass): no pass decides, so a timeout once the wait is over, never no frame.
    [Fact]
    public async Task Switch_AnAttachedFrameMissingFromTheCopy_IsATimeoutAsync()
    {
        (TabList tabs, FakePage page) = Started();
        IFrame later = Child(page, detached: false);
        Holds(page, [(IFrame)page.Frame.Self], [Element(() => Task.FromResult<IFrame?>(later))]);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, new LookupClock());

        Assert.Equal("timeout", outcome);
        InWindow(took, 1);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // Four frame elements whose frame the browser tells (none) only after 900 ms each: the last pass gets the time left
    // of the wait, each element of it no more than the pass has left, so the lookup ends by about the end of the wait
    // with a timeout (the last pass did not decide), not 2 s past it with no frame.
    [Fact]
    public async Task Switch_SlowFrameElements_EndByTheEndOfTheWaitWithATimeoutAsync()
    {
        (TabList tabs, FakePage page) = Started();
        LookupClock clock = new();
        IFrame[] frames = [(IFrame)page.Frame.Self];
        Holds(page, frames, [.. Enumerable.Range(0, 4).Select(_ => Element(async () => await NoFrameLaterAsync(clock)))]);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("timeout", outcome);
        InWindow(took, frames.Length);
    }
}
