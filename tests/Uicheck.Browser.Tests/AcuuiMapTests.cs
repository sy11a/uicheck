using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Browser.Tests;

// map: the views, fields and actions of a screen.
public sealed partial class AcuuiMapTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"\(spilled (?<path>[^;]+); uicheck more (?<seq>\d+)\)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Spill { get; }

    [Fact]
    public async Task Map_AScreen_AnswersTheSummaryLineAsync()
    {
        HostReply reply = await _lab.AskAsync("m-sum", "map", "SO301000");

        Assert.Equal(0, reply.Code);
        Assert.Equal("SO301000: 2 views, 17 fields; top: Order(10) Details(7)", reply.Line);
    }

    // The header container of this screen has no graph view: its fields come under the view they name.
    [Fact]
    public async Task Map_AHeaderWithoutAGraphView_CountsItsFieldsUnderTheirViewAsync()
    {
        HostReply reply = await _lab.AskAsync("m-header", "map", "HD301000");

        Assert.Equal(0, reply.Code);
        Assert.Equal("HD301000: 2 views, 4 fields; top: Schedule(3) Details(1)", reply.Line);
    }

    [Fact]
    public async Task Map_OnAScreenPage_AnswersTheSameSummaryAsync()
    {
        _ = await _lab.AskAsync("m-page", "open", "AR301000");

        HostReply reply = await _lab.AskAsync("m-page", "map", "AR301000");

        Assert.Equal(0, reply.Code);
        Assert.Equal("AR301000: 2 views, 17 fields; top: Invoice(11) Transactions(6)", reply.Line);
    }

    [Fact]
    public async Task Map_AMapOverTwentyLines_SpillsAndTheSequenceNamesTheFileAsync()
    {
        HostReply reply = await _lab.AskAsync("m-spill", "map", "UT100000");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("UT100000: 2 views, 23 fields; top: Doc(22) Lines(1) (spilled ", reply.Line, StringComparison.Ordinal);
        Match spill = Spill.Match(reply.Line);
        Assert.True(spill.Success, reply.Line);
        string path = spill.Groups["path"].Value;
        Assert.StartsWith(_lab.StatePath, path, StringComparison.Ordinal);
        Assert.True(File.Exists(path), path);
        string name = Path.GetFileName(path);
        Assert.Equal(
            int.Parse(spill.Groups["seq"].Value, CultureInfo.InvariantCulture),
            int.Parse(name[..name.IndexOf('-', StringComparison.Ordinal)], CultureInfo.InvariantCulture));

        string[] lines = (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Split('\n');
        // 23 fields, the actions line, then the three net routes.
        Assert.Equal(27, lines.Length);
        Assert.Equal("actions: Save", lines[^4]);
        Assert.Contains(lines, line => line.StartsWith("Doc.F01 edDoc-F01 p\"Field 01\"", StringComparison.Ordinal));

        // `uicheck more <seq>` is local to the cli: it reads the out directory of the session.
        int seq = int.Parse(spill.Groups["seq"].Value, CultureInfo.InvariantCulture);
        Answer more = More.Read(Path.GetDirectoryName(path)!, seq, from: 0);

        Assert.Equal(ExitCode.Ok, more.Code);
        Assert.Contains("Doc.F01 edDoc-F01 p\"Field 01\"", more.Line, StringComparison.Ordinal);
        Assert.Contains("actions: Save", more.Line, StringComparison.Ordinal);
    }

    // The spill ends with the net routes of the screen on the site, after the actions line. The lab site
    // is at the root of its origin: the base of the glob is empty.
    [Fact]
    public async Task Map_ASpill_EndsWithTheNetRoutesAfterTheActionsAsync()
    {
        HostReply reply = await _lab.AskAsync("m-routes", "map", "UT100000");

        Assert.Equal(0, reply.Code);
        Match spill = Spill.Match(reply.Line);
        Assert.True(spill.Success, reply.Line);
        string[] lines = (await File.ReadAllTextAsync(spill.Groups["path"].Value, TestContext.Current.CancellationToken)).Split('\n');

        Assert.Equal("actions: Save", lines[^4]);
        Assert.Equal(
            [
                "net '/ui/screen/UT100000': the POST of a load or a save (a tab click sends none)",
                "net field: fieldStates.<View>[i].fieldState.value; fieldStates.<View>[i].fieldName names i; "
                    + "a lookup: .value.id, .value.text",
                "net cell: controlsData.<View>.rows[r].cells.<Field>.value (r from 0; a lookup: .value.id; "
                    + "past the last row: missing)",
            ],
            lines[^3..]);
    }

    [Fact]
    public async Task Map_ASmallMap_DoesNotSpillAsync()
    {
        HostReply reply = await _lab.AskAsync("m-nospill", "map", "SO301000");

        Assert.DoesNotContain("spilled", reply.Line, StringComparison.Ordinal);
    }

    // A map of 20 or fewer lines answers the summary alone: no spill, no route.
    [Fact]
    public async Task Map_ASmallMap_AnswersTheSummaryWithoutRoutesAsync()
    {
        HostReply reply = await _lab.AskAsync("m-noroutes", "map", "SO301000");

        Assert.Equal(0, reply.Code);
        Assert.Equal("SO301000: 2 views, 17 fields; top: Order(10) Details(7)", reply.Line);
        Assert.DoesNotContain("(spilled", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("net ", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("ui/screen", reply.Line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("map")]
    [InlineData("map", "bad id")]
    [InlineData("map", "so301000")]
    [InlineData("map", "SO301000", "AR301000")]
    public async Task Map_NoScreenId_IsUsageCode2Async(params string[] command)
    {
        HostReply reply = await _lab.AskAsync("m-usage", command);

        Assert.Equal(2, reply.Code);
        Assert.StartsWith("usage:", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Map_AScreenWithoutAWrapper_IsCode3Async()
    {
        HostReply reply = await _lab.AskAsync("m-none", "map", "ZZ999999");

        Assert.Equal(3, reply.Code);
        Assert.Equal("no wrapper for ZZ999999", reply.Line);
    }
}
