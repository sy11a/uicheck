using System.Diagnostics;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A field of a Modern UI screen may hold its disabled or read-only state on the wrapper of its control, and a dropdown
// holds its values in options inside the wrapper (WS301000 of the fixture). set and act say the state at once, set
// refuses a value the dropdown does not hold, and only a View.Field address is read this way.
public sealed class AcuuiWrapperStateTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    // A refusal is at once: well under the wait of the driver.
    private static readonly TimeSpan _quick = TimeSpan.FromSeconds(2);

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "WS301000");
        Assert.True(open.Code is 0, open.Line);
    }

    private async Task<(HostReply Reply, TimeSpan Took)> TimedAsync(string session, params string[] command)
    {
        long start = Stopwatch.GetTimestamp();
        HostReply reply = await _lab.AskAsync(session, command);
        return (reply, Stopwatch.GetElapsedTime(start));
    }

    private static string Input(string field) => "css:#edCurrentDocument-" + field + " input";

    // Off is also known from the element state the core reads; OffSilent only from the wrapper.
    [Theory]
    [InlineData("Off", "disabled")]
    [InlineData("OffSilent", "disabled")]
    [InlineData("Locked", "read-only")]
    [InlineData("LockedInner", "read-only")]
    public async Task Set_AFieldWhoseWrapperTakesNoInput_IsRefusedAtOnce_AndWritesNothingAsync(string field, string word)
    {
        string s = "ws-set-" + field;
        string address = "CurrentDocument." + field;
        await OpenAsync(s);

        (HostReply reply, TimeSpan took) = await TimedAsync(s, "set", address, "changed");
        HostReply value = await _lab.AskAsync(s, "get", Input(field));

        Assert.Equal(word + ": " + address, reply.Line);
        Assert.Equal(1, reply.Code);
        Assert.True(took < _quick, took.ToString());
        Assert.Equal("p\"before\"", value.Line);
    }

    [Theory]
    [InlineData("Off")]
    [InlineData("OffSilent")]
    public async Task Act_AFieldWhoseWrapperIsDisabled_IsRefused_AndClicksNothingAsync(string field)
    {
        string s = "ws-act-" + field;
        string address = "CurrentDocument." + field;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, "act", address);
        HostReply hit = await _lab.AskAsync(s, "get", "css:#ws-hit");

        Assert.Equal("disabled: " + address, reply.Line);
        Assert.Equal(1, reply.Code);
        Assert.Equal("p\"none\"", hit.Line);
    }

    // A read-only control is still clicked: only a write is refused.
    [Fact]
    public async Task Act_AReadOnlyField_IsClickedAsync()
    {
        await OpenAsync("ws-act-ro");

        HostReply reply = await _lab.AskAsync("ws-act-ro", "act", "CurrentDocument.Locked");

        Assert.Equal("clicked CurrentDocument.Locked", reply.Line);
        Assert.Equal(0, reply.Code);
    }

    [Theory]
    [InlineData("Process")]
    [InlineData("process all")]
    public async Task Set_AValueTheDropdownHolds_IsWrittenAsync(string option)
    {
        string s = "ws-held-" + option.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await OpenAsync(s);

        HostReply set = await _lab.AskAsync(s, "set", "CurrentDocument.Action", option);
        HostReply value = await _lab.AskAsync(s, "get", Input("Action"));

        Assert.Equal(0, set.Code);
        Assert.Equal("set CurrentDocument.Action=\"" + option + "\"", set.Line);
        Assert.Equal("p\"" + option + "\"", value.Line);
    }

    [Fact]
    public async Task Set_AValueTheDropdownDoesNotHold_IsRefusedWithItsOptionsAsync()
    {
        await OpenAsync("ws-no-option");

        (HostReply reply, TimeSpan took) = await TimedAsync("ws-no-option", "set", "CurrentDocument.Action", "Purge");
        HostReply value = await _lab.AskAsync("ws-no-option", "get", Input("Action"));

        Assert.Equal("no option: \"Purge\"; options: p\"Process\", p\"Process All\"", reply.Line);
        Assert.Equal(1, reply.Code);
        Assert.True(took < _quick, took.ToString());
        Assert.Equal("p\"\"", value.Line);
    }

    // There is nothing to match in an empty value: it clears the control.
    [Fact]
    public async Task Set_AnEmptyValueOnADropdown_IsNotRefusedAsync()
    {
        await OpenAsync("ws-empty");

        HostReply set = await _lab.AskAsync("ws-empty", "set", "CurrentDocument.Action", string.Empty);

        Assert.Equal("set CurrentDocument.Action=\"\"", set.Line);
        Assert.Equal(0, set.Code);
    }

    // The options of one wrapper do not limit the field next to it.
    [Fact]
    public async Task Set_APlainFieldNextToADropdown_TakesAnyValueAsync()
    {
        await OpenAsync("ws-plain");

        HostReply set = await _lab.AskAsync("ws-plain", "set", "CurrentDocument.Note", "Purge");

        Assert.Equal(0, set.Code);
        Assert.Equal("set CurrentDocument.Note=\"Purge\"", set.Line);
    }

    // The wrapper is read for a View.Field address alone: a css address answers by the state of its own element.
    [Theory]
    [InlineData("OffSilent")]
    [InlineData("Locked")]
    [InlineData("LockedInner")]
    [InlineData("Action")]
    public async Task Set_ACssAddressInsideAWrapper_IsNotRefusedByTheLayerAsync(string field)
    {
        string s = "ws-css-" + field;
        await OpenAsync(s);

        HostReply set = await _lab.AskAsync(s, "set", Input(field), "Purge");
        HostReply value = await _lab.AskAsync(s, "get", Input(field));

        Assert.Equal(0, set.Code);
        Assert.Equal("p\"Purge\"", value.Line);
    }
}
