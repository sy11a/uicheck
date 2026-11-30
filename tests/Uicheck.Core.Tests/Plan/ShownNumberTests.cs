using System.Globalization;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The reading of a number as a page shows it: a plain number with its group commas dropped, a % read as the number
// shown and exact, a K, M or B read as a range of half a unit of its last digit on either side, and every other form,
// including a compact number too large for a decimal, read as no number.
public sealed class ShownNumberTests
{
    [Theory]
    [InlineData("+20", "20")]
    [InlineData("-0.05", "-0.05")]
    [InlineData("249,900", "249900")]
    [InlineData("12,480.00", "12480")]
    [InlineData(" 12,480.00 ", "12480")]
    public void TryRead_PlainNumber_IsExact(string text, string expected)
    {
        Assert.True(ShownNumber.TryRead(text, out decimal value, out decimal half));

        Assert.Equal((Dec(expected), 0m), (value, half));
    }

    // 45% is 45, not 0.45.
    [Theory]
    [InlineData("0%", "0")]
    [InlineData("-45%", "-45")]
    [InlineData("+20%", "20")]
    [InlineData("12.5%", "12.5")]
    [InlineData("1,250%", "1250")]
    public void TryRead_Percent_IsTheNumberShownAndExact(string text, string expected)
    {
        Assert.True(ShownNumber.TryRead(text, out decimal value, out decimal half));

        Assert.Equal((Dec(expected), 0m), (value, half));
    }

    [Theory]
    [InlineData("24.99K", "24985", "24995")]
    [InlineData("1.2M", "1150000", "1250000")]
    [InlineData("3B", "2500000000", "3500000000")]
    [InlineData("25K", "24500", "25500")]
    [InlineData("-1.5K", "-1550", "-1450")]
    [InlineData("+2.50M", "2495000", "2505000")]
    [InlineData("1,200K", "1199500", "1200500")]
    public void TryRead_Compact_IsARangeOfHalfAUnitOfTheLastDigit(string text, string low, string high)
    {
        Assert.True(ShownNumber.TryRead(text, out decimal value, out decimal half));

        Assert.Equal((Dec(low), Dec(high)), (value - half, value + half));
    }

    [Theory]
    [InlineData("24.99 K")]
    [InlineData("K")]
    [InlineData("M")]
    [InlineData("B")]
    [InlineData("%")]
    [InlineData("20%%")]
    [InlineData("1e3")]
    [InlineData("1.5e3")]
    [InlineData("\u221245%")]
    [InlineData("\u221245")]
    [InlineData("249\u00A0900")]
    [InlineData("249\u202F900")]
    [InlineData("24.99k")]
    [InlineData("1.2m")]
    [InlineData("3b")]
    [InlineData("20 %")]
    [InlineData("$12")]
    [InlineData("abc")]
    [InlineData("")]
    public void TryRead_OtherForm_IsNoNumber(string text) =>
        Assert.False(ShownNumber.TryRead(text, out _, out _));

    // A compact number whose value does not fit a decimal is no number, never an exception.
    [Theory]
    [InlineData("9999999999999999999999999999B")]
    [InlineData("9999999999999999999999999999K")]
    [InlineData("-79,228,162,514,264,337,593,543,950,335M")]
    public void TryRead_CompactThatOverflows_IsNoNumber(string text) =>
        Assert.False(ShownNumber.TryRead(text, out _, out _));

    private static decimal Dec(string text) => decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
}
