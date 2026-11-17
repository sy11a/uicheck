using Uicheck.Core;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The answers acuui takes for an ask (execution contract, section 5.1): a View.Field, a View[n].Field, a grid name or
// an action name; anything else is refused with a reason that never holds the address.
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
}
