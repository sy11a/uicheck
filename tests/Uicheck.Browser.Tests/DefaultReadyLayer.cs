using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Browser.Tests;

// A layer that knows nothing and keeps every default of ISiteLayer, ReadyAsync among them (#134).
internal sealed class DefaultReadyLayer : ISiteLayer
{
    public string Name => "default-ready";

    public bool ForSite(SiteProfile profile) => true;

    public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        Task.FromResult<AddressResolution?>(null);

    public Uri? OpenUrl(SiteProfile profile, string text) => null;

    public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
}
