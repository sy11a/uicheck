using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The open without a page (the browser is gone): the target is only told apart by the URL of the layer and of the
// core. A text that names no URL is a usage answer, any other target is browser closed; the open target of the layer,
// which needs the page, is never asked.
public sealed class OpenNoPageTests
{
    private const string Screen = "SCREEN1";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri("http://127.0.0.1:5000/"),
        LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:5000/__login/home"), Selector = "#signed-in" },
    };

    private const string Closed = "browser closed: run the command again";

    private const string NoUrl = "open needs an http or https URL";

    public static TheoryData<string, string, ExitCode> Targets { get; } = new()
    {
        { Screen, Closed, ExitCode.Unavailable },
        { "/some/page", Closed, ExitCode.Unavailable },
        { "http://127.0.0.1:5000/other", Closed, ExitCode.Unavailable },
        { "ftp://127.0.0.1/file", NoUrl, ExitCode.Usage },
        { "//elsewhere.example/page", NoUrl, ExitCode.Usage },
    };

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunOnPage_NoPage_KeepsTheOldAnswerAndNeverAsksTheOpenTargetAsync(string target, string line, ExitCode code)
    {
        CountingLayer layer = new();

        Answer answer = await OpenCommand.RunOnPageAsync(
            page: null, _profile, layer, [target], TestContext.Current.CancellationToken);

        Assert.Equal(new Answer(line, code), answer);
        Assert.Equal(0, layer.OpenTargetCalls);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunOnPage_NoPageAndNoLayer_KeepsTheOldAnswerAsync(string target, string line, ExitCode code)
    {
        Answer answer = await OpenCommand.RunOnPageAsync(
            page: null, _profile, layer: null, [target], TestContext.Current.CancellationToken);

        // The screen name is a relative path of the site without a layer: it waits for the browser as well.
        Assert.Equal(new Answer(line, code), answer);
    }

    // A layer that owns the screen SCREEN1 by its URL and counts the asks of its open target.
    private sealed class CountingLayer : ISiteLayer
    {
        private int _openTargetCalls;

        public int OpenTargetCalls => Volatile.Read(ref _openTargetCalls);

        public string Name => "counting";

        public bool ForSite(SiteProfile profile) => true;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) =>
            text is Screen ? new Uri(profile.BaseUrl, "/screen/" + Screen) : null;

        public Task<LayerOpen?> OpenTargetAsync(IPage page, SiteProfile profile, string text, CancellationToken cancellationToken)
        {
            _ = Interlocked.Increment(ref _openTargetCalls);
            return Task.FromResult<LayerOpen?>(LayerOpen.Refuse(new Answer("refused by the open target", ExitCode.Usage)));
        }

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
    }
}
