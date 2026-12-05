using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The origin of a frame, read from the URLs of the frame and of every frame that holds it, up to the main frame: a frame
// is on the origin of the page only when it and each of them are. An empty URL, exactly about:blank and exactly
// about:srcdoc take the verdict of the frame that holds them; either followed by a fragment or a query is refused as
// unreadable (the driver gets no script context for such a document), unless a frame on another origin holds it, which
// makes it cross-origin; a blob is judged by the origin after blob: (an opaque one is refused); any other URL must parse
// and have the scheme, the host and the port of the main frame. Nothing else passes: a URL that does not parse,
// about:blank in another case, a data URL.
public sealed class FrameScopeOriginTests
{
    private const string Main = "http://127.0.0.1:5000/__frames";

    private const string Other = "http://localhost:5000/__frames/doc/far";

    private static readonly FakePage _page = MakePage();

    private static FakePage MakePage()
    {
        FakePage page = FakePage.Make(Main);
        _ = page.Frame.Set("Url", Main);
        return page;
    }

    private static IFrame Top => (IFrame)_page.Frame.Self;

    // A frame of the page, held by the frame given, at the URL given.
    private static IFrame Child(IFrame parent, string url, bool detached = false)
    {
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", _page.Page).Set("ParentFrame", parent).Set("Url", url).Set("IsDetached", detached);
        return frame;
    }

    [Fact]
    public void SameOriginByUrl_TheMainFrame_Is() => Assert.True(FrameScope.SameOriginByUrl(Top));

    // A frame held by the main frame: its own URL decides.
    [Theory]
    [InlineData("http://127.0.0.1:5000/__frames/doc/x", true)]
    [InlineData("http://127.0.0.1:5000/", true)]
    [InlineData("http://127.0.0.1:5000/__frames/doc/x?q=1#f", true)]
    [InlineData("http://localhost:5000/__frames/doc/x", false)]
    [InlineData("https://127.0.0.1:5000/__frames/doc/x", false)]
    [InlineData("http://127.0.0.1:5001/__frames/doc/x", false)]
    [InlineData("", true)]
    [InlineData("about:blank", true)]
    [InlineData("about:blank#x", false)]
    [InlineData("about:blank?q", false)]
    [InlineData("about:srcdoc", true)]
    [InlineData("about:srcdoc#x", false)]
    [InlineData("about:srcdoc?q", false)]
    [InlineData("ABOUT:BLANK", false)]
    [InlineData("About:srcdoc", false)]
    [InlineData("about:blankx", false)]
    [InlineData("about:srcdocs", false)]
    [InlineData("about:blank/x", false)]
    [InlineData("about:config", false)]
    [InlineData("blob:http://127.0.0.1:5000/0f9a-11", true)]
    [InlineData("blob:http://localhost:5000/0f9a-11", false)]
    [InlineData("blob:https://127.0.0.1:5000/0f9a-11", false)]
    [InlineData("blob:null/0f9a-11", false)]
    [InlineData("blob:file:///tmp/x", false)]
    [InlineData("blob:data:text/html,x", false)]
    [InlineData("blob:", false)]
    [InlineData("data:text/html,<p>x</p>", false)]
    [InlineData("javascript:void(0)", false)]
    [InlineData("not a url", false)]
    [InlineData("http://[bad", false)]
    [InlineData("chrome-error://chromewebdata/", false)]
    public void SameOriginByUrl_AFrameOfTheMainFrame_IsDecidedByItsUrl(string location, bool same) =>
        Assert.Equal(same, FrameScope.SameOriginByUrl(Child(Top, location)));

