using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The bounds of the tables of a tab: past 5000 rows a net table lets its oldest row go and counts it (a request of that
// row stays out of the table from then on, and its waiters wake up); past 1000 errors a tab lets the oldest text go and
// keeps counting every error by its kind; a page held while the core makes one keeps its first 64 texts and counts the
// rest; a mark empties the tables and their counts. The recorder is fed directly; the errors come from a fake context.
public sealed class TabTablesTests
{
    private const string Base = "http://h.example/";

    // A list of the tabs of a fake context with its first page adopted as the current one.
    private static (TabList Tabs, FakeContext Context, FakePage First) Started()
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = tabs.Adopt(first.Page, current: true);
        return (tabs, context, first);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // A request of the page at /api/<name>.
    private static FakeBag Request(FakeBag frame, string name) => FakeNet.Request(frame, Base + "api/" + name);

    // The answer of a request.
    private static IResponse Response(FakeBag request) => (IResponse)FakeNet.Response(request).Self;

    // Feeds the table rows /api/<from> to /api/<to - 1>, each answered at once.
    private static void Answered(NetRecorder recorder, FakeBag frame, int from, int to)
    {
        for (int index = from; index < to; index++)
        {
            recorder.AddResponse(Response(Request(frame, Number(index))), long.MaxValue);
        }
    }

    private static string[] Paths(NetRecorder recorder) => [.. recorder.Entries.Select(entry => entry.Url.AbsolutePath)];

    // ---- the words ----

    [Fact]
    public void Bounds_AreFiveThousandRowsAndOneThousandErrors() =>
        Assert.Equal((5000, 1000), (TabTables.MaxNetRows, TabTables.MaxErrors));

    [Theory]
    [InlineData(1, ", 1 older row dropped")]
    [InlineData(2, ", 2 older rows dropped")]
    [InlineData(120, ", 120 older rows dropped")]
    public void NetDropped_SaysTheRowsInTheirNumber(int dropped, string words) =>
        Assert.Equal(words, TabTables.NetDropped(dropped));

    [Theory]
    [InlineData(1, "; 1 error text not kept")]
    [InlineData(2, "; 2 error texts not kept")]
    [InlineData(120, "; 120 error texts not kept")]
    public void ErrorsDropped_SaysTheTextsInTheirNumber(int dropped, string words) =>
        Assert.Equal(words, TabTables.ErrorsDropped(dropped));

    // ---- the net table ----

    // Past the most rows the oldest go, in order, each counted; up to the most nothing goes.
    [Fact]
    public void Net_PastTheMostRows_TheOldestGoAndAreCounted()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);

        Answered(recorder, frame, 0, TabTables.MaxNetRows);
        int atTheMost = recorder.Dropped;
        Answered(recorder, frame, TabTables.MaxNetRows, TabTables.MaxNetRows + 3);

        Assert.Equal(0, atTheMost);
        Assert.Equal(3, recorder.Dropped);
        string[] paths = Paths(recorder);
        Assert.Equal(TabTables.MaxNetRows, paths.Length);
        Assert.Equal("/api/3", paths[0]);
        Assert.Equal("/api/" + Number(TabTables.MaxNetRows + 2), paths[^1]);
    }

    // A request on its way also counts as a row: the one past the most lets the oldest go.
    [Fact]
    public void Net_ARequestOnItsWay_IsARowThatCountsTowardsTheMost()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        Answered(recorder, frame, 0, TabTables.MaxNetRows);

        recorder.AddRequest((IRequest)Request(frame, "flight").Self, long.MaxValue);

        Assert.Equal(1, recorder.Dropped);
        Assert.Equal(("/api/1", "/api/flight"), (Paths(recorder)[0], Paths(recorder)[^1]));
    }

    // One read gives the rows and the count of the same table: past the most, the oldest row kept is the one whose number
    // is the count; after a reset, no rows and no count.
    [Fact]
    public void Net_ARead_GivesTheRowsAndTheirCountTogether()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        Answered(recorder, frame, 0, TabTables.MaxNetRows + 4);

        (IReadOnlyList<NetEntry> rows, int dropped) = recorder.Read();
        recorder.Reset();
        (IReadOnlyList<NetEntry> empty, int none) = recorder.Read();

        Assert.Equal((TabTables.MaxNetRows, 4), (rows.Count, dropped));
        Assert.Equal("/api/4", rows[0].Url.AbsolutePath);
        Assert.Equal((0, 0), (empty.Count, none));
    }

    // Reads while rows keep coming past the most: every read gives a table whose oldest row is the one whose number is
    // its count, so the count never comes from another moment of the table than its rows.
    [Fact]
    public async Task Net_ReadsWhileRowsCome_NeverMixTwoMomentsAsync()
    {
        const int Coming = 20_000;
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        Answered(recorder, frame, 0, TabTables.MaxNetRows);
        IResponse[] answers = [.. Enumerable.Range(TabTables.MaxNetRows, Coming).Select(index => Response(Request(frame, Number(index))))];
        int writing = 1;
        Task writer = Task.Run(
            () =>
            {
                foreach (IResponse answer in answers)
                {
                    recorder.AddResponse(answer, long.MaxValue);
                }

                Volatile.Write(ref writing, 0);
            },
            TestContext.Current.CancellationToken);

        int during = 0;
        List<string> mixed = [];
        do
        {
            (IReadOnlyList<NetEntry> rows, int dropped) = recorder.Read();
            if (dropped is > 0 and < Coming)
            {
                during++;
            }

            string oldest = rows[0].Url.AbsolutePath;
            if (rows.Count != TabTables.MaxNetRows || oldest != "/api/" + Number(dropped))
            {
                mixed.Add(oldest + " with " + Number(dropped));
            }
        }
        while (Volatile.Read(ref writing) is 1);

        await writer;

        Assert.True(during > 0, "no read came while the rows came");
        Assert.Empty(mixed);
        Assert.Equal(Coming, recorder.Read().Dropped);
    }

    // A reset empties the table and its count; the count starts again from there.
    [Fact]
    public void Net_AReset_ClearsTheCount()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        Answered(recorder, frame, 0, TabTables.MaxNetRows + 5);

        recorder.Reset();
        int afterReset = recorder.Dropped;
        Answered(recorder, frame, 0, 2);

        Assert.Equal(0, afterReset);
        Assert.Equal(0, recorder.Dropped);
        Assert.Equal(["/api/0", "/api/1"], Paths(recorder));
    }

    // A row on its way that goes wakes its waiters; its answer and its failure that come later stay out of the table, and
    // so does the late failure of an answered row that went.
    [Fact]
    public void Net_ADroppedRow_WakesItsWaiters_AndItsLateEndStaysOut()
    {
        NetRecorder recorder = new();
        FakeBag frame = FakeNet.Frame(page: null);
        FakeBag settled = Request(frame, "settled");
        FakeBag flight = Request(frame, "flight");
        recorder.AddResponse(Response(settled), long.MaxValue);
        recorder.AddRequest((IRequest)flight.Self, long.MaxValue);
        Task waiter = recorder.Entries[1].Done;
        bool waitedBefore = waiter.IsCompleted;

        Answered(recorder, frame, 0, TabTables.MaxNetRows);
        recorder.AddResponse(Response(flight), long.MaxValue);
        recorder.FailRequest((IRequest)flight.Self, long.MaxValue);
        recorder.FailRequest((IRequest)settled.Self, long.MaxValue);

        Assert.False(waitedBefore);
        Assert.True(waiter.IsCompleted);
        Assert.Equal(2, recorder.Dropped);
        string[] paths = Paths(recorder);
        Assert.Equal(TabTables.MaxNetRows, paths.Length);
        Assert.DoesNotContain("/api/flight", paths, StringComparer.Ordinal);
        Assert.DoesNotContain("/api/settled", paths, StringComparer.Ordinal);
        Assert.All(recorder.Entries, entry => Assert.False(entry.Failed));
    }

    // A tab's mark resets the count of its table with the rows.
    [Fact]
    public void Net_AMarkOfTheTabs_ClearsTheCountOfEveryTab()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");
        Answered(tabs.Open[0].Net, first.Frame, 0, TabTables.MaxNetRows + 1);
        Answered(tabs.Open[1].Net, second.Frame, 0, TabTables.MaxNetRows + 2);
        (int, int) before = (tabs.Open[0].Net.Dropped, tabs.Open[1].Net.Dropped);

        tabs.ResetAll(1);

        Assert.Equal((1, 2), before);
        Assert.Equal((0, 0), (tabs.Open[0].Net.Dropped, tabs.Open[1].Net.Dropped));
    }

    // ---- the errors ----

    // Past the most errors the counts stay true for each kind, the newest texts are kept, and the texts that went are
    // counted.
    [Fact]
    public void Errors_PastTheMost_CountTrue_AndKeepTheNewestTexts()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();

        for (int index = 0; index < 1002; index++)
        {
            context.Console(first, "error", "console " + Number(index));
        }

        for (int index = 0; index < 3; index++)
        {
            context.Error(first, "page " + Number(index));
        }

        TabList.ErrorsRead read = tabs.ReadErrors(tabs.Open[0]);
        Assert.Equal((1002, 3, 5), (read.Console, read.Page, read.Dropped));
        Assert.Equal(TabTables.MaxErrors, read.Errors.Count);
        Assert.Equal(("console", "console 5"), (read.Errors[0].Kind, read.Errors[0].Text));
        Assert.Equal(("page", "page 2"), (read.Errors[^1].Kind, read.Errors[^1].Text));
        Assert.Equal(TabTables.MaxErrors, tabs.ErrorsOf(tabs.Open[0]).Errors.Count);
    }

    // At the most no text goes; one more lets one go.
    [Fact]
    public void Errors_OnePastTheMost_LetsOneTextGo()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        for (int index = 0; index < TabTables.MaxErrors; index++)
        {
            context.Error(first, "page " + Number(index));
        }

        int atTheMost = tabs.ReadErrors(tabs.Open[0]).Dropped;
        context.Error(first, "one more");
        TabList.ErrorsRead read = tabs.ReadErrors(tabs.Open[0]);

        Assert.Equal(0, atTheMost);
        Assert.Equal((0, TabTables.MaxErrors + 1, 1), (read.Console, read.Page, read.Dropped));
        Assert.Equal("page 1", read.Errors[0].Text);
    }

    // A page held while the core makes one keeps the texts of its first 64 errors and counts every error; its tab starts
    // with those counts and keeps counting.
    [Fact]
    public void Errors_OfAHeldPage_PastSixtyFour_AreCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();

        using (tabs.BeginMaking())
        {
            FakePage popup = context.Open(Base + "popup");
            for (int index = 0; index < 70; index++)
            {
                context.Error(popup, "early " + Number(index));
            }

            context.Console(popup, "error", "early console");
        }

        FakePage held = (FakePage)(object)tabs.Open[1].Page;
        context.Error(held, "late");
        TabList.ErrorsRead read = tabs.ReadErrors(tabs.Open[1]);

        Assert.Equal((1, 71, 7), (read.Console, read.Page, read.Dropped));
        Assert.Equal(65, read.Errors.Count);
        Assert.Equal("early 0", read.Errors[0].Text);
        Assert.Equal("early 63", read.Errors[63].Text);
        Assert.Equal("late", read.Errors[64].Text);
    }

    // A mark empties the texts and the counts of every open tab.
    [Fact]
    public void Errors_AMark_ClearsTheCountsAndTheTexts()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        for (int index = 0; index < TabTables.MaxErrors + 4; index++)
        {
            context.Console(first, "error", "console " + Number(index));
        }

        tabs.ResetAll(3);
        TabList.ErrorsRead read = tabs.ReadErrors(tabs.Open[0]);

        Assert.Equal((0, 0, 0, 3), (read.Console, read.Page, read.Dropped, read.Mark));
        Assert.Empty(read.Errors);
    }

    // Only the errors of the console and of the page are counted: another message of the console is no error.
    [Fact]
    public void Errors_OnlyTheErrorsAreCounted()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        context.Console(first, "log", "a log");
        context.Console(first, "warning", "a warning");
        context.Console(first, "error", "an error");

        TabList.ErrorsRead read = tabs.ReadErrors(tabs.Open[0]);

        Assert.Equal((1, 0, 0), (read.Console, read.Page, read.Dropped));
        Assert.Equal([new ErrorEntry("console", "an error")], read.Errors);
    }
}
