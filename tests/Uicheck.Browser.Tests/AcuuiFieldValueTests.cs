using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #143: View.Field names a wrapper div around the control on a Modern UI screen. get, set and act work on the one
// shown form control inside it (FV301000 of the fixture: a selector, a checkbox, a date editor, a plain input); two
// shown controls are ambiguous (exit 2), none is said so (exit 1) after the wait for one; a shot still shows the whole
// field. A grid cell with an editor is read in its input, a cell without one by its text.
public sealed partial class AcuuiFieldValueTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^\S+ (?<w>\d+)x(?<h>\d+) tokens=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ShotLine { get; }

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "FV301000");
        Assert.Equal(0, open.Code);
    }

    // The real case of the issue: the selector shows its displayed text in its input.
    [Theory]
    [InlineData("CurrentDocument.ShipVia", "p\"UPSGROUND - UPS Ground\"")]
    [InlineData("CurrentDocument.Residential", "p\"unchecked\"")]
    [InlineData("CurrentDocument.RequestedOn", "p\"9/8/2014\"")]
    [InlineData("CurrentDocument.PickShown", "p\"the shown one\"")]
    public async Task Get_AFieldThroughItsWrapper_ReadsTheControlInsideAsync(string address, string value)
    {
        string s = "fv-get-" + address.Split('.')[1];
        await OpenAsync(s);

        HostReply get = await _lab.AskAsync(s, "get", address);

        Assert.Equal(0, get.Code);
        Assert.Equal(value, get.Line);
    }

    [Fact]
    public async Task SetThenGet_AFieldThroughItsWrapper_RoundTripsTheValueAsync()
    {
        await OpenAsync("fv-set");

        HostReply set = await _lab.AskAsync("fv-set", "set", "CurrentDocument.Description", "lab note");
        HostReply get = await _lab.AskAsync("fv-set", "get", "CurrentDocument.Description");

        Assert.Equal(0, set.Code);
        Assert.Equal("set CurrentDocument.Description=\"lab note\"", set.Line);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"lab note\"", get.Line);
    }

    // The middle of the wrapper div is its label: the act has to click the checkbox itself to check it.
    [Fact]
    public async Task Act_ACheckboxThroughItsWrapper_ClicksTheControlAsync()
    {
        await OpenAsync("fv-act");

        HostReply act = await _lab.AskAsync("fv-act", "act", "CurrentDocument.Residential");
        HostReply hit = await _lab.AskAsync("fv-act", "get", "css:#fv-last-click");
        HostReply get = await _lab.AskAsync("fv-act", "get", "CurrentDocument.Residential");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked CurrentDocument.Residential", act.Line);
        Assert.Equal("p\"INPUT\"", hit.Line);
        Assert.Equal("p\"checked\"", get.Line);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("act")]
    public async Task Command_AFieldWithTwoShownControls_IsAmbiguous_Exit2Async(string command)
    {
        string s = "fv-dual-" + command;
        await OpenAsync(s);

        HostReply reply = command is "set"
            ? await _lab.AskAsync(s, command, "CurrentDocument.DualValue", "x")
            : await _lab.AskAsync(s, command, "CurrentDocument.DualValue");
        HostReply first = await _lab.AskAsync(s, "get", "css:#edCurrentDocument-DualValue input >> nth=0");

        Assert.Equal(2, reply.Code);
        Assert.Equal("2 value elements in CurrentDocument.DualValue (ambiguous)", reply.Line);
        Assert.Equal("p\"first\"", first.Line);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    public async Task ReadOrWrite_AFieldWithoutAControl_IsNoValueElement_Exit1Async(string command)
    {
        string s = "fv-none-" + command;
        await OpenAsync(s);

        HostReply reply = command is "set"
            ? await _lab.AskAsync(s, command, "CurrentDocument.EmptyField", "x")
            : await _lab.AskAsync(s, command, "CurrentDocument.EmptyField");

        Assert.Equal(1, reply.Code);
        Assert.Equal("no value element in CurrentDocument.EmptyField", reply.Line);
    }

    // act does not need a value: a field without a control is clicked as it is.
    [Fact]
    public async Task Act_AFieldWithoutAControl_ClicksTheFieldAsync()
    {
        await OpenAsync("fv-none-act");

        HostReply act = await _lab.AskAsync("fv-none-act", "act", "CurrentDocument.EmptyField");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked CurrentDocument.EmptyField", act.Line);
    }

    // The control comes 3.5 s after the click of the button: the read waits for it.
    [Fact]
    public async Task Get_AControlThatComesLate_IsWaitedForAsync()
    {
        await OpenAsync("fv-late");

        HostReply add = await _lab.AskAsync("fv-late", "act", "css:#fv-add-late");
        HostReply get = await _lab.AskAsync("fv-late", "get", "CurrentDocument.LateValue");

        Assert.Equal(0, add.Code);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"arrived late\"", get.Line);
    }

    // The shot is of the whole field (the wrapper div, 420x72), not of its input.
    [Fact]
    public async Task Shot_AField_ShowsTheWrapperAsync()
    {
        await OpenAsync("fv-shot");

        HostReply shot = await _lab.AskAsync("fv-shot", "shot", "CurrentDocument.ShipVia");

        Assert.Equal(0, shot.Code);
        Match match = ShotLine.Match(shot.Line);
        Assert.True(match.Success, shot.Line);
        Assert.Equal("420x72", match.Groups["w"].Value + "x" + match.Groups["h"].Value);
    }

    [Theory]
    [InlineData("FvLines[1].Memo", "p\"memo one\"")]
    [InlineData("FvLines[2].Memo", "p\"memo two\"")]
    public async Task Get_AGridCell_ReadsItsEditorElseItsTextAsync(string address, string value)
    {
        string s = "fv-cell-" + address[8].ToString();
        await OpenAsync(s);

        HostReply get = await _lab.AskAsync(s, "get", address);

        Assert.Equal(0, get.Code);
        Assert.Equal(value, get.Line);
    }
}
