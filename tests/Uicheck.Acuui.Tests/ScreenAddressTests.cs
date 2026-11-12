using Xunit;

namespace Uicheck.Acuui.Tests;

public sealed class ScreenAddressTests
{
    [Fact]
    public void Parse_ViewDotField_IsAField()
    {
        LayerAddress? address = ScreenAddress.Parse("Order.Description");

        Assert.Equal(new LayerAddress(View: "Order", Row: null, Field: "Description"), address);
    }

    [Fact]
    public void Parse_ViewRowField_IsACell()
    {
        LayerAddress? address = ScreenAddress.Parse("Details[3].Quantity");

        Assert.Equal(new LayerAddress(View: "Details", Row: 3, Field: "Quantity"), address);
    }

    [Fact]
    public void Parse_BareView_IsAView()
    {
        LayerAddress? address = ScreenAddress.Parse("Details");

        Assert.Equal(new LayerAddress(View: "Details", Row: null, Field: null), address);
    }

    [Theory]
    [InlineData("css:#a")]
    [InlineData("role:button[Save]")]
    [InlineData("a b")]
    [InlineData("A.B.C")]
    [InlineData("Details[0].Q")]
    [InlineData("Details[-1].Q")]
    [InlineData("Details[x].Q")]
    [InlineData("")]
    [InlineData("1abc")]
    [InlineData("Order.Description\n")]
    [InlineData("Details[3]")]
    public void Parse_NotAnAddressOfTheLayer_IsNull(string text)
        => Assert.Null(ScreenAddress.Parse(text));

    [Fact]
    public void Parse_Null_IsNull()
        => Assert.Null(ScreenAddress.Parse(null));

    [Theory]
    [InlineData("SO301000", true)]
    [InlineData("AR3010", true)]
    [InlineData("ABCDE12345", true)]
    [InlineData("so301000", false)]
    [InlineData("SO301", false)]
    [InlineData("SO3010000AB", false)]
    [InlineData("SO301000\n", false)]
    [InlineData("", false)]
    public void IsScreenId_TellsTheRule(string text, bool expected)
        => Assert.Equal(expected, ScreenAddress.IsScreenId(text));

    [Theory]
    [InlineData("http://h:1/screen/SO301000", "SO301000")]
    [InlineData("http://h:1/screen/SO301000?x=1#y", "SO301000")]
    [InlineData("http://h:1/other/SO301000", null)]
    [InlineData("http://h:1/", null)]
    [InlineData("http://h:1/screen/bad", null)]
    [InlineData("http://h:1/screen/SO301000/extra", null)]
    public void ScreenFromUrl_TakesTheIdOfTheScreenPath(string page, string? expected)
    {
        Uri uri = new(page);

        Assert.Equal(expected, ScreenAddress.ScreenFromUrl(uri));
    }

    [Fact]
    public void ScreenFromUrl_Null_IsNull()
        => Assert.Null(ScreenAddress.ScreenFromUrl(url: null));

    [Theory]
    [InlineData("save", true)]
    [InlineData("ed-Order_1", true)]
    [InlineData("x\" onload=\"", false)]
    [InlineData("a b", false)]
    [InlineData("#a, body", false)]
    [InlineData("1a", false)]
    [InlineData("a\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeId_TellsTheRule(string? text, bool expected)
        => Assert.Equal(expected, ScreenAddress.IsSafeId(text));

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void SafeNames_AreBoundedTo128Characters(int length, bool expected)
    {
        string text = new('a', length);

        Assert.Equal(expected, ScreenAddress.IsSafeId(text));
        Assert.Equal(expected, MapFormat.IsSafeName(text));
    }
}