    // A frame that takes the origin of the frame that holds it takes its verdict, however deep: on the origin under a frame
    // of the origin, refused under a frame of another origin.
    [Theory]
    [InlineData("")]
    [InlineData("about:blank")]
    [InlineData("about:srcdoc")]
    public void SameOriginByUrl_AnInheritingFrame_TakesTheVerdictOfItsParent(string location)
    {
        IFrame near = Child(Top, "http://127.0.0.1:5000/__frames/doc/near");
        IFrame far = Child(Top, Other);
        IFrame blankUnderFar = Child(far, "about:blank");

        Assert.True(FrameScope.SameOriginByUrl(Child(near, location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(far, location)));
        Assert.True(FrameScope.SameOriginByUrl(Child(Child(near, "about:blank"), location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(blankUnderFar, location)));
    }

    // about:blank and about:srcdoc followed by a fragment or a query take no verdict of their parent: refused under the
    // main frame, under a frame of the origin and under an empty document of the origin.
    [Theory]
    [InlineData("about:blank#x")]
    [InlineData("about:blank?q")]
    [InlineData("about:blank#")]
    [InlineData("about:srcdoc#x")]
    [InlineData("about:srcdoc?q")]
    public void SameOriginByUrl_AnEmptyDocumentWithAFragmentOrAQuery_IsRefused(string location)
    {
        IFrame near = Child(Top, "http://127.0.0.1:5000/__frames/doc/near");

        Assert.False(FrameScope.SameOriginByUrl(Child(Top, location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(near, location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(Child(near, "about:blank"), location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(Child(Top, location), "about:blank")));
    }

    // A frame on the origin of the page held by a frame of another origin is refused: every frame up to the main frame
    // must be on the origin, not the frame alone.
    [Theory]
    [InlineData("http://127.0.0.1:5000/__frames/doc/theirs")]
    [InlineData("blob:http://127.0.0.1:5000/0f9a-11")]
    public void SameOriginByUrl_AFrameOfTheOriginUnderAFrameOfAnother_IsRefused(string location)
    {
        IFrame far = Child(Top, Other);

        Assert.False(FrameScope.SameOriginByUrl(Child(far, location)));
        Assert.False(FrameScope.SameOriginByUrl(Child(Child(far, "about:srcdoc"), location)));
        Assert.True(FrameScope.SameOriginByUrl(Child(Child(Top, "about:srcdoc"), location)));
    }

    // A main frame whose URL does not parse (here a URL with spaces) leaves no frame below it on its origin, but a frame
    // that takes the origin of the main frame.
    [Fact]
    public void SameOriginByUrl_UnderAMainFrameWhoseUrlDoesNotParse_OnlyTheInheritingFramesAre()
    {
        FakePage page = FakePage.Make("not a url");
        _ = page.Frame.Set("Url", "not a url");
        IFrame top = (IFrame)page.Frame.Self;
        (IFrame child, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page.Page).Set("ParentFrame", top).Set("Url", "http://127.0.0.1:5000/x").Set("IsDetached", value: false);
        (IFrame blank, FakeBag blankBag) = FakeBag.Make<IFrame>();
        _ = blankBag.Set("Page", page.Page).Set("ParentFrame", top).Set("Url", "about:blank").Set("IsDetached", value: false);

        Assert.False(FrameScope.SameOriginByUrl(child));
        Assert.True(FrameScope.SameOriginByUrl(blank));
    }

    // What the tool may do with a frame: the main frame and a frame on the origin may be read.
    [Fact]
    public void UrlAccess_TheMainFrameAndAFrameOfTheOrigin_AreReadable()
    {
        Assert.Equal(FrameAccess.Readable, FrameScope.UrlAccess(Top));
        Assert.Equal(FrameAccess.Readable, FrameScope.UrlAccess(Child(Top, "http://127.0.0.1:5000/__frames/doc/x")));
        Assert.Equal(FrameAccess.Readable, FrameScope.UrlAccess(Child(Child(Top, "http://127.0.0.1:5000/__frames/doc/near"), "about:blank")));
        Assert.Equal(FrameAccess.CrossOrigin, FrameScope.UrlAccess(Child(Top, Other)));
    }

    // about:blank and about:srcdoc followed by a fragment or a query cannot be read wherever a frame of the origin holds
    // them: under the main frame, under a frame of the origin, under an empty document of the origin; and an empty
    // document such a frame holds cannot be read either.
    [Theory]
    [InlineData("about:blank#x")]
    [InlineData("about:blank?q")]
    [InlineData("about:srcdoc#x")]
    public void UrlAccess_AnEmptyDocumentWithAFragmentOrAQuery_IsUnreadable(string location)
    {
        IFrame near = Child(Top, "http://127.0.0.1:5000/__frames/doc/near");

        Assert.Equal(FrameAccess.Unreadable, FrameScope.UrlAccess(Child(Top, location)));
        Assert.Equal(FrameAccess.Unreadable, FrameScope.UrlAccess(Child(near, location)));
        Assert.Equal(FrameAccess.Unreadable, FrameScope.UrlAccess(Child(Child(near, "about:blank"), location)));
        Assert.Equal(FrameAccess.Unreadable, FrameScope.UrlAccess(Child(Child(Top, location), "about:blank")));
    }

    // A frame on another origin anywhere up to the main frame makes the frame cross-origin, whatever else the walk meets:
    // such a frame under a far frame, and a far frame under such a frame.
    [Theory]
    [InlineData("about:blank#x")]
    [InlineData("about:blank?q")]
    [InlineData("about:srcdoc#x")]
    public void UrlAccess_AnEmptyDocumentWithAFragmentAndAFrameOfAnotherOrigin_IsCrossOrigin(string location)
    {
        IFrame far = Child(Top, Other);

        Assert.Equal(FrameAccess.CrossOrigin, FrameScope.UrlAccess(Child(far, location)));
        Assert.Equal(FrameAccess.CrossOrigin, FrameScope.UrlAccess(Child(Child(Top, location), Other)));
    }

    // Only about:blank and about:srcdoc exactly, then # or ?, are unreadable: another case, or more letters, is a URL of
    // no origin of the page.
    [Theory]
    [InlineData("ABOUT:BLANK#x")]
    [InlineData("about:blankx")]
    public void UrlAccess_AnAboutUrlThatIsNoneOfThose_IsCrossOrigin(string location) =>
        Assert.Equal(FrameAccess.CrossOrigin, FrameScope.UrlAccess(Child(Top, location)));

    // The refusal of an address: a frame that went answers frame gone (exit 1) before its origin is read; a frame whose
    // origin, or the origin of a frame that holds it, is another answers frame cross-origin (exit 3); a frame whose
    // document the tool cannot read answers frame unreadable (exit 3); the main frame and a frame on the origin answer
    // nothing.
    [Fact]
    public void UrlRefusal_AnswersByTheFrameAndEveryFrameThatHoldsIt()
    {
        IFrame far = Child(Top, Other);

        Assert.Null(FrameScope.UrlRefusal(Top, "css:#who"));
        Assert.Null(FrameScope.UrlRefusal(Child(Top, "about:blank"), "css:#who"));
        Assert.Equal(("frame unreadable: css:#who", ExitCode.Unavailable), Line(FrameScope.UrlRefusal(Child(Top, "about:blank#x"), "css:#who")));
        Assert.Equal(("frame cross-origin: css:#who", ExitCode.Unavailable), Line(FrameScope.UrlRefusal(Child(far, "about:blank#x"), "css:#who")));
        Assert.Equal(("frame gone: css:#who", ExitCode.CheckFalse), Line(FrameScope.UrlRefusal(Child(far, "about:blank", detached: true), "css:#who")));
        Assert.Equal(("frame cross-origin: css:#who", ExitCode.Unavailable), Line(FrameScope.UrlRefusal(Child(far, "about:srcdoc"), "css:#who")));
        Assert.Equal(("frame cross-origin: press", ExitCode.Unavailable), Line(FrameScope.UrlRefusal(Child(Top, "blob:null/1"), "press")));
    }

    private static (string Line, ExitCode Code) Line(Answer? answer)
    {
        Assert.NotNull(answer);
        return (answer.Line, answer.Code);
    }
}
