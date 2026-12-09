using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// A layer that implements the page reads only, asked in a named frame of the tab: the defaults of the frame reads run
// the page read on the page of the frame. The frame tells its page and nothing else, and the page is never touched.
public sealed class LayerFrameDefaultTests
{
    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri("http://127.0.0.1:5000/"),
        LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:5000/__login/home"), Selector = "#signed-in" },
        Build = new SiteBuild
        {
            Page = "js:window.__BUILD__",
            Server = new Uri("http://127.0.0.1:5000/__build"),
            ServerJson = "build",
        },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (IFrame Frame, IPage Page) NamedFrame()
    {
        IPage page = LabeledMatchFilterTests.UnusedPage.Create();
        (IFrame main, _) = FakeBag.Make<IFrame>();
        (IFrame frame, FakeBag bag) = FakeBag.Make<IFrame>();
        _ = bag.Set("Page", page).Set("ParentFrame", main).Set("Name", "main");
        return (frame, page);
    }

    [Fact]
    public async Task FrameReads_OfABareLayer_RunThePageReadsAsync()
    {
        PageOnlyLayer bare = new();
        ISiteLayer layer = bare;
        (IFrame frame, IPage page) = NamedFrame();

        AddressResolution? resolved = await layer.ResolveAsync(frame, "get", "View.Field", Ct);
        string? build = await layer.BuildMarkerAsync(frame, Ct);
        Answer? cache = await layer.CacheAsync(frame, Ct);
        Answer? ready = await layer.ReadyAsync(frame, Ct);
        IReadOnlyList<HiddenMatch> hidden = await layer.HiddenAsync(frame, "text", Ct);
        IReadOnlyList<LabeledMatch> labeled = await layer.LabeledAsync(frame, "text", Ct);

        Assert.Same(PageOnlyLayer.Resolution, resolved);
        Assert.Equal("page build", build);
        Assert.Equal(PageOnlyLayer.Verdict, cache);
        Assert.Null(ready);
        Assert.Empty(hidden);
        Assert.Empty(labeled);
        Assert.Equal("resolve|build|cache", string.Join('|', bare.Reads));
        Assert.All(bare.Pages, given => Assert.Same(page, given));
    }

    // The page reads a layer does implement are the ones the optional frame reads run, too.
    [Fact]
    public async Task FrameReads_OfALayerWithTheOptionalPageReads_RunThemAsync()
    {
        OptionalReadsLayer optional = new();
        ISiteLayer layer = optional;
        (IFrame frame, IPage page) = NamedFrame();

        Answer? ready = await layer.ReadyAsync(frame, Ct);
        IReadOnlyList<HiddenMatch> hidden = await layer.HiddenAsync(frame, "text", Ct);
        IReadOnlyList<LabeledMatch> labeled = await SnapshotSearch.LabeledAsync(layer, frame, "text", Ct);

        Assert.Equal(new Answer("page not ready", ExitCode.Timeout), ready);
        Assert.Equal(new HiddenMatch("Hidden", Tab: null, Act: null), Assert.Single(hidden));
        Assert.Equal(new LabeledMatch("Label", "View.Field"), Assert.Single(labeled));
        Assert.Equal("ready|hidden|labeled", string.Join('|', optional.Reads));
        Assert.All(optional.Pages, given => Assert.Same(page, given));
    }

    [Fact]
    public async Task CacheCommand_InANamedFrame_GivesTheAnswerOfABareLayerAsync()
    {
        PageOnlyLayer layer = new();
        (IFrame frame, IPage page) = NamedFrame();

        Answer answer = await CacheCommand.RunOnPageAsync(frame, "lab", _profile, layer, Ct);

        Assert.Equal(PageOnlyLayer.Verdict, answer);
        Assert.Same(page, Assert.Single(layer.Pages));
    }

    // The members a layer has to implement, each page read kept by its name, with the page it was given.
    private class PageOnlyLayer : ISiteLayer
    {
        public static readonly AddressResolution Resolution = new() { Direct = new("page answer", ExitCode.Ok) };

        public static readonly Answer Verdict = new("page verdict", ExitCode.CheckFalse);

        public List<string> Reads { get; } = [];

        public List<object> Pages { get; } = [];

        public string Name => "page-only";

        public bool ForSite(SiteProfile profile) => true;

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken)
        {
            Reads.Add("resolve");
            Pages.Add(page);
            return Task.FromResult<AddressResolution?>(Resolution);
        }

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken)
        {
            Reads.Add("build");
            Pages.Add(page);
            return Task.FromResult<string?>("page build");
        }

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken)
        {
            Reads.Add("cache");
            Pages.Add(page);
            return Task.FromResult<Answer?>(Verdict);
        }
    }

    private sealed class OptionalReadsLayer : PageOnlyLayer, ISiteLayer
    {
        public Task<Answer?> ReadyAsync(IPage page, CancellationToken cancellationToken)
        {
            Reads.Add("ready");
            Pages.Add(page);
            return Task.FromResult<Answer?>(new Answer("page not ready", ExitCode.Timeout));
        }

        public Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IPage page, string text, CancellationToken cancellationToken)
        {
            Reads.Add("hidden");
            Pages.Add(page);
            return Task.FromResult<IReadOnlyList<HiddenMatch>>([new("Hidden", Tab: null, Act: null)]);
        }

        public Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IPage page, string text, CancellationToken cancellationToken)
        {
            Reads.Add("labeled");
            Pages.Add(page);
            return Task.FromResult<IReadOnlyList<LabeledMatch>>([new("Label", "View.Field")]);
        }
    }
}
