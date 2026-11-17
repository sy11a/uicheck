using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A site in a virtual directory (#129): its screens are served at <vdir>/Scripts/Screens/<id>.html, also after a
// (W(n)) segment, and their wrappers at <vdir>/ui/wrappers/<id>. VD301000 is there only: its wrapper is not at
// /ui/wrappers/VD301000. The screens of the fixture build themselves after 1.5 s (#134).
public sealed class AcuuiVirtualDirectoryTests(AcuuiVirtualDirectoryLab fixture) : IClassFixture<AcuuiVirtualDirectoryLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task Map_AScreenOfTheVirtualDirectory_ReadsItsWrapperThereAsync()
    {
        HostReply reply = await _lab.AskAsync("v-map", "map", "VD301000");

        Assert.Equal(0, reply.Code);
        Assert.Equal("VD301000: 2 views, 17 fields; top: Order(10) Details(7)", reply.Line);
    }

    [Theory]
    [InlineData("/AcuDemo/Scripts/Screens/VD301000.html")]
    [InlineData("/AcuDemo/(W(1))/Scripts/Screens/VD301000.html")]
    [InlineData("/AcuDemo/Scripts/Screens/LD301000.html")]
    public async Task OpenThenGet_TheScreenFileOfASite_ResolvesItsFieldsAsync(string path)
    {
        string session = "v-get-" + path.Length.ToString(CultureInfo.InvariantCulture);
        HostReply open = await _lab.AskAsync(session, "open", _lab.Url(path).AbsoluteUri);

        HostReply field = await _lab.AskAsync(session, "get", "Order.Status");
        HostReply rows = await _lab.AskAsync(session, "get", "Details");

        Assert.Equal(0, open.Code);
        Assert.Equal(0, field.Code);
        Assert.Equal("p\"Open\"", field.Line);
        Assert.Equal(0, rows.Code);
        Assert.Equal("25 rows", rows.Line);
    }
}
