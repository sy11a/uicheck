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
    [InlineData("Order.Description@message", null)]
    [InlineData("Details[3].Quantity@message", 3)]
    public void Parse_AFieldWithMessage_AsksForTheMessage(string text, int? row)
    {
        LayerAddress? address = ScreenAddress.Parse(text);

        Assert.True(address is { Message: true }, text);
        Assert.Equal(row, address.Row);
        Assert.DoesNotContain('@', address.Field!);
    }

    [Theory]
    [InlineData("Details@message")]
    [InlineData("Details[3]@message")]
    [InlineData("Order.Description@value")]
    [InlineData("Order.Description@message\n")]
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

    // The shapes a real site serves a screen in: below a virtual directory, the screen
    // file itself (with or without a (W(n)) segment), and the shell with a ScreenId query.
    [Theory]
    [InlineData("http://h:1/AcuDemo/screen/SO301000", "SO301000")]
    [InlineData("http://h:1/Scripts/Screens/SO301000.html", "SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html", "SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html?x=1#y", "SO301000")]
    [InlineData("http://h:1/AcuDemo/(W(1))/Scripts/Screens/SO301000.html", "SO301000")]
    [InlineData("http://h:1/AcuDemo/(W(42))/Scripts/Screens/AR301000.html", "AR301000")]
    [InlineData("http://h:1/AcuDemo/scripts/screens/SO301000.HTML", "SO301000")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000", "SO301000")]
    [InlineData("http://h:1/Main?ScreenId=SO301000", "SO301000")]
    [InlineData("http://h:1/AcuDemo/Main?a=1&screenid=SO301000&b=2", "SO301000")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000&ScreenId=SO301000", "SO301000")]
    public void ScreenFromUrl_TheShapesOfASite_TakeTheId(string page, string expected)
        => Assert.Equal(expected, ScreenAddress.ScreenFromUrl(new Uri(page)));

    // An id that is not a screen id is refused in every shape: the URL comes from the page.
    [Theory]
    [InlineData("http://h:1/AcuDemo/screen/so301000")]
    [InlineData("http://h:1/AcuDemo/screen/SO301000%22")]
    [InlineData("http://h:1/AcuDemo/screen/SO301000%0A")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/so301000.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000%22%3E.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO3010000AB.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/.html")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=so301000")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000%22")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000%0A")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000\"")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000&ScreenId=AR301000")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000&screenid=bad")]
    public void ScreenFromUrl_AnUnsafeId_IsNull(string page)
        => Assert.Null(ScreenAddress.ScreenFromUrl(new Uri(page)));

    // Other paths of a site name no screen.
    [Theory]
    [InlineData("http://h:1/AcuDemo/")]
    [InlineData("http://h:1/AcuDemo/Main")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId")]
    [InlineData("http://h:1/AcuDemo/Main?Screen=SO301000")]
    [InlineData("http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.js")]
    [InlineData("http://h:1/Scripts/Screens/SO301000.1a2b3c4d.bundle.js")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html/extra")]
    [InlineData("http://h:1/AcuDemo/Scripts/Other/SO301000.html")]
    [InlineData("http://h:1/AcuDemo/Screens/SO301000.html")]
    [InlineData("http://h:1/SO301000.html")]
    [InlineData("http://h:1/AcuDemo/screens/SO301000")]
    public void ScreenFromUrl_OtherPaths_AreNull(string page)
        => Assert.Null(ScreenAddress.ScreenFromUrl(new Uri(page)));

    // The wrappers of a screen live below the root of the application of the site.
    [Theory]
    [InlineData("http://h:1/", "http://h:1/ui/wrappers/SO301000")]
    [InlineData("http://h:1", "http://h:1/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/?x=1#y", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/a/b/", "http://h:1/a/b/ui/wrappers/SO301000")]
    [InlineData("https://h:8443/AcuDemo/", "https://h:8443/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/Main", "http://h:1/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Main", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/main", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=AR301000", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/screen/SO301000", "http://h:1/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/screen/AR301000", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("http://h:1/Scripts/Screens/AR301000.html", "http://h:1/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/AR301000.html", "http://h:1/AcuDemo/ui/wrappers/SO301000")]
    public void WrapperUrl_KeepsTheRootOfTheSite(string site, string expected)
        => Assert.Equal(new Uri(expected), ScreenAddress.WrapperUrl(new Uri(site), "SO301000"));

    // A tail that only looks like a screen is a directory of the site: it stays.
    [Theory]
    [InlineData("http://h:1/AcuDemo/screen/bad", "http://h:1/AcuDemo/screen/bad/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/", "http://h:1/AcuDemo/Scripts/Screens/ui/wrappers/SO301000")]
    [InlineData("http://h:1/AcuDemo/Mainly", "http://h:1/AcuDemo/Mainly/ui/wrappers/SO301000")]
    public void WrapperUrl_ANonScreenTail_StaysInTheRoot(string site, string expected)
        => Assert.Equal(new Uri(expected), ScreenAddress.WrapperUrl(new Uri(site), "SO301000"));

    [Theory]
    [InlineData("so301000")]
    [InlineData("SO301000/../x")]
    [InlineData("")]
    public void WrapperUrl_NotAScreenId_Throws(string screen)
        => Assert.Throws<ArgumentException>(() => ScreenAddress.WrapperUrl(new Uri("http://h:1/AcuDemo/"), screen));

    [Fact]
    public void WrapperUrl_Null_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.WrapperUrl(site: null!, "SO301000"));
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.WrapperUrl(new Uri("http://h:1/"), screen: null!));
    }

    // The screen itself lives below the root of the site, where the wrappers are.
    [Theory]
    [InlineData("http://h:1/", "", "http://h:1/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/AcuDemo/", "", "http://h:1/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/AcuDemo", "OrderType=SO", "http://h:1/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO")]
    [InlineData("http://h:1/AcuDemo/Main", "", "http://h:1/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/AR301000.html", "", "http://h:1/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/screen/AR301000", "", "http://h:1/Scripts/Screens/SO301000.html")]
    public void ScreenUrl_KeepsTheRootOfTheSite(string site, string query, string expected)
        => Assert.Equal(expected, ScreenAddress.ScreenUrl(new Uri(site), "SO301000", query)?.AbsoluteUri);

    [Fact]
    public void ScreenUrl_NotAScreenId_Throws()
        => Assert.Throws<ArgumentException>(() => ScreenAddress.ScreenUrl(new Uri("http://h:1/"), "../x", string.Empty));

    [Theory]
    [InlineData("SO301000", "SO301000", "")]
    [InlineData("SO301000?OrderType=SO&OrderNbr=X", "SO301000", "OrderType=SO&OrderNbr=X")]
    [InlineData("SO301000?", "SO301000", "")]
    public void ScreenTarget_AScreenIdAndAQuery_SplitsThem(string text, string screen, string query)
        => Assert.Equal((screen, query), ScreenAddress.ScreenTarget(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("so301000")]
    [InlineData("?OrderType=SO")]
    [InlineData("SO301000/x?a=1")]
    [InlineData("Main?ScreenId=SO301000")]
    public void ScreenTarget_AnythingElse_IsNull(string? text)
        => Assert.Null(ScreenAddress.ScreenTarget(text));

    [Theory]
    [InlineData("http://h:1/Main?ScreenId=SO301000", "")]
    [InlineData("http://h:1/AcuDemo/(W(7))/main?a=1&screenid=SO301000&b=2", "a=1&b=2")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000&b=2&a=1#f", "b=2&a=1")]
    public void ShellTarget_TheShell_IsTheScreenAndTheOtherKeys(string shell, string query)
        => Assert.Equal(("SO301000", query), ScreenAddress.ShellTarget(new Uri(shell)));

    [Theory]
    [InlineData("http://h:1/Main")]
    [InlineData("http://h:1/Mainly?ScreenId=SO301000")]
    [InlineData("http://h:1/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/Main?ScreenId=SO301000&ScreenId=AR301000")]
    [InlineData("http://h:1/Main?ScreenId=bad")]
    public void ShellTarget_NotTheShellOfAScreen_IsNull(string page)
        => Assert.Null(ScreenAddress.ShellTarget(new Uri(page)));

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
