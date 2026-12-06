using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The check of a frame by the browser on top of the rule of the URLs, without a browser: the main frame is never asked;
// a frame the URLs refuse, or that went, is answered by them, and no frame is asked; any other frame is asked link by
// link from the main frame down, each link in its own frame with the selector of the reach engine (yes first, no when
// yes matches nothing), and the first link not reached makes the frame cross-origin without asking the links below it.
// A link that matches neither selector gave no answer: the check fails as a failure of the browser does, and nothing is
// read. A failure of the browser while the frame went is frame gone; while it is still there, the failure is the
// caller's. Whether a document is on the origin of the page is the browser's to tell: here each frame answers the count
// the test gives it.
public sealed class FrameScopeReachTests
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

    // A frame held by the frame given, at the URL given; it has no locator until a test gives one, so a check that asks
    // it fails the test.
    private static (IFrame Frame, FakeBag Bag) Child(FakePage page, IFrame parent, string url)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", parent).Set("Url", url).Set("IsDetached", value: false);
        return (frame, bag);
    }

    // The frame answers the selectors of the reach engine: the count of yes is 1 when it is reached, the count of no is
    // 1 when it is not, each 0 otherwise; with answers false, both are 0. Each ask goes to the list of the calls as the
    // name of the frame and the word of the selector.
    private static void Reached(FakeBag frame, string name, bool reached, List<string> calls, bool answers = true)
    {
        _ = frame.OnCall("Locator", args =>
        {
            string selector = (string)args[0]!;
            Assert.True(selector is FrameReach.Reached or FrameReach.NotReached, selector);
            bool yes = string.Equals(selector, FrameReach.Reached, StringComparison.Ordinal);
            (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
            _ = bag.On("CountAsync", () =>
            {
                lock (calls)
                {
                    calls.Add(name + (yes ? " yes" : " no"));
                }

                return Task.FromResult(answers && yes == reached ? 1 : 0);
            });
            return locator;
        });
    }

    private static Exception Failure(string message)
    {
        Type failure = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(failure, message)!;
    }

    // The main frame is read without a call: its fake has no locator, so a call would fail the test.
    [Fact]
    public async Task RefusalAsync_TheMainFrame_AsksNothingAsync()
    {
        FakePage page = Page();

        Assert.Null(await FrameScope.RefusalAsync((IFrame)page.Frame.Self, "css:#who", Ct));
        Assert.Equal(FrameAccess.Readable, await FrameScope.AccessAsync((IFrame)page.Frame.Self, PageCall.Bound, new LookupClock(), Ct));
    }

    // The URLs decide first: an empty document with a fragment stays unreadable, a frame of another origin stays
    // cross-origin, a frame that went is frame gone, and no frame is asked.
    [Theory]
    [InlineData("about:blank#x", false, "frame unreadable: css:#who", ExitCode.Unavailable)]
    [InlineData("http://localhost:5000/__frames/doc/far", false, "frame cross-origin: css:#who", ExitCode.Unavailable)]
    [InlineData(Near, true, "frame gone: css:#who", ExitCode.CheckFalse)]
    public async Task RefusalAsync_AFrameTheUrlsRefuse_AsksNoFrameAsync(string location, bool detached, string line, ExitCode code)
    {
        FakePage page = Page();
        (IFrame frame, FakeBag bag) = Child(page, (IFrame)page.Frame.Self, location);
        _ = bag.Set("IsDetached", detached);

        Answer? refused = await FrameScope.RefusalAsync(frame, "css:#who", Ct);

        Assert.NotNull(refused);
        Assert.Equal((line, code), (refused.Line, refused.Code));
    }

    // Each link is asked from the main frame down, in its own frame: yes first, and no only when yes matched nothing. The
    // first link not reached makes the frame cross-origin, and the links below it are never asked.
    [Theory]
    [InlineData(true, true, null, "outer yes|inner yes")]
    [InlineData(true, false, "frame cross-origin: css:#who", "outer yes|inner yes|inner no")]
    [InlineData(false, true, "frame cross-origin: css:#who", "outer yes|outer no")]
    public async Task RefusalAsync_AFrameTheUrlsLetRead_IsAskedFromTheMainFrameDownAsync(bool outerReached, bool innerReached, string? line, string asked)
    {
        FakePage page = Page();
        List<string> calls = [];
        (IFrame outer, FakeBag outerBag) = Child(page, (IFrame)page.Frame.Self, Near);
        (IFrame inner, FakeBag innerBag) = Child(page, outer, "about:srcdoc");
        Reached(outerBag, "outer", outerReached, calls);
        Reached(innerBag, "inner", innerReached, calls);

        Answer? refused = await FrameScope.RefusalAsync(inner, "css:#who", Ct);

        Assert.Equal(line, refused?.Line);
        Assert.Equal(line is null ? null : ExitCode.Unavailable, refused?.Code);
        Assert.Equal(asked.Split('|'), calls, StringComparer.Ordinal);
    }

    // The access of a frame of the origin reached at every link is readable; one link not reached makes it cross-origin.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccessAsync_TheAnswerOfTheEngine_DecidesAFrameTheUrlsLetReadAsync(bool reached)
    {
        FrameAccess access = reached ? FrameAccess.Readable : FrameAccess.CrossOrigin;
        FakePage page = Page();
        List<string> calls = [];
        (IFrame frame, FakeBag bag) = Child(page, (IFrame)page.Frame.Self, Near);
        Reached(bag, "near", reached, calls);

        Assert.Equal(access, await FrameScope.AccessAsync(frame, PageCall.Bound, new LookupClock(), Ct));
    }

    // A link that matches neither yes nor no gave no answer (the driver could not run the query, or the engine is not
    // registered): the check fails as a failure of the browser, never readable; the links below it are never asked.
    // While the frame is still there the failure reaches the caller of the refusal too.
    [Fact]
    public async Task AccessAsync_ALinkThatAnswersNeither_FailsTheCheckAsync()
    {
        FakePage page = Page();
        List<string> calls = [];
        (IFrame outer, FakeBag outerBag) = Child(page, (IFrame)page.Frame.Self, Near);
        (IFrame inner, FakeBag innerBag) = Child(page, outer, "about:srcdoc");
        Reached(outerBag, "outer", reached: true, calls, answers: false);
        Reached(innerBag, "inner", reached: true, calls);

        Exception checkFailed = await Assert.ThrowsAnyAsync<Exception>(async () => await FrameScope.AccessAsync(inner, PageCall.Bound, new LookupClock(), Ct));
        Exception refusalFailed = await Assert.ThrowsAnyAsync<Exception>(async () => await FrameScope.RefusalAsync(inner, "css:#who", Ct));

        Assert.Equal("PlaywrightException", checkFailed.GetType().Name);
        Assert.Equal("PlaywrightException", refusalFailed.GetType().Name);
        Assert.Equal(["outer yes", "outer no", "outer yes", "outer no"], calls, StringComparer.Ordinal);
    }

    // The check has the bound given, on the clock given: the ask of no gets what the ask of yes left of it, and one
    // that does not answer in it ends the check with its timeout at the end of the bound.
    [Fact]
    public async Task AccessAsync_AnAskThatDoesNotAnswer_EndsTheCheckAtItsBoundOnTheClockAsync()
    {
        FakePage page = Page();
        LookupClock clock = new();
        (IFrame frame, FakeBag bag) = Child(page, (IFrame)page.Frame.Self, Near);
        _ = bag.OnCall("Locator", args =>
        {
            bool yes = string.Equals((string)args[0]!, FrameReach.Reached, StringComparison.Ordinal);
            (ILocator locator, FakeBag answer) = FakeBag.Make<ILocator>();
            _ = answer.On("CountAsync", () => yes
                ? AfterAsync(TimeSpan.FromMilliseconds(400), 0, clock)
                : AfterAsync(TimeSpan.FromMinutes(1), 1, clock));
            return locator;
        });

        string outcome = await clock.RunAsync(
            async () =>
            {
                try
                {
                    return (await FrameScope.AccessAsync(frame, TimeSpan.FromSeconds(1), clock, Ct)).ToString();
                }
                catch (TimeoutException)
                {
                    return "timeout";
                }
            },
            Ct);

        Assert.Equal("timeout", outcome);
        Assert.Equal(TimeSpan.FromSeconds(1), clock.Ended);
    }

    // The browser fails the check: a frame that went meanwhile is frame gone, exit 1; a frame still there leaves the
    // failure to the caller.
    [Fact]
    public async Task RefusalAsync_AFailureOfTheBrowser_IsFrameGoneOnlyWhenTheFrameWentAsync()
    {
        FakePage page = Page();
        int reads = 0;
        (IFrame gone, FakeBag goneBag) = Child(page, (IFrame)page.Frame.Self, Near);
        _ = goneBag.Get("IsDetached", () => Interlocked.Increment(ref reads) > 1)
            .On("Locator", () => Failing("frame was detached"));
        (IFrame there, FakeBag thereBag) = Child(page, (IFrame)page.Frame.Self, Near);
        _ = thereBag.On("Locator", () => Failing("the document is being replaced"));

        Answer? went = await FrameScope.RefusalAsync(gone, "press", Ct);
        Exception failed = await Assert.ThrowsAnyAsync<Exception>(async () => await FrameScope.RefusalAsync(there, "press", Ct));

        Assert.NotNull(went);
        Assert.Equal(("frame gone: press", ExitCode.CheckFalse), (went.Line, went.Code));
        Assert.Equal("PlaywrightException", failed.GetType().Name);
    }

    // A locator whose count fails as the browser fails it.
    private static ILocator Failing(string message)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("CountAsync", () => Task.FromException<int>(Failure(message)));
        return locator;
    }

    // The answer given, after the time given of the clock.
    private static async Task<int> AfterAsync(TimeSpan after, int answer, LookupClock clock)
    {
        await Task.Delay(after, clock, Ct);
        return answer;
    }
}
