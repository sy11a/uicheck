using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Browser.Tests;

// A layer whose open target is the given function of the profile and the text, counted per ask; it owns no URL by OpenUrl, its cache
// answer is a fixed verdict line, and it keeps every other default of ISiteLayer.
internal sealed class OpenTargetLayer(Func<SiteProfile, string, LayerOpen?> target) : ISiteLayer
{
    public const string CacheLine = "layer cache verdict";

    private int _calls;

    public int OpenTargetCalls => Volatile.Read(ref _calls);

    public string Name => "open-target";

    public bool ForSite(SiteProfile profile) => true;

    public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        Task.FromResult<AddressResolution?>(null);

    public Uri? OpenUrl(SiteProfile profile, string text) => null;

    public Task<LayerOpen?> OpenTargetAsync(IPage page, SiteProfile profile, string text, CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _calls);
        return Task.FromResult(target(profile, text));
    }

    public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) =>
        Task.FromResult<Answer?>(new Answer(CacheLine, ExitCode.Ok));
}
