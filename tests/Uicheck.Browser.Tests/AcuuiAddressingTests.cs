using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The layer through the host: open by screen id, View.Field, View[row].Field, grid rows, actions.
public sealed partial class AcuuiAddressingTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("^opened SO301000 build=p\"[0-9a-f]{8}\"$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Opened { get; }

    [Fact]
    public async Task Open_ScreenId_LandsOnTheScreenWithItsBuildAsync()
    {
        HostReply reply = await _lab.AskAsync("a-open", "open", "SO301000");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("opened ", reply.Line, StringComparison.Ordinal);
        Assert.Matches(Opened, reply.Line);
        Assert.Contains("build=p\"", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetThenGet_AField_RoundTripsTheValueAsync()
    {
        _ = await _lab.AskAsync("a-field", "open", "SO301000");

        HostReply set = await _lab.AskAsync("a-field", "set", "Order.Description", "lab check");
        HostReply get = await _lab.AskAsync("a-field", "get", "Order.Description");

        Assert.Equal(0, set.Code);
        Assert.Equal("set Order.Description=\"lab check\"", set.Line);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"lab check\"", get.Line);
    }

    [Fact]
    public async Task Get_AFieldWithAValue_AnswersTheFixtureValueAsync()
    {
        _ = await _lab.AskAsync("a-status", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-status", "get", "Order.Status");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"Open\"", reply.Line);
    }

    [Fact]
    public async Task Get_AGridView_AnswersTheRowCountAsync()
    {
        _ = await _lab.AskAsync("a-rows", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-rows", "get", "Details");

        Assert.Equal(0, reply.Code);
        Assert.Equal("25 rows", reply.Line);
    }

    [Fact]
    public async Task Get_ACellOfARow_AnswersTheCellAsync()
    {
        _ = await _lab.AskAsync("a-cell", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-cell", "get", "Details[3].Quantity");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"37.50\"", reply.Line);
    }

    [Fact]
    public async Task Get_ARowPastTheEnd_IsNotFoundCode1Async()
    {
        _ = await _lab.AskAsync("a-past", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-past", "get", "Details[26].Quantity");

        Assert.Equal(1, reply.Code);
        Assert.StartsWith("not found", reply.Line, StringComparison.Ordinal);
        Assert.Contains("Details[26].Quantity", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_AFieldTheWrapperDoesNotHave_IsUnknownFieldCode1Async()
    {
        _ = await _lab.AskAsync("a-nope", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-nope", "get", "Order.Nope");

        Assert.Equal(1, reply.Code);
        Assert.Equal("unknown field: Order.Nope", reply.Line);
    }

    [Fact]
    public async Task Act_Save_ClicksTheActionAndTheSaveAnswersAsync()
    {
        _ = await _lab.AskAsync("a-save", "open", "SO301000");

        HostReply act = await _lab.AskAsync("a-save", "act", "save");

        Assert.Equal(0, act.Code);
        Assert.StartsWith("clicked ", act.Line, StringComparison.Ordinal);
        Assert.Equal("status=p\"Saved\"", await NetStatusAsync("a-save"));
    }

    [Fact]
    public async Task Act_ByDisplayName_IgnoringCase_ClicksTheActionAsync()
    {
        _ = await _lab.AskAsync("a-save2", "open", "SO301000");

        HostReply act = await _lab.AskAsync("a-save2", "act", "SAVE");

        Assert.Equal(0, act.Code);
        Assert.StartsWith("clicked ", act.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CoreAddresses_OnAScreenPage_StillWorkAsync()
    {
        _ = await _lab.AskAsync("a-core", "open", "SO301000");

        HostReply css = await _lab.AskAsync("a-core", "get", "css:#edOrder-Status");
        HostReply click = await _lab.AskAsync("a-core", "act", "css:#save");
        HostReply bare = await _lab.AskAsync("a-core", "act", "Nothingness");

        Assert.Equal("p\"Open\"", css.Line);
        Assert.Equal(0, click.Code);
        Assert.Equal("clicked css:#save", click.Line);
        Assert.Equal(1, bare.Code);
        Assert.StartsWith("0 matches", bare.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ViewField_OnANonScreenPage_IsLeftToTheCoreAsync()
    {
        _ = await _lab.AskAsync("a-lab", "open", "/");

        HostReply reply = await _lab.AskAsync("a-lab", "get", "Order.Description");

        Assert.NotEqual(0, reply.Code);
        Assert.DoesNotContain("unknown field", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ABareViewOnAFormView_IsLeftToTheCoreAsync()
    {
        _ = await _lab.AskAsync("a-form", "open", "SO301000");

        HostReply reply = await _lab.AskAsync("a-form", "get", "Order");

        Assert.DoesNotContain("rows", reply.Line, StringComparison.Ordinal);
    }

    // The click answers before its request is done: polls the net answer for a while.
    private async Task<string> NetStatusAsync(string session)
    {
        string last = string.Empty;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            HostReply net = await _lab.AskAsync(session, "net", "*save*", "status");
            last = net.Line;
            if (net.Code is 0 && net.Line.Contains("status=", StringComparison.Ordinal))
            {
                return net.Line[net.Line.IndexOf("status=", StringComparison.Ordinal)..];
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        return last;
    }
}
