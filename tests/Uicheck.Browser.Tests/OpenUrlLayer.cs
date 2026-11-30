using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Browser.Tests;

// A layer that owns the screen NAMED1 by its URL and note alone: the open target keeps the default of ISiteLayer.
internal sealed class OpenUrlLayer : ISiteLayer
{
    public const string Screen = "NAMED1";

    public const string Path = "/__controls";

    public const string Note = "named note";

    public string Name => "open-url";

    public bool ForSite(SiteProfile profile) => true;

    public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        Task.FromResult<AddressResolution?>(null);

    public Uri? OpenUrl(SiteProfile profile, string text) => text is Screen ? new Uri(profile.BaseUrl, Path) : null;

    public string? OpenNote(SiteProfile profile, string text) => text is Screen ? Note : null;

    public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
}
