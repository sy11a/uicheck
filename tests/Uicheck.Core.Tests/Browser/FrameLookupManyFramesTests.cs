using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The lookup of a frame on a page of many frames, without a browser: the main frame holds 12 frames of its origin, and
// each call a pass makes for one of them (the check that its document is on the origin of the page, before and after
// the query, and the query of its frame elements) answers after 50 ms. One pass takes about 1.8 s, longer than the time
// of one frame (1 s) and well under the most time a call of the page gets (10 s). The pass that crosses the end of the
// wait still reads every frame: an id that is nowhere answers no frame, and an id in the last frame answers that frame.
// The lookup and the calls run on a virtual clock (LookupClock): no test waits the wait of an address in real time.
public sealed class FrameLookupManyFramesTests
{
    private const string Base = "http://h.example/";

    // The number of frames the main frame holds.
    private const int Count = 12;

    // The time each call of the browser for a frame other than the main frame takes.
    private static readonly TimeSpan _call = TimeSpan.FromMilliseconds(50);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A list of the tabs of a fake context with its first page adopted as the current one, and the last frame of its
    // page. The main frame of the page holds 12 frames of its origin; when the last holds #x, the frame of that element
    // is the last frame itself, otherwise no frame holds #x.
    private static (TabList Tabs, IFrame Last) Started(bool lastHoldsX, LookupClock clock)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage page = FakePage.Make(Base + "main");
        _ = page.Frame.Set("Url", Base + "main").On("Locator", () => Locator([], clock));
        _ = tabs.Adopt(page.Page, current: true);

        IFrame[] frames =
        [
            (IFrame)page.Frame.Self,
            .. Enumerable.Range(0, Count).Select(index => Child(page, index, lastHoldsX && index == Count - 1, clock)),
        ];
        page.Frames = frames;
        return (tabs, frames[^1]);
    }

    // A frame of the origin the main frame of the page holds, whose document has loaded and is on the origin of the page:
    // the check of the browser answers so after the time of a call, for the words of a seal too (its document never
    // changes). Its query matches no frame element, or, when it
    // holds #x, one whose frame is this frame.
    private static IFrame Child(FakePage page, int index, bool holdsX, LookupClock clock)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        IReadOnlyList<IElementHandle> elements = holdsX ? [Element(frame)] : [];
        _ = bag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("Url", Doc(index)).Set("IsDetached", value: false)
            .On("WaitForLoadStateAsync", () => Task.CompletedTask)
            .OnCall("Locator", args => (string)args[0]! switch
            {
                FrameReach.Reached => Counted(1, clock),
                FrameReach.NotReached => Counted(0, clock),
                string seal when SealWords.IsSeal(seal) => Counted(1, clock),
                _ => Locator(elements, clock),
            });
        return frame;
    }

    // The URL of the document of a frame of the page.
    private static string Doc(int index) => Base + "doc" + index.ToString(CultureInfo.InvariantCulture);

    // The answer given, after the time of a call, on the clock the lookup runs on.
    private static async Task<T> AnsweredAsync<T>(T answer, LookupClock clock)
    {
        await Task.Delay(_call, clock, Ct);
        return answer;
    }

    // A locator whose query answers the elements given, after the time of a call.
    private static ILocator Locator(IReadOnlyList<IElementHandle> elements, LookupClock clock)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("ElementHandlesAsync", () => AnsweredAsync(elements, clock));
        return locator;
    }

    // A locator whose count is the one given, after the time of a call.
    private static ILocator Counted(int count, LookupClock clock)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("CountAsync", () => AnsweredAsync(count, clock));
        return locator;
    }

    // A frame element whose frame is the one given; its let-go ends at once.
    private static IElementHandle Element(IFrame content)
    {
        (IElementHandle element, FakeBag bag) = FakeBag.Make<IElementHandle>();
        _ = bag.On("ContentFrameAsync", () => Task.FromResult<IFrame?>(content)).On("DisposeAsync", () => ValueTask.CompletedTask);
        return element;
    }

    // The outcome of frame #x in the current tab: its line and exit, or "timeout" when the command answers its timeout;
    // and the time it took.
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

    // No frame holds #x: every pass reads all 12 frames and finds none, the pass that crosses the end of the wait too.
    // No frame, exit 1, never a timeout; the tab stays at its top. The last pass ends about one pass past the wait, and no
    // sooner than the end of the wait.
    [Fact]
    public async Task Switch_AnIdThatIsNowhere_OnAPageWhosePassTakesLongerThanAFrame_IsNoFrameAsync()
    {
        LookupClock clock = new();
        (TabList tabs, _) = Started(lastHoldsX: false, clock);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("no frame #x exit " + ExitCode.CheckFalse, outcome);
        Assert.Null(tabs.FrameOf(tabs.Current!));
        // The frames of the page are the main frame and the 12 it holds.
        Assert.InRange(took, FrameLookupWindow.Least, FrameLookupWindow.Of(Count + 1));
    }

    // The last of the 12 frames holds #x, whose frame is that frame: the first pass reads every frame and finds it. Made
    // current, exit 0, within the first pass and its checks of the frame; the answer quotes the host of its URL as text
    // of the page.
    [Fact]
    public async Task Switch_AnIdInTheLastFrame_OnAPageWhosePassTakesLongerThanAFrame_IsFoundAsync()
    {
        LookupClock clock = new();
        (TabList tabs, IFrame last) = Started(lastHoldsX: true, clock);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("frame #x p\"http://h.example\"/doc11 exit " + ExitCode.Ok, outcome);
        Assert.Same(last, tabs.FrameOf(tabs.Current!));
        Assert.True(took < TimeSpan.FromSeconds(2.5), took.ToString());
    }
}
