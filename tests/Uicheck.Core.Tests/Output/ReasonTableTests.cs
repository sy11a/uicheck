using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Output;

// The reason table: every reason word in its class, no word in two classes, one row per table entry (its producer gives
// its word), and plan run's why words for the answers it named before the table unchanged.
public sealed class ReasonTableTests
{
    // The reason words and their classes.
    private static readonly Dictionary<string, ReasonClass> _spec = new(StringComparer.Ordinal)
    {
        ["timeout"] = ReasonClass.EnvTransient,
        ["busy"] = ReasonClass.EnvTransient,
        ["not-ready"] = ReasonClass.EnvTransient,
        ["site-timeout"] = ReasonClass.EnvTransient,
        ["site-refused"] = ReasonClass.EnvTransient,
        ["site-error"] = ReasonClass.EnvTransient,
        ["restart"] = ReasonClass.EnvTransient,
        ["run-time"] = ReasonClass.EnvTransient,
        ["login"] = ReasonClass.EnvTerminal,
        ["setup"] = ReasonClass.EnvTerminal,
        ["miss"] = ReasonClass.Grounding,
        ["hidden"] = ReasonClass.Grounding,
        ["ambiguous"] = ReasonClass.Grounding,
        ["stale-ref"] = ReasonClass.Grounding,
        ["frame-gone"] = ReasonClass.Grounding,
        ["cut"] = ReasonClass.Grounding,
        ["value"] = ReasonClass.Prediction,
        ["num"] = ReasonClass.Prediction,
        ["rows"] = ReasonClass.Prediction,
        ["net"] = ReasonClass.Prediction,
        ["errors"] = ReasonClass.Prediction,
        ["stale"] = ReasonClass.Prediction,
        ["count"] = ReasonClass.Prediction,
        ["exit"] = ReasonClass.Prediction,
        ["dialog"] = ReasonClass.Prediction,
        ["usage"] = ReasonClass.Caller,
    };

    // The words the table holds beyond those above: plan run's "site" of an exit 3, the "stopped" of a run stopped from
    // outside, the "judge" of an answer the judge could not read. Pinned as the table has them.
    private static readonly Dictionary<string, ReasonClass> _beyond = new(StringComparer.Ordinal)
    {
        ["site"] = ReasonClass.EnvTerminal,
        ["stopped"] = ReasonClass.EnvTerminal,
        ["judge"] = ReasonClass.Grounding,
    };

    public static TheoryData<string> SpecWords => [.. _spec.Keys];

    public static TheoryData<int> TableRows => [.. Enumerable.Range(0, Reason.Table.Count)];

    [Theory]
    [MemberData(nameof(SpecWords))]
    public void Table_HoldsEveryWordOfTheSpecInItsClass(string word)
    {
        Assert.Contains(Reason.Table, row => row.Word == word);
        Assert.Equal(_spec[word], Reason.ClassOf(word));
    }

    [Fact]
    public void Table_NoWordIsInTwoClasses()
    {
        string[] twice =
        [
            .. Reason.Table.GroupBy(row => row.Word, StringComparer.Ordinal)
                .Where(group => group.Select(row => row.Class).Distinct().Skip(1).Any())
                .Select(group => group.Key),
        ];

        Assert.Empty(twice);
    }

    // site-down is a verdict reason only, set by check run when its attempts are used up; no-pass is the why of a
    // skipped cleanup step: neither is a word of the table.
    [Theory]
    [InlineData("site-down")]
    [InlineData("no-pass")]
    public void Table_HoldsNoVerdictOnlyWord(string word)
    {
        Assert.DoesNotContain(Reason.Table, row => row.Word == word);
        Assert.Null(Reason.ClassOf(word));
    }

    // One row per table entry: its word is one of the reason words (or a pinned one) in the same class, and a line of
    // its producer gives its word.
    [Theory]
    [MemberData(nameof(TableRows))]
    public void Table_EachRow_ItsProducerGivesItsWordAndClass(int index)
    {
        ReasonRow row = Reason.Table[index];
        ReasonClass expected = _spec.TryGetValue(row.Word, out ReasonClass inSpec) ? inSpec : _beyond[row.Word];
        Assert.Equal(expected, row.Class);

        string? word = row switch
        {
            { Match: ReasonMatch.Prefix, Exit: { } exit } => Reason.Of(exit, row.Producer + "x", inCheck: true),
            { Match: ReasonMatch.Prefix, Exit: null } => Reason.MissOf(row.Producer + "x"),
            { Match: ReasonMatch.Suffix, Exit: { } exit } => Reason.Of(exit, "Save" + row.Producer, inCheck: true),
            { Match: ReasonMatch.Producer, Exit: { } exit } when row.Producer.StartsWith("exit ", StringComparison.Ordinal) =>
                Reason.Of(exit, "zz", inCheck: false),
            _ => row.Word,
        };

        Assert.Equal(row.Word, word);
    }

