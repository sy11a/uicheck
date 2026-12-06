using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The label fallback: the wrapper lists an id the page does not have; the label finds the field.
// And the untrusted text: no raw control or invisible character and no unquoted display name reaches an answer.
public sealed partial class AcuuiLabelFallbackTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("spilled (?<path>[^;]+);", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Spilled { get; }

    [Fact]
    public async Task SetThenGet_AFieldWithoutAnIdOnThePage_IsFoundByLabelAsync()
    {
        _ = await _lab.AskAsync("l-label", "open", "AR301000");

        HostReply set = await _lab.AskAsync("l-label", "set", "Invoice.DocDesc", "by label");
        HostReply get = await _lab.AskAsync("l-label", "get", "Invoice.DocDesc");

        Assert.Equal(0, set.Code);
        Assert.Equal("set Invoice.DocDesc=\"by label\"", set.Line);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"by label\"", get.Line);
    }

    [Fact]
    public async Task Act_AFieldFoundByLabel_ClicksItAsync()
    {
        _ = await _lab.AskAsync("l-act", "open", "AR301000");

        HostReply reply = await _lab.AskAsync("l-act", "act", "Invoice.DocDesc");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("clicked ", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_AFieldWithAnIdOnThePage_StillUsesTheIdAsync()
    {
        _ = await _lab.AskAsync("l-id", "open", "AR301000");

        HostReply reply = await _lab.AskAsync("l-id", "get", "Invoice.Status");

        Assert.Equal("p\"Balanced\"", reply.Line);
    }

    [Fact]
    public async Task Answers_AHostileDisplayName_NeverCarryRawOrUnquotedTextAsync()
    {
        HostReply open = await _lab.AskAsync("l-bad", "open", "UT100000");
        HostReply set = await _lab.AskAsync("l-bad", "set", "Doc.Memo", "v1");
        HostReply get = await _lab.AskAsync("l-bad", "get", "Doc.Memo");
        HostReply act = await _lab.AskAsync("l-bad", "act", "Doc.Memo");
        HostReply map = await _lab.AskAsync("l-bad", "map", "UT100000");

        foreach (HostReply reply in new[] { open, set, get, act, map })
        {
            Assert.Equal(0, reply.Code);
            AssertClean(reply.Line);
        }

        Assert.Equal("p\"v1\"", get.Line);

        // The spill file: lines of the map, the display name only inside the quote.
        string path = Spilled.Match(map.Line).Groups["path"].Value;
        string text = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        foreach (string line in text.Split('\n'))
        {
            AssertClean(line);
        }

        string memo = text.Split('\n').Single(line => line.StartsWith("Doc.Memo ", StringComparison.Ordinal));
        Assert.StartsWith("Doc.Memo edDoc-Memo p\"Say ", memo, StringComparison.Ordinal);
        Assert.EndsWith("\"", memo, StringComparison.Ordinal);
    }

    // Printable ASCII only: a control, format, private-use or surrogate code point is escaped, and the
    // words of the display name appear only after the p" of a quote.
    private static void AssertClean(string line)
    {
        foreach (char character in line)
        {
            Assert.True(character is >= ' ' and <= '~', $"raw character U+{(int)character:X4} in: {line}");
        }

        int say = line.IndexOf("Say", StringComparison.Ordinal);
        int quote = line.IndexOf("p\"", StringComparison.Ordinal);
        Assert.True(say < 0 || (quote >= 0 && quote < say), line);
    }
}
