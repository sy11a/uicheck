using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #143: a field whose visible label the page does not tie to its control (FV301000 of the fixture) is found by
// that label: find adds a line `field p"<label>" View.Field` after the matches of the snapshot, only for a field that is
// shown and whose control has no accessible name holding the text; grid columns are not fields of the form. A bare
// address that matches one such field alone resolves to it (the answer keeps the typed text); several are ambiguous
// (exit 2). A field on a closed tab keeps the hidden answer of #125.
public sealed class AcuuiLabeledFindTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string CarrierHidden = "0 visible; 1 hidden: p\"Carrier Code\" on tab p\"Delivery\" (act Delivery)";

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "FV301000");
        Assert.Equal(0, open.Code);
    }

    // The label is the display name of the field in the wrapper.
    [Fact]
    public async Task Find_ALabelNotTiedToItsControl_NamesTheFieldByItsAddressAsync()
    {
        await OpenAsync("lf-one");

        HostReply find = await _lab.AskAsync("lf-one", "find", "Ship Via");

        Assert.Equal(0, find.Code);
        Assert.Equal("1 match: field p\"Ship Via\" CurrentDocument.ShipVia", find.Line);
    }

    // No display name in the wrapper: the label of the page whose for names the id of the field.
    [Fact]
    public async Task Find_APageLabelOfAFieldWithoutADisplayName_NamesTheFieldAsync()
    {
        await OpenAsync("lf-page");

        HostReply find = await _lab.AskAsync("lf-page", "find", "customer order");

        Assert.Equal(0, find.Code);
        Assert.Equal("1 match: field p\"Customer Order Nbr.\" CurrentDocument.CustomerOrder", find.Line);
    }

    // Ship To is tied to its input (a snapshot match with a ref); Ship Via is not: its field line comes after, and the
    // ref of the snapshot match still reads its element.
    [Fact]
    public async Task Find_FieldLines_ComeAfterTheSnapshotMatchesAsync()
    {
        await OpenAsync("lf-order");

        HostReply find = await _lab.AskAsync("lf-order", "find", "Ship");
        HostReply byRef = await _lab.AskAsync("lf-order", "get", "ref:e1");

        Assert.Equal(0, find.Code);
        Assert.Equal("2 matches: textbox p\"Ship To\" e1; field p\"Ship Via\" CurrentDocument.ShipVia", find.Line);
        Assert.Equal("p\"Main Office\"", byRef.Line);
    }

    // The control of External Ref has the label as its name: the snapshot finds it, and no field line repeats it.
    [Fact]
    public async Task Find_AControlNamedByTheText_GetsNoFieldLineAsync()
    {
        await OpenAsync("lf-named");

        HostReply find = await _lab.AskAsync("lf-named", "find", "External Ref");

        Assert.Equal(0, find.Code);
        Assert.Equal("1 match: textbox p\"External Ref\" e1", find.Line);
    }

    // Line Memo is the display name of a grid column whose editor is shown with no name: a column is not a form field.
    [Fact]
    public async Task Find_TheLabelOfAGridColumn_IsNotAFieldAsync()
    {
        await OpenAsync("lf-grid");

        HostReply find = await _lab.AskAsync("lf-grid", "find", "Line Memo");

        Assert.Equal(1, find.Code);
        Assert.Equal("0 matches: \"Line Memo\"", find.Line);
    }

    [Fact]
    public async Task Find_OneLabelOnTwoFields_NamesBothAsync()
    {
        await OpenAsync("lf-two");

        HostReply find = await _lab.AskAsync("lf-two", "find", "Contact Phone");

        Assert.Equal(0, find.Code);
        Assert.Equal(
            "2 matches: field p\"Contact Phone\" CurrentDocument.Phone; field p\"Contact Phone\" BillingContact.Phone",
            find.Line);
    }

    // A bare address that is the label of one field alone reads and writes that field; the answer keeps the text.
    [Fact]
    public async Task Address_TheLabelOfOneField_ResolvesToItAsync()
    {
        await OpenAsync("lf-bare");

        HostReply get = await _lab.AskAsync("lf-bare", "get", "Ship Via");
        HostReply set = await _lab.AskAsync("lf-bare", "set", "Ship Via", "FEDEX - FedEx");
        HostReply after = await _lab.AskAsync("lf-bare", "get", "CurrentDocument.ShipVia");

        Assert.Equal(0, get.Code);
        Assert.Equal("p\"UPSGROUND - UPS Ground\"", get.Line);
        Assert.Equal(0, set.Code);
        Assert.Equal("set Ship Via=\"FEDEX - FedEx\"", set.Line);
        Assert.Equal("p\"FEDEX - FedEx\"", after.Line);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("act")]
    public async Task Address_TheLabelOfTwoFields_IsAmbiguous_Exit2Async(string command)
    {
        string s = "lf-bare-two-" + command;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, command, "Contact Phone");

        Assert.Equal(2, reply.Code);
        Assert.Equal(
            "2 matches: field p\"Contact Phone\" CurrentDocument.Phone; field p\"Contact Phone\" BillingContact.Phone"
                + " (ambiguous: use a ref or a field address)",
            reply.Line);
    }

    // A snapshot match and a labeled field together are two matches as well.
    [Fact]
    public async Task Address_ASnapshotMatchAndALabeledField_AreAmbiguous_Exit2Async()
    {
        await OpenAsync("lf-bare-mixed");

        HostReply get = await _lab.AskAsync("lf-bare-mixed", "get", "Ship");

        Assert.Equal(2, get.Code);
        Assert.Equal(
            "2 matches: textbox p\"Ship To\" e1; field p\"Ship Via\" CurrentDocument.ShipVia (ambiguous: use a ref or a field address)",
            get.Line);
    }

    // The field on the closed tab is not shown: the hidden answer of #125 stands, for find and a bare address; once the
    // tab is open, the label finds the field.
    [Fact]
    public async Task FindAndAddress_AFieldOnAClosedTab_KeepTheHiddenAnswer_UntilTheTabIsOpenAsync()
    {
        await OpenAsync("lf-tab");

        HostReply find = await _lab.AskAsync("lf-tab", "find", "Carrier Code");
        HostReply get = await _lab.AskAsync("lf-tab", "get", "Carrier Code");
        HostReply act = await _lab.AskAsync("lf-tab", "act", "Delivery");
        HostReply openFind = await _lab.AskAsync("lf-tab", "find", "Carrier Code");
        HostReply openGet = await _lab.AskAsync("lf-tab", "get", "Carrier Code");

        Assert.Equal(1, find.Code);
        Assert.Equal(CarrierHidden, find.Line);
        Assert.Equal(1, get.Code);
        Assert.Equal(CarrierHidden, get.Line);
        Assert.Equal("clicked Delivery", act.Line);
        Assert.Equal(0, openFind.Code);
        Assert.Equal("1 match: field p\"Carrier Code\" Delivery.CarrierCode", openFind.Line);
        Assert.Equal(0, openGet.Code);
        Assert.Equal("p\"DHL-EXPRESS\"", openGet.Line);
    }
}
