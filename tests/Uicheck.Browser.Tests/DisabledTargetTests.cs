using System.Diagnostics;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A target that is there but takes no input answers at once (disabled, read-only), never after the 30 s wait of the driver;
// a control the page enables a moment after it shows is not refused; the state read names the words that apply.
public sealed class DisabledTargetTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // A refusal is at once: well under the wait of the driver. The settle window of a control that may be enabled soon is
    // about 1.5 s, so 2 s plus the time of the host is the bound.
    private static readonly TimeSpan _quick = TimeSpan.FromSeconds(2);

    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HostReply Reply, TimeSpan Took)> AskAsync(string session, params string[] command)
    {
        long start = Stopwatch.GetTimestamp();
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(TimeSpan.FromSeconds(40), TimeProvider.System, Ct);
        return (reply, Stopwatch.GetElapsedTime(start));
    }

    private async Task OpenAsync(string session)
    {
        (HostReply open, _) = await AskAsync(session, "open", FixtureServer.StatePath);
        Assert.True(open.Code is 0, open.Line);
    }

    [Theory]
    [InlineData("css:#cb-off")]
    [InlineData("css:#btn-off")]
    public async Task Set_ADisabledTarget_AnswersDisabledAtOnceAsync(string address)
    {
        await OpenAsync("set-off");

        (HostReply reply, TimeSpan took) = await AskAsync("set-off", "set", address, "on");

        Assert.Equal(1, reply.Code);
        Assert.Equal("disabled: " + address, reply.Line);
        Assert.True(took < _quick, took.ToString());
    }

    [Fact]
    public async Task Set_AReadOnlyInput_AnswersReadOnlyAtOnceAsync()
    {
        await OpenAsync("set-ro");

        (HostReply reply, TimeSpan took) = await AskAsync("set-ro", "set", "css:#ro", "changed");

        Assert.Equal(1, reply.Code);
        Assert.Equal("read-only: css:#ro", reply.Line);
        Assert.True(took < _quick, took.ToString());
        Assert.Equal("p\"fixed\"", (await AskAsync("set-ro", "get", "css:#ro")).Reply.Line);
    }

    [Fact]
    public async Task Set_AnInputThatTakesInput_StillWritesAsync()
    {
        await OpenAsync("set-rw");

        (HostReply reply, _) = await AskAsync("set-rw", "set", "css:#rw", "changed");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"changed\"", (await AskAsync("set-rw", "get", "css:#rw")).Reply.Line);
    }

    [Fact]
    public async Task Set_AnEditableInputInAnAriaReadOnlyContainer_StillWritesAsync()
    {
        await OpenAsync("set-box");

        (HostReply reply, _) = await AskAsync("set-box", "set", "css:#in-ro-box", "changed");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"changed\"", (await AskAsync("set-box", "get", "css:#in-ro-box")).Reply.Line);
    }

    // aria-disabled is inherited from the wrapper of a control (unlike aria-readonly), so the input below it is refused.
    [Fact]
    public async Task Set_AnInputInAnAriaDisabledContainer_AnswersDisabledAsync()
    {
        await OpenAsync("set-wrap");

        (HostReply reply, _) = await AskAsync("set-wrap", "set", "css:#in-off-box", "changed");

        Assert.Equal(1, reply.Code);
        Assert.Equal("disabled: css:#in-off-box", reply.Line);
    }

    [Fact]
    public async Task Act_ADisabledButton_AnswersDisabledAtOnceAsync()
    {
        await OpenAsync("act-off");

        (HostReply reply, TimeSpan took) = await AskAsync("act-off", "act", "css:#btn-off");

        Assert.Equal(1, reply.Code);
        Assert.Equal("disabled: css:#btn-off", reply.Line);
        Assert.True(took < _quick, took.ToString());
    }

    [Fact]
    public async Task Act_AButtonThatTakesInput_StillClicksAsync()
    {
        await OpenAsync("act-on");

        (HostReply reply, _) = await AskAsync("act-on", "act", "css:#btn-on");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"On\"", (await AskAsync("act-on", "get", "css:#hit")).Reply.Line);
    }

    [Fact]
    public async Task Act_AButtonThePageEnablesInTheSettleWindow_IsNotRefusedAsync()
    {
        await OpenAsync("act-soon");

        (HostReply reply, _) = await AskAsync("act-soon", "act", "css:#soon");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"Soon\"", (await AskAsync("act-soon", "get", "css:#hit")).Reply.Line);
    }

    [Theory]
    [InlineData("css:#cb-off@state", "disabled, visible, unchecked")]
    [InlineData("css:#cb-on@state", "visible, checked")]
    [InlineData("css:#ro@state", "read-only, visible")]
    [InlineData("css:#rw@state", "visible")]
    [InlineData("css:#in-ro-box@state", "visible")]
    [InlineData("css:#btn-off@state", "disabled, visible")]
    [InlineData("css:#btn-on@state", "visible")]
    [InlineData("css:#sel@state", "visible")]
    public async Task Get_AStateSuffix_AnswersTheWordsThatApplyAsync(string address, string words)
    {
        await OpenAsync("state");

        (HostReply reply, _) = await AskAsync("state", "get", address);

        Assert.Equal(0, reply.Code);
        Assert.Equal(words, reply.Line);
    }
}
