using Uicheck.Core;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The answers acuui takes for an ask: a View.Field, a View[n].Field, a widget address the
// widget grammar takes, a grid name or an action name; anything else (a widget address the
// grammar refuses among them) is refused with a reason that never holds the address.
public sealed class AcuuiAnswerTests
{
    [Theory]
    [InlineData("Document.ShipVia")]
    [InlineData("CurrentDocument.ShipVia")]
    [InlineData("Transactions[2].InventoryID")]
    [InlineData("Transactions[1].Qty_2")]
    [InlineData("Transactions")]
    [InlineData("Save")]
    [InlineData("_Hidden_Action1")]
    [InlineData("Widget['Recent Bills']")]
    [InlineData("Widget[\"Recent Bills\"]")]
    [InlineData("Widget[#0f8fad5b-d9cb-469f-a165-70867728950e]")]
    [InlineData("Widget[#0F8FAD5B-D9CB-469F-A165-70867728950E]")]
    [InlineData("Widget['Recent Bills'][1].Amount@title")]
    [InlineData("Widget['Recent Bills']['AP000123'].'Due Date'")]
    public void AnswerRefusal_AShapeOfTheLayer_IsNull(string addr)
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Null(layer.AnswerRefusal(addr));
    }

    [Theory]
    [InlineData("css:.x")]
    [InlineData("#ShipVia")]
    [InlineData("Order Status")]
    [InlineData("Document.")]
    [InlineData(".ShipVia")]
    [InlineData("Document.Ship.Via")]
    [InlineData("Transactions[0].InventoryID")]
    [InlineData("Transactions[2]")]
    [InlineData("Transactions[x].InventoryID")]
    [InlineData("1Document")]
    [InlineData("Document.1ShipVia")]
    [InlineData("Ship-Via")]
    [InlineData("Save\n")]
    [InlineData("")]
    [InlineData("Widget['a']x")]
    [InlineData("Widget[]")]
    [InlineData("Widget['a'][1].X@class")]
    [InlineData("Widget[#1234]")]
    [InlineData("Widget['a'][0].X")]
    public void AnswerRefusal_AnythingElse_IsAReasonWithoutTheAddress(string addr)
    {
        ISiteLayer layer = new AcuuiLayer();

        string? refusal = layer.AnswerRefusal(addr);

        Assert.False(string.IsNullOrEmpty(refusal));
        Assert.True(addr.Length <= 3 || !refusal.Contains(addr, StringComparison.Ordinal), refusal);
    }

    [Fact]
    public void AnswerRefusal_ActionNameOver128Characters_IsRefused()
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Null(layer.AnswerRefusal(new string('A', 128)));
        Assert.NotNull(layer.AnswerRefusal(new string('A', 129)));
    }

    // The refusal names every shape the layer takes, a widget address among them.
    [Fact]
    public void AnswerRefusal_Reason_NamesTheWidgetAddress()
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Equal(
            "acuui takes View.Field, View[n].Field, Widget[...], a grid name or an action name",
            layer.AnswerRefusal("css:.x"));
    }
}
