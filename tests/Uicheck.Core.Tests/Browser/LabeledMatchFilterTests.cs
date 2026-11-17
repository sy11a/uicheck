using System.Reflection;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// Issue #143: the labeled fields a layer gives reach a find only with a label that is not empty and an address that is
// a word of the layer (a letter, then letters, digits, _, -, . and @, at most 128 characters); without a layer, for an
// empty text, or with a layer that keeps the default, there are none. The page is never touched here.
public sealed class LabeledMatchFilterTests
{
    private static readonly IPage _page = UnusedPage.Create();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LabeledAsync_WithoutALayer_IsEmptyAsync()
    {
        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer: null, _page, "Ship Via", Ct);

        Assert.Empty(found);
    }

    [Fact]
    public async Task LabeledAsync_AnEmptyText_IsEmpty_AndTheLayerIsNotAskedAsync()
    {
        LabeledLayer layer = new([new("Ship Via", "CurrentDocument.ShipVia")]);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, string.Empty, Ct);

        Assert.Empty(found);
        Assert.Equal(0, layer.Asked);
    }

    [Fact]
    public async Task LabeledAsync_ALayerThatKeepsTheDefault_IsEmptyAsync()
    {
        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(new DefaultLayer(), _page, "Ship Via", Ct);

        Assert.Empty(found);
    }

    [Fact]
    public async Task LabeledAsync_ALayerThatAnswersNull_IsEmptyAsync()
    {
        LabeledLayer layer = new(matches: null);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, "Ship Via", Ct);

        Assert.Empty(found);
        Assert.Equal(1, layer.Asked);
    }

    // The good ones are kept in the order of the layer; the text is handed on as typed.
    [Fact]
    public async Task LabeledAsync_KeepsTheWordsOfTheLayer_InItsOrderAsync()
    {
        string longest = "A" + new string('b', 127);
        LabeledLayer layer = new(
        [
            new("Ship Via", "CurrentDocument.ShipVia"),
            new("Phone", "Billing-Contact.Phone_2"),
            new("Mail", "View@Action"),
            new("Long", longest),
        ]);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, "Ship Via", Ct);

        Assert.Equal(
            string.Join('|', "CurrentDocument.ShipVia", "Billing-Contact.Phone_2", "View@Action", longest),
            string.Join('|', found.Select(m => m.Address)));
        Assert.Equal("Ship Via", layer.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1View.Field")]
    [InlineData(".View")]
    [InlineData("View Field")]
    [InlineData("View.Field;rm")]
    [InlineData("View\"Field")]
    [InlineData("css:#id")]
    [InlineData("View[1].Field")]
    [InlineData("Ünicode.Field")]
    public async Task LabeledAsync_DropsAnAddressThatIsNotAWordAsync(string address)
    {
        LabeledLayer layer = new([new("Bad", address), new("Good", "View.Field")]);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, "x", Ct);

        LabeledMatch kept = Assert.Single(found);
        Assert.Equal("View.Field", kept.Address);
    }

    [Fact]
    public async Task LabeledAsync_DropsAnAddressLongerThan128Async()
    {
        LabeledLayer layer = new([new("Long", "A" + new string('b', 128)), new("Good", "View.Field")]);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, "x", Ct);

        Assert.Equal("View.Field", Assert.Single(found).Address);
    }

    [Fact]
    public async Task LabeledAsync_DropsANullAddressAndAnEmptyLabelAsync()
    {
        LabeledLayer layer = new(
        [
            new("No address", null!),
            new(string.Empty, "View.Empty"),
            null!,
            new("Good", "View.Field"),
        ]);

        IReadOnlyList<LabeledMatch> found = await SnapshotSearch.LabeledAsync(layer, _page, "x", Ct);

        Assert.Equal("View.Field", Assert.Single(found).Address);
    }

    // The default of the interface: a layer that does not know labels gives none.
    [Fact]
    public async Task ISiteLayer_LabeledAsync_DefaultIsEmptyAsync()
    {
        ISiteLayer layer = new DefaultLayer();

        IReadOnlyList<LabeledMatch> found = await layer.LabeledAsync(_page, "Ship Via", Ct);

        Assert.Empty(found);
    }

    // A layer that keeps every default of ISiteLayer.
    private class DefaultLayer : ISiteLayer
    {
        public string Name => "default";

        public bool ForSite(SiteProfile profile) => true;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
    }

    // A layer that gives the labeled fields it is made with, and counts the asks.
    private sealed class LabeledLayer(IReadOnlyList<LabeledMatch>? matches) : DefaultLayer, ISiteLayer
    {
        public int Asked { get; private set; }

        public string? Text { get; private set; }

        public Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IPage page, string text, CancellationToken cancellationToken)
        {
            Asked++;
            Text = text;
            return Task.FromResult(matches!);
        }
    }

    // A page that fails any use: the filter must not touch the page. DispatchProxy derives the proxy from this class, so
    // it cannot be sealed.
#pragma warning disable CA1852, MA0053
    internal class UnusedPage : DispatchProxy
    {
        public static IPage Create() => Create<IPage, UnusedPage>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException("the page was used: " + targetMethod?.Name);
    }
#pragma warning restore CA1852, MA0053
}
