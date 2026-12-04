using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Output;

// An answer the writer spilled already, given back to it with the notes of the tabs at its end, is never spilled again:
// the line stays within the cap, ends with the notes, and keeps the tail of its own spill (the same file, the same
// number); no new file is written. A list of more items than the writer shows keeps "; +k more: <path>, uicheck more N
// --from 10", a spilled line keeps " … (spilled <path>; uicheck more N)", and the readers still read them with the notes
// taken off. An answer with a tail and no notes is the answer as it was.
public sealed class AnswerWriterOneSpillTests
{
    private const string Note = "; opened tab t2 http://h.example/child";

    private const string Save = "POST /api/save 200 15 B";

    // Notes longer than the room a spilled line leaves under the cap, so the line does not fit with them.
    private static readonly string _longNotes = Note + "; opened tab t3 http://h.example/" + new string('c', 300);

    private static string[] Files(string directory) =>
        Directory.Exists(directory) ? [.. Directory.GetFiles(directory).Order(StringComparer.Ordinal)] : [];

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Net rows, each long, so the list fills the cap.
    private static string[] LongRows(int count) =>
        [.. Enumerable.Range(0, count).Select(index => "GET /api/" + Number(index) + new string('x', 900) + " 200 15 B")];

    // ---- (a) a list near the cap ----

