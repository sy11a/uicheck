using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The check of a frame by the browser on top of the rule of the URLs, without a browser: the main frame is never asked;
// a frame the URLs refuse, or that went, is answered by them, and no frame is asked; any other frame is asked link by
// link from the main frame down, each on the frame element of the link, and the first link not reached makes the frame
// cross-origin without asking the links below it. A failure of the browser while the frame went is frame gone; while it
// is still there, the failure is the caller's. Whether a frame may reach a document is the browser's to tell: here each
// frame element answers what the test gives it.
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

    // A frame held by the frame given, at the URL given; it has no frame element until a test gives one, so a check that
    // asks for it fails the test.
    private static (IFrame Frame, FakeBag Bag) Child(FakePage page, IFrame parent, string url)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", parent).Set("Url", url).Set("IsDetached", value: false);
        return (frame, bag);
    }

    // The frame element of a frame answers whether its holder reaches its document; its name goes to the list of the
    // calls when it is asked, and to the list of the let-go when it is let go.
    private static void Reached(FakeBag frame, string name, bool reached, List<string> calls)
    {
        (IElementHandle element, FakeBag bag) = FakeBag.Make<IElementHandle>();
        _ = bag.On("EvaluateAsync", () =>
        {
            calls.Add("ask " + name);
            return Task.FromResult(reached);
        }).On("DisposeAsync", () =>
        {
            calls.Add("let go " + name);
            return ValueTask.CompletedTask;
        });
        _ = frame.On("FrameElementAsync", () => Task.FromResult(element));
    }

    private static Exception Failure(string message)
    {
        Type failure = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(failure, message)!;
    }

    // The main frame is read without a call: its fake has no frame element, so a call would fail the test.
    [Fact]
    public async Task RefusalAsync_TheMainFrame_AsksNothingAsync()
    {
        FakePage page = Page();

        Assert.Null(await FrameScope.RefusalAsync((IFrame)page.Frame.Self, "css:#who", Ct));
        Assert.Equal(FrameAccess.Readable, await FrameScope.AccessAsync((IFrame)page.Frame.Self, PageCall.Bound, Ct));
    }

    // The URLs decide first: an empty document with a fragment stays unreadable, a frame of another origin stays
    // cross-origin, a frame that went is frame gone, and no frame element is asked.
    [Theory]
    [InlineData("about:blank#x", false, "frame unreadable: css:#who", ExitCode.Unavailable)]
    [InlineData("http://localhost:5000/__frames/doc/far", false, "frame cross-origin: css:#who", ExitCode.Unavailable)]
    [InlineData(Near, true, "frame gone: css:#who", ExitCode.CheckFalse)]
    public async Task RefusalAsync_AFrameTheUrlsRefuse_AsksNoFrameElementAsync(string location, bool detached, string line, ExitCode code)
    {
        FakePage page = Page();
        (IFrame frame, FakeBag bag) = Child(page, (IFrame)page.Frame.Self, location);
        _ = bag.Set("IsDetached", detached);

        Answer? refused = await FrameScope.RefusalAsync(frame, "css:#who", Ct);

        Assert.NotNull(refused);
        Assert.Equal((line, code), (refused.Line, refused.Code));
    }

    // Each link is asked from the main frame down, each element let go; the first link not reached makes the frame
    // cross-origin, and the links below it are never asked.
    [Theory]
    [InlineData(true, true, null, "ask outer|let go outer|ask inner|let go inner")]
    [InlineData(true, false, "frame cross-origin: css:#who", "ask outer|let go outer|ask inner|let go inner")]
    [InlineData(false, true, "frame cross-origin: css:#who", "ask outer|let go outer")]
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

    // The browser fails the check: a frame that went meanwhile is frame gone, exit 1; a frame still there leaves the
    // failure to the caller.
    [Fact]
    public async Task RefusalAsync_AFailureOfTheBrowser_IsFrameGoneOnlyWhenTheFrameWentAsync()
    {
        FakePage page = Page();
        int reads = 0;
        (IFrame gone, FakeBag goneBag) = Child(page, (IFrame)page.Frame.Self, Near);
        _ = goneBag.Get("IsDetached", () => Interlocked.Increment(ref reads) > 1)
            .On("FrameElementAsync", () => Task.FromException<IElementHandle>(Failure("frame was detached")));
        (IFrame there, FakeBag thereBag) = Child(page, (IFrame)page.Frame.Self, Near);
        _ = thereBag.On("FrameElementAsync", () => Task.FromException<IElementHandle>(Failure("the document is being replaced")));

        Answer? went = await FrameScope.RefusalAsync(gone, "press", Ct);
        Exception failed = await Assert.ThrowsAnyAsync<Exception>(async () => await FrameScope.RefusalAsync(there, "press", Ct));

        Assert.NotNull(went);
        Assert.Equal(("frame gone: press", ExitCode.CheckFalse), (went.Line, went.Code));
        Assert.Equal("PlaywrightException", failed.GetType().Name);
    }
}
