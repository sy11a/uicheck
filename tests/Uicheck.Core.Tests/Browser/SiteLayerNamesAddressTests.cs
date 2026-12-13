using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The probe of a site layer that names no addresses of its own: the default answers false for any text, so the resolver
// never refuses a text of a layer that has none.
public sealed class SiteLayerNamesAddressTests
{
    [Theory]
    [InlineData("Order.Status")]
    [InlineData("Details[3].Quantity")]
    [InlineData("Shell menu")]
    [InlineData("")]
    public void NamesAddress_OfALayerThatKeepsTheDefault_IsFalse(string text)
    {
        ISiteLayer layer = new BareLayer();

        Assert.False(layer.NamesAddress(text));
    }

    private sealed class BareLayer : ISiteLayer
    {
        public string Name => "bare";

        public bool ForSite(SiteProfile profile) => true;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
    }
}
