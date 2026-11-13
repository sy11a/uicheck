using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Browser.Tests;

// The direct answer of the layer (the rows of a grid view) answers the address alone: a second argument is
// the usage line of the command, exit 2, and the address is not read another way (#34). The word screen of
// the fixture shows the word Details once next to the grid of that view: the core would find it.
public sealed class AcuuiDirectArgsTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string OneArgument = "get takes one argument for this address";

    private readonly LabHost _lab = fixture.Lab;

    private string JournalPath(string session) => Path.Combine(_lab.StatePath, "journal", session + ".jsonl");

    [Fact]
    public async Task Get_AGridViewAlone_IsTheRowCountOfTheLayerAsync()
    {
        _ = await _lab.AskAsync("d-alone", "open", "WORDS001");

        HostReply rows = await _lab.AskAsync("d-alone", "get", "Details");

        Assert.Equal(0, rows.Code);
        Assert.Equal("3 rows", rows.Line);
    }

    [Theory]
    [InlineData("d-text", "text")]
    [InlineData("d-same", "Details")]
    [InlineData("d-more", "text", "more")]
    public async Task Get_AGridViewWithMoreArguments_IsTheUsageLineCode2AndRequestsNoMoreThanTheLayerAsync(string session, params string[] more)
    {
        _ = await _lab.AskAsync(session, "open", "WORDS001");
        int before = _lab.Fixture.RequestedPaths.Count;
        HostReply rows = await _lab.AskAsync(session, "get", "Details");
        string[] alone = [.. _lab.Fixture.RequestedPaths.Skip(before)];
        int requests = _lab.Fixture.RequestedPaths.Count;

        HostReply reply = await _lab.AskAsync(session, ["get", "Details", .. more]);

        Assert.Equal("3 rows", rows.Line);
        Assert.Equal(2, reply.Code);
        Assert.Equal(OneArgument, reply.Line);

        // The page has no build marker, so the layer keeps no wrapper and asks for it on every get: the
        // refused step asks the fixture for what the get of the address alone asks for, and nothing more.
        Assert.Equal("/ui/wrappers/WORDS001", Assert.Single(alone));
        Assert.Equal(alone, _lab.Fixture.RequestedPaths.Skip(requests), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Get_AGridViewWithASecondArgument_LeavesTheAddressOfTheStepUnsetAsync()
    {
        const string session = "d-addr";
        _ = await _lab.AskAsync(session, "open", "WORDS001");
        _ = await _lab.AskAsync(session, "get", "Details");
        _ = await _lab.AskAsync(session, "get", "Details", "text");

        string[] lines = await File.ReadAllLinesAsync(JournalPath(session), TestContext.Current.CancellationToken);

        Assert.Equal(3, lines.Length);
        using JsonDocument alone = JsonDocument.Parse(lines[1]);
        using JsonDocument refused = JsonDocument.Parse(lines[2]);
        Assert.Equal("Details", alone.RootElement.GetProperty("addr").GetString());
        Assert.Equal("get", refused.RootElement.GetProperty("cmd").GetString());
        Assert.Equal(2, refused.RootElement.GetProperty("code").GetInt32());
        Assert.Equal(OneArgument, refused.RootElement.GetProperty("answer").GetString());
        Assert.Equal(JsonValueKind.Null, refused.RootElement.GetProperty("addr").ValueKind);
    }

    [Fact]
    public async Task Get_AGridViewAloneAfterTheRefusal_IsStillTheRowCountAsync()
    {
        _ = await _lab.AskAsync("d-after", "open", "WORDS001");
        _ = await _lab.AskAsync("d-after", "get", "Details", "text");

        HostReply rows = await _lab.AskAsync("d-after", "get", "Details");

        Assert.Equal(0, rows.Code);
        Assert.Equal("3 rows", rows.Line);
    }

    [Fact]
    public async Task Park_AJournalHoldingTheRefusedStep_IsRefusedWithTheStepAndExit2Async()
    {
        const string session = "d-park";
        _ = await _lab.AskAsync(session, "open", "WORDS001");
        _ = await _lab.AskAsync(session, "get", "Details", "text");
        string parkDir = Path.Combine(_lab.StatePath, "no-park");

        Answer answer = ParkCommand.Run(new ParkArguments
        {
            Site = "lab",
            ParkDir = parkDir,
            StateDirectory = _lab.StatePath,
            JournalPath = JournalPath(session),
            Journal = session,
            Name = "DirectArgs",
            Version = "1",
        });

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("step 2 failed in the journal: exit 2", answer.Line);
        Assert.False(Directory.Exists(parkDir));
    }
}
