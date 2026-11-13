using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Fix #33: the answer of set echoes the value of the agent escaped and cut as page text is, without the marker of page
// content and neither trimmed nor collapsed: whatever the value holds, the answer stays on one line.
public sealed class SetEchoTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Desc = "css:#desc";

    private readonly LabHost _lab = fixture.Lab;

    private async Task<HostReply> SetAsync(string session, string value)
    {
        Assert.Equal(0, (await _lab.AskAsync(session, "open", "/")).Code);
        return await _lab.AskAsync(session, "set", Desc, value);
    }

    // A plain short value: the answer of before, byte for byte.
    [Theory]
    [InlineData("hello lab")]
    [InlineData("x")]
    [InlineData("")]
    public async Task Set_APlainShortValue_EchoesItAsBeforeAsync(string value)
    {
        HostReply reply = await SetAsync("set-plain", value);

        Assert.Equal(0, reply.Code);
        Assert.Equal("set css:#desc=\"" + value + "\"", reply.Line);
    }

    [Theory]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("a\\b", "\"a\\\\b\"")]
    [InlineData("one\r\ntwo\nthree\rfour", "\"one\\r\\ntwo\\nthree\\rfour\"")]
    [InlineData("a\u0001b\u001bc", "\"a\\u0001b\\u001bc\"")]
    [InlineData("tab\there", "\"tab\\there\"")]
    [InlineData("  two  spaces  ", "\"  two  spaces  \"")]
    public async Task Set_AValueThatMayNotReachAnAnswerRaw_IsEscapedNeitherTrimmedNorCollapsedAsync(string value, string echoed)
    {
        HostReply reply = await SetAsync("set-escaped", value);

        AssertEchoed(reply, echoed);
    }

    // The marks that reorder or hide the text: the right-to-left override, the right-to-left isolate, the zero-width
    // space.
    [Fact]
    public async Task Set_AValueWithBidiAndZeroWidthMarks_IsEscapedAsync()
    {
        string value = "a" + (char)0x202E + "b" + (char)0x2067 + "c" + (char)0x200B + "d";

        HostReply reply = await SetAsync("set-bidi", value);

        AssertEchoed(reply, "\"a\\u202eb\\u2067c\\u200bd\"");
    }

    private static void AssertEchoed(HostReply reply, string echoed)
    {
        Assert.Equal(0, reply.Code);
        Assert.Equal("set css:#desc=" + echoed, reply.Line);
        Assert.DoesNotContain('\n', reply.Line);
        Assert.DoesNotContain('\r', reply.Line);
        Assert.False(reply.Line.StartsWith("set css:#desc=p", StringComparison.Ordinal), reply.Line);
    }

    [Theory]
    [InlineData(80, "")]
    [InlineData(81, "…(+1)")]
    [InlineData(200, "…(+120)")]
    public async Task Set_AValueOverEightyCharacters_IsCutWithTheCountOfTheRestAsync(int length, string tail)
    {
        string value = new('v', length);

        HostReply reply = await SetAsync("set-long", value);

        Assert.Equal(0, reply.Code);
        Assert.Equal("set css:#desc=\"" + new string('v', 80) + tail + "\"", reply.Line);
    }

    // The escape counts in the cut, as in page text: 79 characters and a quote are 81 characters escaped.
    [Fact]
    public async Task Set_AnEscapeAtTheCut_IsDroppedWholeAndCountedAsync()
    {
        string value = new string('v', 79) + "\"";

        HostReply reply = await SetAsync("set-cut-escape", value);

        Assert.Equal("set css:#desc=\"" + new string('v', 79) + "…(+2)\"", reply.Line);
    }
}
