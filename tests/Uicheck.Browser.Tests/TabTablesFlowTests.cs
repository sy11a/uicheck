using System.Globalization;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The bounds of the tables of a tab through the host. A net table past 5000 rows lets its oldest rows go: net says so
// after its count ("5000 matches, 120 older rows dropped"), net --all-tabs sums the rows every tab let go, mark resets
// the count, and a plan step that expects a count of such an answer does not pass. The errors of a tab past 1000 are
// counted whole: errors answers the true counts, says how many texts it let go, exits 1, and a plan step reads the true
// counts. The rows are fed to the tables of the session's tabs through the probe of the lab (a page asking for thousands
// of requests would take the time of the suite); the errors are the console's and the page's of the flood page. An
// answer that spills keeps the notes of the tabs in its visible part.
public sealed class TabTablesFlowTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Child => Origin(_lab) + FixtureServer.TabsChildPath;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // Feeds failed requests at /fed/<n> to the table of an open tab of the session, from the number given; answers the
    // fed rows the table still holds and the rows it let go, as "<kept> <dropped>".
    private async Task<(int Kept, int Dropped)> FeedAsync(string session, int tab, int from, int count)
    {
        string origin = Origin(_lab);
        _lab.Probe = (host, _) =>
        {
            SessionBrowser browser = host.Browser as SessionBrowser ?? throw new InvalidOperationException("no browser of tabs");
            NetRecorder table = browser.Tabs.Open[tab].Net;
            for (int index = from; index < from + count; index++)
            {
                table.FailRequest(FedRequest.Make(origin + "/fed/" + index.ToString(CultureInfo.InvariantCulture)), long.MaxValue);
            }

            int kept = table.Entries.Count(entry => entry.Url.AbsolutePath.StartsWith("/fed/", StringComparison.Ordinal));
            return Task.FromResult(new Answer(string.Create(CultureInfo.InvariantCulture, $"{kept} {table.Dropped}"), ExitCode.Ok));
        };

        HostReply fed = await AskAsync(session, "__probe");
        Assert.True(fed.Code is 0, fed.Line);
        string[] words = fed.Line.Split(' ');
        return (int.Parse(words[0], CultureInfo.InvariantCulture), int.Parse(words[1], CultureInfo.InvariantCulture));
    }

    // The head of a net answer of a table that let rows go.
    private static string Head(int matches, int dropped) =>
        string.Create(CultureInfo.InvariantCulture, $"{matches} {(matches is 1 ? "match" : "matches")}, {dropped} older {(dropped is 1 ? "row" : "rows")} dropped");

    private async Task OpenAsync(string session, string path)
    {
        HostReply open = await AskAsync(session, "open", path);
        Assert.True(open.Code is 0, open.Line);
    }

    // The count comes first, the rows the table let go right after it, then the matches it kept, oldest first; the
    // words say one row and many rows apart, and an answer with no match still says them. Mark resets the count.
    [Fact]
    public async Task Net_PastTheMostRows_SaysTheRowsItLetGoAfterTheCountAsync()
    {
        const string s = "tables-net";
        await OpenAsync(s, FixtureServer.TabsPath);
        Assert.Equal(0, (await AskAsync(s, "mark")).Code);

        (int kept, int dropped) = await FeedAsync(s, 0, 0, TabTables.MaxNetRows + 1);
        HostReply one = await AskAsync(s, "net", "*fed*");
        (int keptMany, int droppedMany) = await FeedAsync(s, 0, TabTables.MaxNetRows + 1, 119);
        HostReply many = await AskAsync(s, "net", "*fed*");
        HostReply none = await AskAsync(s, "net", "*nothing-matches*");
        HostReply mark = await AskAsync(s, "mark");
        HostReply after = await AskAsync(s, "net", "*fed*");

        Assert.Equal((TabTables.MaxNetRows, 1), (kept, dropped));
        Assert.Equal(0, one.Code);
        Assert.StartsWith(Head(kept, dropped) + ": GET /fed/1 failed; GET /fed/2 failed", Own(one.Line), StringComparison.Ordinal);
        Assert.Equal((TabTables.MaxNetRows, 120), (keptMany, droppedMany));
        Assert.StartsWith(Head(keptMany, droppedMany) + ": GET /fed/120 failed; ", Own(many.Line), StringComparison.Ordinal);
        Assert.Contains("; +4990 more: ", many.Line, StringComparison.Ordinal);
        Assert.Equal(("0 matches, 120 older rows dropped", 0), (Own(none.Line), none.Code));
        Assert.Equal(0, mark.Code);
        Assert.Equal(("0 matches", 0), (Own(after.Line), after.Code));
    }

    // --all-tabs sums the rows every open tab let go; the current tab alone says its own.
    [Fact]
    public async Task Net_AllTabs_SumsTheRowsEveryTabLetGoAsync()
    {
        const string s = "tables-all";
        await OpenAsync(s, FixtureServer.TabsPath);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#open")).Code);
        _ = await TabsUntilAsync(_lab, s, "2 tabs,");
        Assert.Equal(0, (await AskAsync(s, "mark")).Code);

        (int firstKept, int firstDropped) = await FeedAsync(s, 0, 0, TabTables.MaxNetRows + 1);
        (int secondKept, int secondDropped) = await FeedAsync(s, 1, 0, TabTables.MaxNetRows + 2);
        HostReply all = await AskAsync(s, "net", "--all-tabs", "*fed*");
        HostReply current = await AskAsync(s, "net", "*fed*");

        Assert.True(firstDropped >= 1 && secondDropped >= 2, string.Create(CultureInfo.InvariantCulture, $"{firstDropped} {secondDropped}"));
        Assert.Equal(0, all.Code);
        Assert.StartsWith(Head(firstKept + secondKept, firstDropped + secondDropped) + ": t1 GET /fed/", Own(all.Line), StringComparison.Ordinal);
        Assert.StartsWith(Head(firstKept, firstDropped) + ": GET /fed/", Own(current.Line), StringComparison.Ordinal);
    }

    // A plan step that expects the count of the rows a table kept does not pass: the count is not the count of every
    // request. After a mark the same step passes on the empty table.
    [Fact]
    public async Task Plan_ANetCountOnATableThatLetRowsGo_DoesNotPassAsync()
    {
        const string s = "tables-plan";
        await OpenAsync(s, FixtureServer.TabsPath);
        Assert.Equal(0, (await AskAsync(s, "mark")).Code);
        (int kept, int dropped) = await FeedAsync(s, 0, 0, TabTables.MaxNetRows + 3);
        string count = kept.ToString(CultureInfo.InvariantCulture);

        PlanRunResult dropping = await LabPlan.RunAsync(
            _lab, s, "{\"id\":\"s1\",\"cmd\":\"net\",\"glob\":\"*fed*\",\"expect\":{\"count\":" + count + "}}", Ct);
        PlanRunResult marked = await LabPlan.RunAsync(
            _lab, s, "{\"id\":\"s1\",\"cmd\":\"mark\"},{\"id\":\"s2\",\"cmd\":\"net\",\"glob\":\"*fed*\",\"expect\":{\"count\":0}}", Ct);

        Assert.True(dropped >= 3, dropped.ToString(CultureInfo.InvariantCulture));
        StepRecord record = Assert.Single(dropping.Records);
        Assert.Equal(("fail", "net"), (PlanRunner.Status(record.Status), record.Why));
        Assert.StartsWith(Head(kept, dropped), record.Answer, StringComparison.Ordinal);
        Assert.Equal(["s1 pass", "s2 pass"], marked.Records.Select(step => step.Step.Id + " " + PlanRunner.Status(step.Status)), StringComparer.Ordinal);
    }

    // Past 1000 errors the counts stay true: errors answers every console and page error, says how many texts it let go
    // (the oldest), lists the oldest kept, and exits 1; a plan reads the true counts. Mark clears the counts.
    [Fact]
    public async Task Errors_PastTheMost_CountsEveryErrorAndSaysTheTextsItLetGoAsync()
    {
        const string s = "tables-errors";
        await OpenAsync(s, FixtureServer.TabsFloodPath);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#errors")).Code);
        const string Counted = "1003 console, 2 page errors since mark ";

        long began = TimeProvider.System.GetTimestamp();
        HostReply errors;
        while (true)
        {
            errors = await AskAsync(s, "errors");
            if (Own(errors.Line).StartsWith(Counted, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        PlanRunResult plan = await LabPlan.RunAsync(
            _lab,
            s,
            "{\"id\":\"s1\",\"cmd\":\"errors\",\"expect\":{\"console\":1003,\"page\":2}},{\"id\":\"s2\",\"cmd\":\"errors\",\"expect\":{\"console\":1000,\"page\":2}}",
            Ct);
        HostReply mark = await AskAsync(s, "mark");
        HostReply cleared = await AskAsync(s, "errors");

        Assert.Equal((FixtureServer.TabsFloodConsoleErrors, FixtureServer.TabsFloodPageErrors), (1003, 2));
        Assert.Equal(1, errors.Code);
        Assert.StartsWith(Counted, Own(errors.Line), StringComparison.Ordinal);
        Assert.Contains("; 5 error texts not kept; console: p\"flood error 5\"; console: p\"flood error 6\"", errors.Line, StringComparison.Ordinal);
        Assert.Equal(
            ["s1 pass", "s2 fail errors"],
            plan.Records.Select(step => step.Step.Id + " " + PlanRunner.Status(step.Status) + (step.Why is null ? string.Empty : " " + step.Why)),
            StringComparer.Ordinal);
        Assert.Equal(0, mark.Code);
        Assert.Equal(0, cleared.Code);
        Assert.StartsWith("0 console, 0 page errors since mark ", Own(cleared.Line), StringComparison.Ordinal);
        Assert.DoesNotContain("not kept", cleared.Line, StringComparison.Ordinal);
    }

    // An answer over the cap whose gesture opened a tab: the visible part ends with the tail of the spill, then the note
    // of the tab, within the cap. The answer spills once: its one spill holds the answer and the note, the line names one
    // spill, and the out directory holds that one spill of the command.
    [Fact]
    public async Task Spill_AnAnswerOverTheCap_KeepsTheNoteOfTheTabVisibleAsync()
    {
        const string s = "tables-spill";
        await OpenAsync(s, FixtureServer.TabsPath);
        string selector = "css:#open" + string.Concat(Enumerable.Repeat(",#nothing-here", 700));

        HostReply act = await AskAsync(s, "act", selector);

        Assert.Equal(0, act.Code);
        Assert.True(act.Line.Length <= 8000, act.Line.Length.ToString(CultureInfo.InvariantCulture));
        string[] notes = Notes(act.Line);
        string note = Assert.Single(notes);
        Assert.Equal("opened tab t2 " + Child, note.EndsWith(" loading", StringComparison.Ordinal) ? note[..^" loading".Length] : note);
        string own = Own(act.Line);
        Assert.StartsWith("clicked css:#open,#nothing-here", own, StringComparison.Ordinal);
        int at = own.LastIndexOf(" … (spilled ", StringComparison.Ordinal);
        Assert.True(at > 0, own[^200..]);
        string spill = own[(at + " … (spilled ".Length)..own.LastIndexOf("; uicheck more ", StringComparison.Ordinal)];
        string text = (await File.ReadAllTextAsync(spill, Ct)).TrimEnd('\n');
        Assert.StartsWith("clicked " + selector, text, StringComparison.Ordinal);
        Assert.EndsWith("; " + note, text, StringComparison.Ordinal);
        Assert.Equal(at, own.IndexOf(" … (spilled ", StringComparison.Ordinal));
        Assert.Equal([spill], Directory.GetFiles(Path.GetDirectoryName(spill)!, "*-act.txt"));
    }
}
