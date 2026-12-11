using Microsoft.Playwright;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;

namespace Uicheck.Browser.Tests;

// The acuui layer for everything but the open: the layer owns two targets of the frames lab and names the frame of the open
// itself. "shell:<ID>" opens the frames shell of the screen with the frame "main" (the frame element iframe#main); "frame:<name>"
// opens the same shell with a frame name the page does not have. Any other text is not a target of the layer. It counts the
// waits for the readiness of a frame.
internal sealed class ShellFrameLayer : ISiteLayer
{
    public const string ShellPrefix = "shell:";
    public const string FramePrefix = "frame:";
    public const string Note = "shell test note";

    private readonly AcuuiLayer _inner = new(new NoUser(), TimeProvider.System);
    private int _frameReady;

    // The waits for the readiness of a frame the core asked for.
    public int FrameReadyCalls => Volatile.Read(ref _frameReady);

    public string Name => "shell-frame";

    public bool ForSite(SiteProfile profile) => _inner.ForSite(profile);

    public async Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        await _inner.ResolveAsync(page, command, text, cancellationToken);

    public async Task<AddressResolution?> ResolveAsync(IFrame frame, string command, string text, CancellationToken cancellationToken) =>
        await _inner.ResolveAsync(frame, command, text, cancellationToken);

    public Uri? OpenUrl(SiteProfile profile, string text) => null;

    public Task<LayerOpen?> OpenTargetAsync(IPage page, SiteProfile profile, string text, CancellationToken cancellationToken)
    {
        LayerOpen? open = null;
        if (text.StartsWith(ShellPrefix, StringComparison.Ordinal))
        {
            open = LayerOpen.To(Shell(profile, text[ShellPrefix.Length..]), Note, tag: null, frame: "main");
        }
        else if (text.StartsWith(FramePrefix, StringComparison.Ordinal))
        {
            open = LayerOpen.To(Shell(profile, "SO301000"), Note, tag: null, frame: text[FramePrefix.Length..]);
        }

        return Task.FromResult(open);
    }

    public async Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) =>
        await _inner.BuildMarkerAsync(page, cancellationToken);

    public async Task<string?> BuildMarkerAsync(IFrame frame, CancellationToken cancellationToken) =>
        await _inner.BuildMarkerAsync(frame, cancellationToken);

    public async Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) =>
        await _inner.CacheAsync(page, cancellationToken);

    public async Task<Answer?> CacheAsync(IFrame frame, CancellationToken cancellationToken) =>
        await _inner.CacheAsync(frame, cancellationToken);

    public async Task<Answer?> ReadyAsync(IPage page, CancellationToken cancellationToken) =>
        await _inner.ReadyAsync(page, cancellationToken);

    public async Task<Answer?> ReadyAsync(IFrame frame, CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _frameReady);
        return await _inner.ReadyAsync(frame, cancellationToken);
    }

    public async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IPage page, string text, CancellationToken cancellationToken) =>
        await _inner.HiddenAsync(page, text, cancellationToken);

    public async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IFrame frame, string text, CancellationToken cancellationToken) =>
        await _inner.HiddenAsync(frame, text, cancellationToken);

    public async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IPage page, string text, CancellationToken cancellationToken) =>
        await _inner.LabeledAsync(page, text, cancellationToken);

    public async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IFrame frame, string text, CancellationToken cancellationToken) =>
        await _inner.LabeledAsync(frame, text, cancellationToken);

    public string? AnswerRefusal(string addr) => _inner.AnswerRefusal(addr);

    public string? FrameSelector(string name) => _inner.FrameSelector(name);

    private static Uri Shell(SiteProfile profile, string screen) => new(profile.BaseUrl, FixtureServer.FramesShellPath + screen);

    private sealed class NoUser : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) => null;
    }
}