    // A net list of 12 long rows fills the cap; with a note of the tabs the line keeps the cap, ends with the note, keeps
    // the same tail of its spill (same path, same number), and no file is added.
    [Theory]
    [InlineData("net")]
    [InlineData("find")]
    public void List_NearTheCapWithANote_KeepsItsTailAndSpillsNoMore(string command)
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);
        Answer listed = writer.List(command, "matches", LongRows(12));
        string file = Assert.Single(Files(temp.Path));
        string tail = "; +2 more: " + file + ", uicheck more 1 --from 10";

        Answer noted = writer.LineKeepingEnd(listed.Line, Note, ExitCode.Ok, command);

        Assert.EndsWith(tail, listed.Line, StringComparison.Ordinal);
        Assert.InRange(listed.Line.Length, 7900, 8000);
        Assert.InRange(noted.Line.Length, 1, 8000);
        Assert.EndsWith(tail + Note, noted.Line, StringComparison.Ordinal);
        Assert.StartsWith("12 matches: GET /api/0", noted.Line, StringComparison.Ordinal);
        Assert.Equal([file], Files(temp.Path));
    }

    // The same with a session in the hint and a head of the caller's own (a table that let rows go).
    [Fact]
    public void Items_NearTheCapWithANote_KeepsItsTailWithTheSession()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, session: "s1");
        Answer listed = writer.Items("net", "12 matches, 3 older rows dropped", LongRows(12));
        string file = Assert.Single(Files(temp.Path));

        Answer noted = writer.LineKeepingEnd(listed.Line, Note, ExitCode.Ok, "net");

        Assert.InRange(noted.Line.Length, 1, 8000);
        Assert.EndsWith("; +2 more: " + file + ", uicheck more 1 --session s1 --from 10" + Note, noted.Line, StringComparison.Ordinal);
        Assert.StartsWith("12 matches, 3 older rows dropped: ", noted.Line, StringComparison.Ordinal);
        Assert.Equal([file], Files(temp.Path));
    }

    // ---- (b) a spilled line ----

    // A spilled tree with a note keeps " … (spilled <path>; uicheck more N)" with the note after it, no file is added, and
    // the spill field of the plan result names the first spill.
    [Fact]
    public async Task Line_SpilledWithNotes_KeepsItsTail_AndThePlanNamesTheFirstSpillAsync()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);
        string tree = "12 nodes " + new string('n', 20_000);
        Answer spilled = writer.Line(tree, ExitCode.Ok, "tree");
        string file = Assert.Single(Files(temp.Path));
        string tail = " … (spilled " + file + "; uicheck more 1)";

        Answer noted = writer.LineKeepingEnd(spilled.Line, _longNotes, ExitCode.Ok, "tree");
        ScriptHost host = new ScriptHost().On("get A", noted.Line);
        using JsonDocument document = JsonDocument.Parse(
            PlanResultFile.Bytes(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "get", ",\"addr\":\"A\",\"keep\":true"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken)));

        Assert.EndsWith(tail, spilled.Line, StringComparison.Ordinal);
        Assert.InRange(noted.Line.Length, 1, 8000);
        Assert.EndsWith(tail + _longNotes, noted.Line, StringComparison.Ordinal);
        Assert.StartsWith("12 nodes nnn", noted.Line, StringComparison.Ordinal);
        Assert.Equal([file], Files(temp.Path));
        Assert.Equal(tree, (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).TrimEnd('\n'));
        Assert.Equal(file + "; uicheck more 1", document.RootElement.GetProperty("steps")[0].GetProperty("spill").GetString());
    }

    // A line spilled under a small cap, given back with notes: still one spill, the tail and the notes at the end.
    [Fact]
    public void Line_SpilledAtTheCap_WithNotes_KeepsItsTail()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        Answer spilled = writer.Line(new string('y', 5000), ExitCode.Ok, "get");
        string file = Assert.Single(Files(temp.Path));

        Answer noted = writer.LineKeepingEnd(spilled.Line, _longNotes, ExitCode.Ok, "get");

        Assert.InRange(noted.Line.Length, 1, 1000);
        Assert.EndsWith(" … (spilled " + file + "; uicheck more 1)" + _longNotes, noted.Line, StringComparison.Ordinal);
        Assert.Equal([file], Files(temp.Path));
    }

    // ---- (c) the readers ----

    // A net answer of more rows than the writer shows, whose line fits with its note, reads with the note taken off: the
    // count, the listed matches and the rest in the spill.
    [Fact]
    public void Net_AListThatFitsWithItsNote_ReadsWithTheNoteTakenOff()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);
        Answer listed = writer.List("net", "matches", [.. Enumerable.Repeat(Save, 12)]);

        Answer noted = writer.LineKeepingEnd(listed.Line, Note, ExitCode.Ok, "net");
        string own = TabNoteReader.Without(noted.Line);
        NetReading? reading = NetAnswerReader.Read(own, path: null);

        Assert.Equal(listed.Line + Note, noted.Line);
        Assert.Equal(listed.Line, own);
        Assert.NotNull(reading);
        Assert.Equal((12, 10), (reading.Count, reading.Matches.Count));
        _ = Assert.Single(Files(temp.Path));
    }

    // ---- (d) no notes ----

    // A spilled line and a spilled list given back with no notes are the answers as they were, byte for byte, and no
    // file is added.
    [Fact]
    public void Spilled_GivenBackWithNoNotes_IsTheAnswerAsItWas()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);
        Answer spilled = writer.Line(new string('z', 20_000), ExitCode.CheckFalse, "get");
        Answer again = writer.LineKeepingEnd(spilled.Line, string.Empty, ExitCode.CheckFalse, "get");
        Answer listed = writer.List("net", "matches", LongRows(12));
        Answer listedAgain = writer.LineKeepingEnd(listed.Line, string.Empty, ExitCode.Ok, "net");

        Assert.Equal(spilled, again);
        Assert.Equal(listed, listedAgain);
        Assert.Equal(2, Files(temp.Path).Length);
    }

    // ---- what is not a spill of the last answer ----

    // A text that only ends like the tail of an earlier answer, with another answer written between, is a text of its
    // own: it spills when it does not fit.
    [Fact]
    public void Line_EndingWithTheTailOfAnOlderAnswer_SpillsAsItsOwn()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        Answer spilled = writer.Line(new string('y', 5000), ExitCode.Ok, "get");
        _ = writer.Line("ok", ExitCode.Ok, "get");

        Answer noted = writer.LineKeepingEnd(spilled.Line, _longNotes, ExitCode.Ok, "get");

        string[] files = Files(temp.Path);
        Assert.Equal(2, files.Length);
        Assert.InRange(noted.Line.Length, 1, 1000);
        Assert.EndsWith(" … (spilled " + files[1] + "; uicheck more 2)" + _longNotes, noted.Line, StringComparison.Ordinal);
    }
}