    // The answers of the host and their words, outside a check (plan run keeps its words) and inside one.
    [Theory]
    [InlineData("site timeout: http://h/SO301000", 4, false, "site-timeout")]
    [InlineData("site timeout: http://h/SO301000", 4, true, "site-timeout")]
    [InlineData("site unavailable: http://h/", 3, true, "site-refused")]
    [InlineData("busy: the host runs another command", 4, false, "timeout")]
    [InlineData("busy: the host runs another command", 4, true, "busy")]
    [InlineData("screen not ready: SO301000", 4, false, "timeout")]
    [InlineData("screen not ready: SO301000", 4, true, "not-ready")]
    [InlineData("login expired: run uicheck login lab", 3, false, "site")]
    [InlineData("login expired: run uicheck login lab", 3, true, "login")]
    [InlineData("login renewed: rerun after uicheck stop", 3, false, "site")]
    [InlineData("login renewed: rerun after uicheck stop", 3, true, "login")]
    [InlineData("no profile for site lab", 3, true, "setup")]
    [InlineData("unknown ref: e7", 2, false, "usage")]
    [InlineData("unknown ref: e7", 2, true, "stale-ref")]
    [InlineData("2 matches: Save (ambiguous)", 2, false, "usage")]
    [InlineData("2 matches: Save (ambiguous)", 2, true, "ambiguous")]
    [InlineData("anything else", 4, true, "timeout")]
    [InlineData("anything else", 3, true, "site")]
    [InlineData("frame unreadable: css:#who", 3, true, "site")]
    [InlineData("frame #x unreadable", 3, false, "site")]
    [InlineData("anything else", 2, true, "usage")]
    public void Of_AnAnswer_GivesItsWord(string line, int code, bool inCheck, string word) =>
        Assert.Equal(word, Reason.Of(code, line, inCheck));

    [Theory]
    [InlineData("unknown field: Order.X", "miss")]
    [InlineData("not found: Order.Status", "miss")]
    [InlineData("0 matches: \"Save\"", "miss")]
    [InlineData("unknown ref: e7", "miss")]
    [InlineData("not shown: Order.Status", "hidden")]
    [InlineData("0 visible; 2 hidden", "hidden")]
    [InlineData("no frame #x", "miss")]
    [InlineData("no frame main", "miss")]
    [InlineData("frame gone: x", "frame-gone")]
    [InlineData("frame gone: css:#who", "frame-gone")]
    [InlineData("frame gone: get", "frame-gone")]
    [InlineData("no focus in frame: the focus is outside it, press with an address or focus an element of the frame first", "miss")]
    [InlineData("no focus in frame: the focus is in a frame inside it, press with an address or switch to that frame", "miss")]
    [InlineData("frame #x http://h/x", null)]
    [InlineData("frame cross-origin: css:#who", null)]
    [InlineData("frame unreadable: css:#who", null)]
    [InlineData("frame #x unreadable", null)]
    [InlineData("p\"Open\"", null)]
    public void MissOf_AnAnswer_GivesMissOrHidden(string line, string? word) => Assert.Equal(word, Reason.MissOf(line));

    // A press with an address whose element does not hold the focus is a grounding hidden, as an element that is not
    // shown: the table has a row of its own for the head, apart from the row of a press without an address in a frame.
    [Fact]
    public void NoFocus_IsAGroundingHiddenOfItsOwnRow()
    {
        const string Line = "no focus: css:#x";
        const string InFrame = "no focus in frame: the focus is outside it, press with an address or focus an element of the frame first";

        ReasonRow row = Assert.Single(Reason.Table, row => row.Producer is "no focus: ");

        Assert.Equal((ReasonMatch.Prefix, "hidden", ReasonClass.Grounding), (row.Match, row.Word, row.Class));
        Assert.Equal("hidden", Reason.MissOf(Line));
        Assert.Equal(Reason.MissOf("not shown: css:#x"), Reason.MissOf(Line));
        Assert.Equal(ReasonClass.Grounding, Reason.ClassOf(Reason.MissOf(Line)));
        Assert.Equal("miss", Reason.MissOf(InFrame));
    }

