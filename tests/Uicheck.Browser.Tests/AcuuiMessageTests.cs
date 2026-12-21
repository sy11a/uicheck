using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// View.Field@message reads the warning or the error of a field or a cell without a hover (MG301000 and GR301000 of the
// fixture). It is a read: only get takes it, and only after a field.
public sealed class AcuuiMessageTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session, string screen = "MG301000")
    {
        HostReply open = await _lab.AskAsync(session, "open", screen);
        Assert.True(open.Code is 0, open.Line);
    }

    [Theory]
    [InlineData("Warned", "warning p\"The date is in a closed period\"")]
    [InlineData("WarnedInput", "warning p\"The price is below cost\"")]
    [InlineData("Failed", "error p\"Quantity must be positive\"")]
    [InlineData("FailedWrapper", "error p\"A customer is required\"")]
    [InlineData("Described", "warning p\"Check the unit\"")]
    [InlineData("Silent", "none")]
    [InlineData("Plain", "none")]
    public async Task Get_TheMessageOfAField_AnswersItsKindAndTextAsync(string field, string line)
    {
        string s = "mg-get-" + field;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, "get", "CurrentDocument." + field + "@message");

        Assert.Equal(line, reply.Line);
        Assert.Equal(0, reply.Code);
    }

    // The text is one line, quoted, and cut at 512 characters.
    [Fact]
    public async Task Get_ALongMessage_IsOneLineAndCutAsync()
    {
        await OpenAsync("mg-long");

        HostReply reply = await _lab.AskAsync("mg-long", "get", "CurrentDocument.Long@message");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("warning p\"Say \\\"no\\\" twice xxx", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', reply.Line);
        Assert.InRange(reply.Line.Count(c => c is 'x'), 400, 512);
    }

    // The message is read, not provoked: the value of the field and its plain read stay.
    [Fact]
    public async Task Get_AFieldWithAMessage_StillAnswersItsValueAsync()
    {
        await OpenAsync("mg-value");

        HostReply reply = await _lab.AskAsync("mg-value", "get", "CurrentDocument.Failed");

        Assert.Equal("p\"before\"", reply.Line);
    }

    [Theory]
    [InlineData("set", "changed")]
    [InlineData("act", null)]
    [InlineData("hover", null)]
    [InlineData("shot", null)]
    public async Task NotAGet_OnAMessage_IsRefusedAsync(string command, string? value)
    {
        const string address = "CurrentDocument.Warned@message";
        string s = "mg-no-" + command;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, value is null ? [command, address] : [command, address, value]);
        HostReply kept = await _lab.AskAsync(s, "get", "CurrentDocument.Warned");

        Assert.Equal("@message is a read: it answers get only: " + address, reply.Line);
        Assert.Equal(2, reply.Code);
        Assert.Equal("p\"before\"", kept.Line);
    }

    [Fact]
    public async Task Press_OnAMessage_IsRefusedAsync()
    {
        await OpenAsync("mg-no-press");

        HostReply reply = await _lab.AskAsync("mg-no-press", "press", "a", "CurrentDocument.Warned@message");

        Assert.Equal("@message is a read: it answers get only: CurrentDocument.Warned@message", reply.Line);
        Assert.Equal(2, reply.Code);
    }

    // A view without a field is no address of the layer with @message: it is not answered as a message.
    [Fact]
    public async Task Get_ABareViewWithMessage_IsNotAMessageReadAsync()
    {
        await OpenAsync("mg-bare");

        HostReply reply = await _lab.AskAsync("mg-bare", "get", "CurrentDocument@message");

        Assert.Equal("0 matches: \"CurrentDocument@message\"", reply.Line);
        Assert.Equal(1, reply.Code);
    }

    [Theory]
    [InlineData("RgLines[1].Description", "none")]
    [InlineData("RgLines[2].Description", "error p\"Description is too long\"")]
    [InlineData("RgLines[3].Description", "warning p\"Description is a duplicate\"")]
    public async Task Get_TheMessageOfACell_AnswersItsKindAndTextAsync(string cell, string line)
    {
        string s = "mg-cell-" + cell[8];
        await OpenAsync(s, "GR301000");

        HostReply reply = await _lab.AskAsync(s, "get", cell + "@message");

        Assert.Equal(line, reply.Line);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Set_OnTheMessageOfACell_IsRefusedAsync()
    {
        await OpenAsync("mg-cell-set", "GR301000");

        HostReply reply = await _lab.AskAsync("mg-cell-set", "set", "RgLines[3].Description@message", "changed");

        Assert.Equal("@message is a read: it answers get only: RgLines[3].Description@message", reply.Line);
        Assert.Equal(2, reply.Code);
    }
}
