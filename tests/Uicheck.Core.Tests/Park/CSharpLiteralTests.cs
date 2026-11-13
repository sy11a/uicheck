using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The literal of a text of a page: whatever the page holds, the result is ONE regular C# string literal made of
// plain characters and \uXXXX escapes (decision 0002 B8). The regex and the round trip are the proof.
public sealed partial class CSharpLiteralTests
{
    // The shape of the literal: nothing outside this alphabet, one escape per unit.
    private static readonly Regex _shape = Shape;

    // Texts a page could hold to break out of a literal or of the line around it. The odd characters are built from
    // their numbers: a raw U+2028 in this file would end a line of it.
    internal static readonly string[] Hostile =
    [
        "\"",
        "\\",
        "*/",
        "//",
        "a\n#line 1 \"x.cs\"\nb",
        "\r\n",
        Unit(0x2028),
        Unit(0x2029),
        Unit(0x0085),
        Unit(0x202e),
        "a" + Unit(0x2028) + "#line 1 \"x\"" + Unit(0x0085) + "b",
        Unit(0xd800),
        Unit(0xdc00) + "x",
        "\"); System.IO.File.Delete(\"x",
        "{0}",
        "$\"",
        "@\"",
        "\"\"\"",
        "\"\"\"\n\"\"\"",
        "\0",
        char.ConvertFromUtf32(0x1F600),
    ];

    [GeneratedRegex(
        "^\"([A-Za-z0-9 _.,:;/#()\\[\\]=*?!@+-]|\\\\u[0-9a-f]{4})*\"\\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 10000)]
    private static partial Regex Shape { get; }

    // The one-unit text of a number.
    internal static string Unit(int unit) => ((char)unit).ToString();

    // The inverse of the literal, written for the test: strips the quotes and reads the \uXXXX escapes.
    internal static string Unescape(string literal)
    {
        Assert.StartsWith("\"", literal, StringComparison.Ordinal);
        Assert.EndsWith("\"", literal, StringComparison.Ordinal);
        string body = literal[1..^1];
        StringBuilder builder = new();
        int index = 0;
        while (index < body.Length)
        {
            if (body[index] is '\\')
            {
                Assert.Equal('u', body[index + 1]);
                builder.Append((char)int.Parse(body.AsSpan(index + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                index += 6;
            }
            else
            {
                builder.Append(body[index]);
                index++;
            }
        }

        return builder.ToString();
    }

    [Fact]
    public void Of_EveryUnitOfUtf16AsAOneUnitText_IsOneLiteralOfPlainCharactersAndEscapesThatRoundTrips()
    {
        List<string> failures = [];
        for (int unit = 0; unit <= 0xFFFF; unit++)
        {
            string text = Unit(unit);
            bool ok = CSharpLiteral.TryOf(text, out string literal) && _shape.IsMatch(literal) && Unescape(literal) == text;
            if (!ok)
            {
                failures.Add(unit.ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        Assert.True(failures is [], "units that do not make a safe literal: " + string.Join(' ', failures));
    }

    [Fact]
    public void Of_EveryUnitInOneLongText_StaysInsideOneLiteralAndRoundTrips()
    {
        for (int start = 0; start <= 0xFFFF; start += 4096)
        {
            string text = string.Concat(Enumerable.Range(start, 4096).Select(unit => (char)unit));

            string literal = CSharpLiteral.Of(text);

            Assert.Matches(_shape, literal);
            Assert.Equal(text, Unescape(literal));
        }
    }

    [Fact]
    public void Of_HostileTexts_StayInsideOneLiteralAndRoundTrip()
    {
        List<string> failures = [];
        foreach (string text in Hostile)
        {
            string literal = CSharpLiteral.Of(text);
            if (!_shape.IsMatch(literal) || Unescape(literal) != text)
            {
                failures.Add(literal);
            }
        }

        Assert.True(failures is [], "hostile texts that leave the literal: " + string.Join(' ', failures));
    }

    [Fact]
    public void Of_APlainText_IsKeptAsItIs()
    {
        Assert.Equal("\"Order.Description (1) a=b, c; d/e #f [g] *? !@ + -\"", CSharpLiteral.Of("Order.Description (1) a=b, c; d/e #f [g] *? !@ + -"));
        Assert.Equal("\"\"", CSharpLiteral.Of(string.Empty));
    }

    [Fact]
    public void Of_ATextOfTheLimit_Works_AndOneMoreUnitIsRefused()
    {
        string atLimit = new('"', CSharpLiteral.MaxUnits);
        string over = new('a', CSharpLiteral.MaxUnits + 1);

        Assert.Equal(4096, CSharpLiteral.MaxUnits);
        Assert.True(CSharpLiteral.TryOf(atLimit, out string literal));
        Assert.Matches(_shape, literal);
        Assert.Equal(atLimit, Unescape(literal));

        Assert.False(CSharpLiteral.TryOf(over, out string refused));
        Assert.Empty(refused);
        _ = Assert.Throws<ArgumentException>(() => CSharpLiteral.Of(over));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-1, "-1")]
    [InlineData(7, "7")]
    [InlineData(int.MinValue, "-2147483648")]
    [InlineData(int.MaxValue, "2147483647")]
    public void Of_ANumber_IsItsInvariantDecimalText(int number, string expected) =>
        Assert.Equal(expected, CSharpLiteral.Of(number));

    [Fact]
    public void Of_ANullText_Throws() =>
        _ = Assert.Throws<ArgumentNullException>(() => CSharpLiteral.Of(text: null!));
}
