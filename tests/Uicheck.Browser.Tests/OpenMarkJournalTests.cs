using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// open, mark and the journal of the host, against the fixture (decision 0002 B6, B8).
public sealed partial class OpenMarkJournalTests : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab;

    public OpenMarkJournalTests(LoggedInLab fixture) => _lab = fixture.Lab;

    [GeneratedRegex(@"^opened http://127\.0\.0\.1:\d+/ build=p""b1""$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OpenedRoot { get; }

    [Fact]
    public async Task Open_Root_AnswersShownUrlAndBuildCode0Async()
    {
        HostReply reply = await _lab.AskAsync("open-root", "open", "/");

        Assert.Equal(0, reply.Code);
        Assert.Matches(OpenedRoot, reply.Line);
    }

    [Fact]
    public async Task Open_UrlWithQueryAndFragment_ShowsNeitherAsync()
    {
        HostReply reply = await _lab.AskAsync("open-query", "open", "/?token=hunter2#frag");

        Assert.Equal(0, reply.Code);
        Assert.DoesNotContain("hunter2", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("frag", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain('?', reply.Line);
    }

    [Fact]
    public async Task Open_NotFoundPage_ShowsStatus404Async()
    {
        HostReply reply = await _lab.AskAsync("open-404", "open", "/no-such-page");

        Assert.Equal(0, reply.Code);
        Assert.Contains(" status=404", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_SiteDown_AnswersSiteUnavailableCode3Async()
    {
        HostReply reply = await _lab.AskAsync("open-down", "open", "http://127.0.0.1:1/");

        Assert.Equal(3, reply.Code);
        Assert.StartsWith("site unavailable: ", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_NotHttp_AnswersUsageCode2Async()
    {
        HostReply reply = await _lab.AskAsync("open-ftp", "open", "ftp://example.invalid/x");

        Assert.Equal(2, reply.Code);
    }

    [Fact]
    public async Task Mark_Twice_CountsFromOneAsync()
    {
        HostReply first = await _lab.AskAsync("mark-count", "mark");
        HostReply second = await _lab.AskAsync("mark-count", "mark");

        Assert.Equal("mark 1", first.Line);
        Assert.Equal("mark 2", second.Line);
        Assert.Equal(0, second.Code);
    }

    [Fact]
    public async Task Mark_ResetsNetAndErrorsAsync()
    {
        _ = await _lab.AskAsync("mark-reset", "open", "/__errors");
        HostReply before = await _lab.AskAsync("mark-reset", "errors");
        _ = await _lab.AskAsync("mark-reset", "mark");
        HostReply after = await _lab.AskAsync("mark-reset", "errors");
        HostReply net = await _lab.AskAsync("mark-reset", "net", "*");

        Assert.Equal(1, before.Code);
        Assert.Equal("0 console, 0 page errors since mark 1", after.Line);
        Assert.Equal(0, after.Code);
        Assert.StartsWith("0 matches", net.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Journal_OneLinePerBrowserCommand_PingNotWritten_FileOwnerOnlyAsync()
    {
        const string session = "journal-s";
        _ = await _lab.AskAsync(session, "ping");
        _ = await _lab.AskAsync(session, "open", "/");
        _ = await _lab.AskAsync(session, "mark");
        HostReply click = await _lab.AskAsync(session, "act", "css:#btn-save");

        string path = Path.Combine(_lab.StatePath, "journal", session + ".jsonl");
        string[] lines = await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(3, lines.Length);
        using JsonDocument open = JsonDocument.Parse(lines[0]);
        Assert.Equal("open", open.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("/", open.RootElement.GetProperty("args")[0].GetString());
        Assert.Equal(JsonValueKind.Null, open.RootElement.GetProperty("addr").ValueKind);
        Assert.Equal(0, open.RootElement.GetProperty("code").GetInt32());
        Assert.Equal(0, open.RootElement.GetProperty("mark").GetInt32());
        Assert.StartsWith("opened ", open.RootElement.GetProperty("answer").GetString(), StringComparison.Ordinal);
        Assert.True(DateTimeOffset.TryParse(open.RootElement.GetProperty("t").GetString(), CultureInfo.InvariantCulture, out _));

        using JsonDocument mark = JsonDocument.Parse(lines[1]);
        Assert.Equal("mark", mark.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("mark 1", mark.RootElement.GetProperty("answer").GetString());
        Assert.Equal(1, mark.RootElement.GetProperty("mark").GetInt32());

        using JsonDocument act = JsonDocument.Parse(lines[2]);
        Assert.Equal("act", act.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("css:#btn-save", act.RootElement.GetProperty("addr").GetString());
        Assert.Equal("css=#btn-save", act.RootElement.GetProperty("locator").GetString());
        Assert.Equal(click.Line, act.RootElement.GetProperty("answer").GetString());
        Assert.Equal(1, act.RootElement.GetProperty("mark").GetInt32());

        Assert.True(
            OperatingSystem.IsWindows() || File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
            "the journal is owner-only");
    }
}