    // A press without an address whose key would not reach the current frame is a grounding miss, inside a check too:
    // the table has a row of its own for the head.
    [Fact]
    public void NoFocusInFrame_IsAGroundingMissOfItsOwnRow()
    {
        const string Line = "no focus in frame: the focus is outside it, press with an address or focus an element of the frame first";

        ReasonRow row = Assert.Single(Reason.Table, row => row.Producer is "no focus in frame: ");

        Assert.Equal((ReasonMatch.Prefix, "miss", ReasonClass.Grounding), (row.Match, row.Word, row.Class));
        Assert.Equal("miss", Reason.MissOf(Line));
        Assert.Equal(ReasonClass.Grounding, Reason.ClassOf(Reason.MissOf(Line)));
    }

    // The renewed login is classed as the lost login is: the same row but for its head.
    [Fact]
    public void LoginRenewed_IsClassedAsTheLostLogin()
    {
        ReasonRow expired = Assert.Single(Reason.Table, row => row.Producer is "login expired: ");
        ReasonRow renewed = Assert.Single(Reason.Table, row => row.Producer is "login renewed: ");

        Assert.Equal(expired with { Producer = "login renewed: " }, renewed);
        Assert.Equal((3, ReasonClass.EnvTerminal), (renewed.Exit, renewed.Class));
        Assert.Equal(ReasonClass.EnvTerminal, Reason.ClassOf(Reason.Of(3, "login renewed: rerun after uicheck stop", inCheck: true)));
    }

    // plan run's printed why= words for the answers it named before the table: unchanged (exit 4 timeout, exit 3 site,
    // exit 2 usage); an open with a 5xx status stays a pass outside a check, and is site-error inside one.
    [Theory]
    [InlineData("busy: the host runs another command", 4, "s1 error timeout")]
    [InlineData("screen not ready: SO301000", 4, "s1 error timeout")]
    [InlineData("login expired: run uicheck login lab", 3, "s1 error site")]
    [InlineData("unknown ref: e7", 2, "s1 fail usage")]
    [InlineData("2 matches: Save (ambiguous)", 2, "s1 fail usage")]
    [InlineData("bad selector: css:x", 2, "s1 fail usage")]
    [InlineData("opened http://h/SO301000 status=503", 0, "s1 pass")]
    public async Task PlanRun_KeepsItsWhyWordsAsync(string line, int code, string record)
    {
        ScriptHost host = new ScriptHost().On("open SO301000", line, code);

        PlanRunResult result = await PlanRunner.RunAsync(
            PlanKit.Compiled(PlanKit.Json(CheckKit.Open)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(record, PlanKit.Records(result)[0]);
    }

    [Theory]
    [InlineData("busy: the host runs another command", 4, "s1 error busy")]
    [InlineData("screen not ready: SO301000", 4, "s1 error not-ready")]
    [InlineData("login expired: run uicheck login lab", 3, "s1 error login")]
    [InlineData("login renewed: rerun after uicheck stop", 3, "s1 error login")]
    [InlineData("unknown ref: e7", 2, "s1 fail stale-ref")]
    [InlineData("2 matches: Save (ambiguous)", 2, "s1 fail ambiguous")]
    [InlineData("opened http://h/SO301000 status=503", 0, "s1 error site-error")]
    [InlineData("opened http://h/SO301000 status=404", 0, "s1 pass")]
    [InlineData("opened http://h/SO301000; status=503", 0, "s1 pass")]
    public async Task CheckRun_TheStepWordsOfACheckAsync(string line, int code, string record)
    {
        ScriptHost host = new ScriptHost().On("open SO301000", line, code);
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(CheckKit.GreenSteps))).Plan;

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(record, PlanKit.Records(result)[0]);
    }

    // The status of an open is the token right after the address. An address that ran straight into the "; " before a
    // note names no status: a status= in the note is the note's text, never the core's status.
    [Theory]
    [InlineData("opened http://h/SO301000 status=503", 503, true)]
    [InlineData("opened http://h/SO301000 status=503; a note", 503, true)]
    [InlineData("opened http://h/SO301000 status=404 kind=dash; a note", 404, false)]
    [InlineData("opened http://h/SO301000%3B status=503; a note", 503, true)]
    [InlineData("opened http://h/SO301000; status=503", null, false)]
    [InlineData("opened DASH1; status=503", null, false)]
    [InlineData("opened DASH1; status=503 x", null, false)]
    [InlineData("opened http://h/SO301000; a note", null, false)]
    [InlineData("opened http://h/SO301000", null, false)]
    public void OpenStatus_TheTokenRightAfterTheAddress_IsTheStatus(string line, int? status, bool serverError)
    {
        Assert.Equal(status, Reason.OpenStatus(line));
        Assert.Equal(serverError, Reason.IsServerError(line));
    }
}
