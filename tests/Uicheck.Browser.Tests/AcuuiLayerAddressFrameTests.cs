using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// A layer address below the main frame of a page the layer does not serve is refused with the way out ("frame top first")
// instead of a find the bare text would degrade to; the same address in the main frame, a text that is no layer address in
// the same frame, and the frame the layer serves (the screen in the shell) keep their answers.
public sealed class AcuuiLayerAddressFrameTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Refusal = "layer address in a frame: frame top first (in frame xn)";

    private readonly LabHost _lab = fixture.Lab;

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    private async Task<string> IntoPlainFrameAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(_lab, session, "open", FixtureServer.FramesPath)).Code);
        HostReply into = await AskAsync(_lab, session, "frame", "#x");
        Assert.True(into.Code is 0, into.Line);
        return session;
    }

    [Fact]
    public async Task LayerAddress_InTheMainFrameOfAScreen_ResolvesAsBeforeAsync()
    {
        const string s = "lafr-main";
        Assert.Equal(0, (await AskAsync(_lab, s, "open", "SO301000")).Code);

        Assert.Equal(("p\"Open\"", 0), Reply(await AskAsync(_lab, s, "get", "Order.Status")));
        Assert.Equal(("25 rows", 0), Reply(await AskAsync(_lab, s, "get", "Details")));
    }

    [Theory]
    [InlineData("get", "Order.Status")]
    [InlineData("get", "Details[3].Quantity")]
    [InlineData("act", "Order.Status")]
    [InlineData("shot", "Order.Status")]
    public async Task LayerAddress_InANestedFrameTheLayerDoesNotServe_RefusesWithTheWayOutAsync(string command, string address)
    {
        string s = await IntoPlainFrameAsync("lafr-nested-" + command);

        Assert.Equal((Refusal, 2), Reply(await AskAsync(_lab, s, command, address)));
    }

    [Fact]
    public async Task LayerAddress_ARefusedOne_LeavesTheFrameCurrentAndFrameTopLetsTheAddressBeTriedAsync()
    {
        string s = await IntoPlainFrameAsync("lafr-way-out");
        Assert.Equal((Refusal, 2), Reply(await AskAsync(_lab, s, "get", "Order.Status")));

        // The frame did not move: a text of the frame is still read there.
        Assert.Equal(("p\"Doc bump\"", 0), Reply(await AskAsync(_lab, s, "get", "Doc bump")));

        Assert.Equal(0, (await AskAsync(_lab, s, "frame", "top")).Code);
        HostReply top = await AskAsync(_lab, s, "get", "Order.Status");
        Assert.DoesNotContain("frame top first", top.Line, StringComparison.Ordinal);
        Assert.Equal(1, top.Code);
    }

    [Fact]
    public async Task NonLayerText_InANestedFrame_StillFindsAsBeforeAsync()
    {
        string s = await IntoPlainFrameAsync("lafr-text");

        Assert.Equal(("p\"Doc bump\"", 0), Reply(await AskAsync(_lab, s, "get", "Doc bump")));
        Assert.Equal(("0 matches: \"Shell menu\"", 1), Reply(await AskAsync(_lab, s, "get", "Shell menu")));
    }

    [Fact]
    public async Task LayerAddress_InTheShellMainTheLayerServes_ResolvesWithTheFrameNoteAsync()
    {
        const string s = "lafr-shell-main";
        Assert.Equal(0, (await AskAsync(_lab, s, "open", FixtureServer.FramesShellPath + "SO301000")).Code);
        Assert.Equal(0, (await AskAsync(_lab, s, "frame", "main")).Code);

        Assert.Equal(("p\"Northwind Components\"", 0), Reply(await AskAsync(_lab, s, "get", "Order.CustomerName")));
        Assert.Equal(("p\"Open\"", 0), Reply(await AskAsync(_lab, s, "get", "Order.Status")));
        Assert.Equal(("unknown field: Order.Nope (in frame main)", 1), Reply(await AskAsync(_lab, s, "get", "Order.Nope")));
    }
}
