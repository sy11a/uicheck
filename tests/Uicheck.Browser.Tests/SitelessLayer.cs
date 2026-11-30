using Microsoft.Playwright;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Browser.Tests;

// The acuui layer behind a owner that never gives it a site: the host believes the layer took the
// profile, and the layer itself has none. The asks of the page go to the real layer.
internal sealed class SitelessLayer : ISiteLayer
{
    private readonly AcuuiLayer _inner = new();

    public string Name => _inner.Name;

    // The profile is not handed on: the inner layer stays without a site.
    public bool ForSite(SiteProfile profile) => true;

    public async Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        await _inner.ResolveAsync(page, command, text, cancellationToken);

    // The open of a screen would give the inner layer its site: the core opens the text itself.
    public Uri? OpenUrl(SiteProfile profile, string text) => null;

    public async Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) =>
        await _inner.BuildMarkerAsync(page, cancellationToken);

    public async Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) =>
        await _inner.CacheAsync(page, cancellationToken);
}
