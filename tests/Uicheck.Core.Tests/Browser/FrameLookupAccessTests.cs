using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The access of a frame the lookup found, without a browser: the main frame holds one frame element of the id, whose
// frame is a frame of the page. The access is judged before the load of the frame's document is waited for: a frame the
// URLs refuse (an empty document with a fragment, a document of another origin) or the check of the browser refuses
// answers at once, and its load is never waited for. A frame the tool may read is waited for as before, and its
// answer says loading when the load never comes; its access is judged again once the wait ended, as its document is
// then. The lookup runs on a virtual clock (LookupClock), and the load of the fake waits its timeout on that clock.
public sealed class FrameLookupAccessTests
{
    private const string Base = "http://h.example/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A list of the tabs of a fake context with its first page adopted as the current one; its main frame holds a frame
    // element #x whose frame is the frame given (a frame of the page).
    private static TabList Started(FakePage page, IFrame frame)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        _ = page.Frame.Set("Url", Base + "main").On("Locator", () => Query([Element(frame)]));
        page.Frames = [(IFrame)page.Frame.Self, frame];
        _ = tabs.Adopt(page.Page, current: true);
        return tabs;
    }

    // A locator whose query answers the elements given at once.
    private static ILocator Query(IReadOnlyList<IElementHandle> elements)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("ElementHandlesAsync", () => Task.FromResult(elements));
        return locator;
    }

    // A frame element whose frame is the one given; its let-go ends at once.
    private static IElementHandle Element(IFrame content)
    {
        (IElementHandle element, FakeBag bag) = FakeBag.Make<IElementHandle>();
        _ = bag.On("ContentFrameAsync", () => Task.FromResult<IFrame?>(content)).On("DisposeAsync", () => ValueTask.CompletedTask);
        return element;
    }

    // The frame of #x: a frame of the main frame of the page, at the URL the state gives. The check of the browser
    // answers the reach the state gives (yes or no) and goes to the calls as "reach yes" or "reach no"; the words of a
    // seal ask for yes in a document that never changes, so they answer and go to the calls as yes does; its query
    // matches nothing. The wait for its load goes to the calls as "load"; it ends at once when the state says the load
    // came, and otherwise fails with a timeout once the timeout it was given is over on the clock. Once the wait ended,
    // the state's turn runs (the frame may change meanwhile).
    private static IFrame Frame(FakePage page, FrameState state, LookupClock clock)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("IsDetached", value: false)
            .Get("Url", () => state.Url)
            .OnCall("WaitForLoadStateAsync", args => LoadAsync(state, Timeout(args[1]), clock))
            .OnCall("Locator", args => (string)args[0]! switch
            {
                FrameReach.Reached => Reach(state, yes: true),
                FrameReach.NotReached => Reach(state, yes: false),
                string seal when SealWords.IsSeal(seal) => Reach(state, yes: true),
                _ => Query([]),
            });
        return frame;
    }

    // The locator of one selector of the reach engine: it matches the root when its word is the state's verdict.
    private static ILocator Reach(FrameState state, bool yes)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("CountAsync", () =>
        {
            state.Called(yes ? "reach yes" : "reach no");
            return state.Fault?.Invoke(state.Asks) is { } fault
                ? Task.FromException<int>(fault)
                : Task.FromResult(state.Reached == yes ? 1 : 0);
        });
        return locator;
    }

    // The timeout of the options of a wait for a load, read by its name: none gives the 30 s of the driver.
    private static TimeSpan Timeout(object? options)
    {
        object? timeout = options?.GetType().GetProperty("Timeout")?.GetValue(options);
        return TimeSpan.FromMilliseconds(timeout is float milliseconds ? milliseconds : 30_000);
    }

    private static async Task LoadAsync(FrameState state, TimeSpan timeout, LookupClock clock)
    {
        state.Called("load");
        try
        {
            if (!state.Loads)
            {
                await Task.Delay(timeout, clock, Ct);
                throw new TimeoutException("the load did not come in time");
            }
        }
        finally
        {
            state.Turn?.Invoke(state);
        }
    }

    // The outcome of frame #x in the current tab, on the clock given: its line and exit; and the time of the clock it
    // took.
    private static async Task<(string Outcome, TimeSpan Took)> SwitchAsync(TabList tabs, LookupClock clock)
    {
        Answer answer = await clock.RunAsync(
            async () => await FrameCommand.SwitchAsync(tabs, tabs.Current!, "#x", layer: null, profile: null, clock, Ct),
            Ct);
        return (answer.Line + " exit " + answer.Code, clock.Ended);
    }

    // A frame the URLs refuse answers its refusal at once: its load is never waited for, the browser is never asked, and
    // the tab stays at its top.
    [Theory]
    [InlineData("about:blank#x", "frame #x unreadable")]
    [InlineData("http://other.example/doc", "frame #x cross-origin")]
    public async Task Switch_AFrameTheUrlsRefuse_AnswersAtOnceWithoutAWaitForItsLoadAsync(string location, string line)
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new() { Url = location, Loads = false, Reached = true };
        TabList tabs = Started(page, Frame(page, state, clock));

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal(line + " exit " + ExitCode.Unavailable, outcome);
        Assert.Empty(state.Calls);
        Assert.Equal(TimeSpan.Zero, took);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // A frame of the origin by its URL that the browser does not reach (a sandboxed frame) answers cross-origin at once:
    // its load is never waited for, and the tab stays at its top.
    [Fact]
    public async Task Switch_AFrameTheBrowserDoesNotReach_AnswersCrossOriginWithoutAWaitForItsLoadAsync()
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new() { Url = Base + "doc", Loads = false, Reached = false };
        TabList tabs = Started(page, Frame(page, state, clock));

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("frame #x cross-origin exit " + ExitCode.Unavailable, outcome);
        Assert.DoesNotContain("load", state.Calls, StringComparer.Ordinal);
        Assert.Equal(TimeSpan.Zero, took);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // A frame the tool may read whose load never comes is judged, waited for to the end of the wait, judged again, and
    // made current all the same: its answer says loading.
    [Fact]
    public async Task Switch_AReadableFrameWhoseLoadNeverComes_IsCurrentAndSaysLoadingAsync()
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new() { Url = Base + "doc", Loads = false, Reached = true };
        IFrame frame = Frame(page, state, clock);
        TabList tabs = Started(page, frame);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("frame #x p\"http://h.example\"/doc loading exit " + ExitCode.Ok, outcome);
        Assert.Equal(["reach yes", "load", "reach yes"], state.Calls.TakeLast(3), StringComparer.Ordinal);
        _ = Assert.Single(state.Calls, call => call is "load");
        Assert.InRange(took, AddressResolver.ElementWait, AddressResolver.ElementWait + TimeSpan.FromMilliseconds(100));
        Assert.Same(frame, tabs.FrameOf(tabs.Current!));
    }

    // A frame the tool may read whose document loads is current at once, judged before and after its load.
    [Fact]
    public async Task Switch_AReadableFrameThatLoads_IsCurrentAtOnceAsync()
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new() { Url = Base + "doc", Loads = true, Reached = true };
        IFrame frame = Frame(page, state, clock);
        TabList tabs = Started(page, frame);

        (string outcome, TimeSpan took) = await SwitchAsync(tabs, clock);

        Assert.Equal("frame #x p\"http://h.example\"/doc exit " + ExitCode.Ok, outcome);
        Assert.Equal(["reach yes", "load", "reach yes"], state.Calls.TakeLast(3), StringComparer.Ordinal);
        Assert.Equal(TimeSpan.Zero, took);
        Assert.Same(frame, tabs.FrameOf(tabs.Current!));
    }

    // A frame that was readable when it was found and turned unreadable while its load was waited for (sandboxed, or its
    // document became an empty one with a fragment) is judged again after the wait and refused; the tab stays at its
    // top.
    [Theory]
    [InlineData(true, "frame #x cross-origin")]
    [InlineData(false, "frame #x unreadable")]
    public async Task Switch_AFrameThatTurnedUnreadableDuringItsLoad_IsRefusedAfterTheWaitAsync(bool sandboxed, string line)
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new()
        {
            Url = Base + "doc",
            Loads = true,
            Reached = true,
            Turn = turned =>
            {
                if (sandboxed)
                {
                    turned.Reached = false;
                }
                else
                {
                    turned.Url = "about:blank#x";
                }
            },
        };
        TabList tabs = Started(page, Frame(page, state, clock));

        (string outcome, _) = await SwitchAsync(tabs, clock);

        Assert.Equal(line + " exit " + ExitCode.Unavailable, outcome);
        Assert.Contains("load", state.Calls, StringComparer.Ordinal);
        Assert.Equal("reach yes", state.Calls[state.Calls.IndexOf("load") - 1]);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // A failure of Playwright with the message given.
    private static Exception Failure(string message)
    {
        Type failure = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(failure, message)!;
    }

    // The words of the driver for a selector of an engine it does not have.
    private static Exception UnknownEngine() => Failure("Unknown engine \"uicheck-reach\" while parsing selector uicheck-reach=yes");

    // A driver without the engine of the check refuses its selector: the lookup fails at once with the failure of the
    // check (the command answers command failed), never waits the wait of an address for a frame it could never check,
    // never waits for the load of the frame, and the tab stays at its top.
    [Fact]
    public async Task Switch_ADriverWithoutTheEngineOfTheCheck_FailsAtOnceAsync()
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new() { Url = Base + "doc", Loads = true, Reached = true, Fault = _ => UnknownEngine() };
        TabList tabs = Started(page, Frame(page, state, clock));

        Exception failed = await Assert.ThrowsAnyAsync<Exception>(async () => await SwitchAsync(tabs, clock));

        _ = Assert.IsType<FrameCheckException>(failed);
        Assert.Equal("PlaywrightException", failed.InnerException?.GetType().Name);
        Assert.Equal(TimeSpan.Zero, clock.Ended);
        Assert.Equal(["reach yes"], state.Calls, StringComparer.Ordinal);
        Assert.Null(tabs.FrameOf(tabs.Current!));
    }

    // Any other failure of the browser in the check is no failure of the check: the frame is looked at again. A check
    // that fails on its first two asks and then answers finds the frame a few looks later, well before the wait is over;
    // one that always fails ends the wait with its timeout, never a refusal or a failure of the check.
    [Theory]
    [InlineData(2, "frame #x p\"http://h.example\"/doc exit Ok")]
    [InlineData(int.MaxValue, "timeout")]
    public async Task Switch_AnotherFailureOfTheBrowserInTheCheck_IsLookedAtAgainAsync(int failures, string expected)
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        FrameState state = new()
        {
            Url = Base + "doc",
            Loads = true,
            Reached = true,
            Fault = ask => ask <= failures ? Failure("the document is being replaced") : null,
        };
        TabList tabs = Started(page, Frame(page, state, clock));

        string outcome;
        try
        {
            outcome = (await SwitchAsync(tabs, clock)).Outcome;
        }
        catch (TimeoutException)
        {
            outcome = "timeout";
        }

        Assert.Equal(expected, outcome);
        if (failures == int.MaxValue)
        {
            Assert.InRange(clock.Ended, AddressResolver.ElementWait, FrameLookupWindow.Of(2));
        }
        else
        {
            Assert.True(clock.Ended < TimeSpan.FromSeconds(1), clock.Ended.ToString());
        }
    }

    // The check of a frame on its own, as a command in the frame asks it: a driver without the engine fails it with the
    // failure of the check, on either of its two asks, for the access and for the refusal of an address.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Check_ADriverWithoutTheEngine_FailsWithTheFailureOfTheCheckAsync(int refusedAsk)
    {
        LookupClock clock = new();
        FakePage page = FakePage.Make(Base + "main");
        _ = page.Frame.Set("Url", Base + "main");
        FrameState state = new()
        {
            Url = Base + "doc",
            Loads = true,
            Reached = false,
            Fault = ask => ask % 2 == refusedAsk % 2 ? UnknownEngine() : null,
        };
        IFrame frame = Frame(page, state, clock);

        _ = await Assert.ThrowsAsync<FrameCheckException>(async () => await FrameScope.AccessAsync(frame, PageCall.Bound, clock, Ct));
        _ = await Assert.ThrowsAsync<FrameCheckException>(async () => await FrameScope.RefusalAsync(frame, "css:#who", Ct));
    }

    // What a fake frame is and does: its URL, whether its load comes, whether the browser reaches its document, what
    // changes once the wait for its load ended, and the calls it got.
    private sealed class FrameState
    {
        private readonly Lock _gate = new();
        private readonly List<string> _calls = [];

        public string Url { get; set; } = string.Empty;

        public bool Reached { get; set; }

        public bool Loads { get; init; }

        public Action<FrameState>? Turn { get; init; }

        // The failure of the browser the check of the frame meets at the ask given (counted from 1); none when null.
        public Func<int, Exception?>? Fault { get; init; }

        // The asks of the check so far.
        public int Asks
        {
            get
            {
                lock (_gate)
                {
                    return _calls.Count(call => call.StartsWith("reach", StringComparison.Ordinal));
                }
            }
        }

        public List<string> Calls
        {
            get
            {
                lock (_gate)
                {
                    return [.. _calls];
                }
            }
        }

        public void Called(string call)
        {
            lock (_gate)
            {
                _calls.Add(call);
            }
        }
    }
}
