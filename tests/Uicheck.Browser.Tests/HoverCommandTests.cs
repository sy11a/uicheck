using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// hover moves the mouse over the first element of an address and answers the tooltip the page names for it: its title,
// else the text of the element its aria-describedby names (the hover lab of the fixture).
public sealed class HoverCommandTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", FixtureServer.HoverPath);
        Assert.True(open.Code is 0, open.Line);
    }

    [Theory]
    [InlineData("titled", "tooltip p\"Save the document\"")]
    [InlineData("described", "tooltip p\"Opens the list\"")]
    [InlineData("both", "tooltip p\"From the title\"")]
    [InlineData("late", "tooltip p\"Shown on hover\"")]
    [InlineData("off", "tooltip p\"Not allowed now\"")]
    [InlineData("bare", "no tooltip")]
    [InlineData("dangling", "no tooltip")]
    public async Task Hover_AnElement_AnswersItsTooltipAsync(string id, string tail)
    {
        string s = "hover-" + id;
        string address = "css:#" + id;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, "hover", address);

        Assert.Equal("hovered " + address + "; " + tail, reply.Line);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Hover_AnElement_MovesTheMouseOverItAsync()
    {
        await OpenAsync("hover-moves");

        HostReply reply = await _lab.AskAsync("hover-moves", "hover", "css:#bare");
        HostReply hit = await _lab.AskAsync("hover-moves", "get", "css:#hit");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"bare\"", hit.Line);
    }

    [Fact]
    public async Task Hover_AnAddressOfTwoElements_HoversTheFirstAndSaysSoAsync()
    {
        await OpenAsync("hover-twins");

        HostReply reply = await _lab.AskAsync("hover-twins", "hover", "css:.twin");

        Assert.Equal("hovered css:.twin; tooltip p\"First twin\" (1 of 2)", reply.Line);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Hover_AnElementThatIsNotThere_AnswersNotFoundAsync()
    {
        await OpenAsync("hover-missing");

        HostReply reply = await _lab.AskAsync("hover-missing", "hover", "css:#nope");

        Assert.Equal("not found: css:#nope", reply.Line);
        Assert.Equal(1, reply.Code);
    }

    [Theory]
    [InlineData("hover needs an address")]
    [InlineData("hover takes one argument", "css:#titled", "more")]
    [InlineData("suffixes are for reads", "css:#titled@box")]
    public async Task Hover_WithWordsItDoesNotTake_IsAUsageFailureAsync(string line, params string[] words)
    {
        await OpenAsync("hover-usage");

        HostReply reply = await _lab.AskAsync("hover-usage", ["hover", .. words]);

        Assert.Equal(line, reply.Line);
        Assert.Equal(2, reply.Code);
    }
}
