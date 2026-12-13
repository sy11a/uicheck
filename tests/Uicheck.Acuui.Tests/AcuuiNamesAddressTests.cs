using Uicheck.Core;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The probe of the layer: a pure check of the words of a text against the grammar of its addresses. It never touches a page, so
// the tests give it nothing but text.
public sealed class AcuuiNamesAddressTests
{
    private static readonly AcuuiLayer _layer = new();

    [Theory]
    [InlineData("Order.Status")]
    [InlineData("Details[3].Quantity")]
    [InlineData("Details")]
    [InlineData("Order")]
    [InlineData("Widget['Recent Bills']")]
    [InlineData("Widget[\"Recent Bills\"][\"AP000123\"].\"Due Date\"")]
    public void NamesAddress_ATextOfTheGrammarOfTheScreenAddresses_IsTrue(string text) =>
        Assert.True(_layer.NamesAddress(text));

    [Theory]
    [InlineData("Shell menu")]
    [InlineData("Doc bump")]
    [InlineData("Northwind Components")]
    [InlineData("css:#hdr")]
    [InlineData("ref:e3")]
    [InlineData("")]
    [InlineData("Order.")]
    [InlineData(".Status")]
    [InlineData("Details[x].Quantity")]
    public void NamesAddress_AnyOtherText_IsFalse(string text) =>
        Assert.False(_layer.NamesAddress(text));

    [Fact]
    public void NamesAddress_ThroughTheContract_AnswersTheSameAsTheLayer()
    {
        ISiteLayer layer = _layer;

        Assert.True(layer.NamesAddress("Order.Status"));
        Assert.False(layer.NamesAddress("Shell menu"));
    }

    [Fact]
    public void NamesAddress_ANullText_IsRefusedAsAnArgumentError() =>
        _ = Assert.Throws<ArgumentNullException>(() => _layer.NamesAddress(null!));
}
