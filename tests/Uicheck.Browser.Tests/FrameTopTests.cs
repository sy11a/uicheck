using System.Text;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The top command of the host against the frames lab, each test in a session of its own: every tab goes to the main
// frame of its page and answers "top", exit 0; the references of the last find go when the current tab was in a frame
// and stay when it was at its top; the current tab stays current, and the journal never holds it. A plan run whose
// sender asks for it before the first step reads the top of the page, in the current tab and in a tab a step goes to,
// never the frame an earlier command left current; a resumed run does not ask and reads in that frame.
public sealed class FrameTopTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Doc(string name) => Origin(_lab) + FixtureServer.FramesDocPath + name;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // A command that answers exit 0 with the line given.
    private async Task ExpectAsync(string session, string line, params string[] command)
    {
        HostReply reply = await AskAsync(session, command);
        Assert.Equal((line, 0), (Own(reply.Line), reply.Code));
    }

    // The session on the top page of the frames lab, in iframe#x.
    private async Task InFrameAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(session, "frame #x " + Doc("x"), "frame", "#x");
    }

    // ---- the command ----

    // In a frame: top answers top, the reads are the top page's, and the refs found in the frame go.
    [Fact]
    public async Task Top_InAFrame_GoesToTheTop_AndLetsTheRefsGoAsync()
    {
        const string s = "frames-top-in-frame";
        await InFrameAsync(s);
        await ExpectAsync(s, "1 match: button p\"Doc bump\" e1", "find", "Doc bump");

        HostReply top = await AskAsync(s, "top");
        HostReply who = await AskAsync(s, "get", "css:#who");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(("top", 0), (top.Line, top.Code));
        Assert.Equal(("p\"top\"", 0), (who.Line, who.Code));
        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (act.Line, act.Code));
        Assert.Equal(("p\"0\"", 0), Reply(await AskAsync(s, "get", "css:#count")));
    }

    // At the top: top answers top and the refs of the top stay.
    [Fact]
    public async Task Top_AtTheTop_KeepsTheRefsAsync()
    {
        const string s = "frames-top-at-top";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(s, "1 match: button p\"Top bump\" e1", "find", "Top bump");

        HostReply top = await AskAsync(s, "top");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(("top", 0), (top.Line, top.Code));
        Assert.Equal(("clicked ref:e1", 0), (act.Line, act.Code));
        Assert.Equal(("p\"1\"", 0), Reply(await AskAsync(s, "get", "css:#count")));
    }

    // A frame that went: top takes the tab back to the top of the page, as frame top does.
    [Fact]
    public async Task Top_AfterTheFrameWent_ReadsTheTopAsync()
    {
        const string s = "frames-top-gone";
        await InFrameAsync(s);
        await ExpectAsync(s, "clicked css:#reload", "act", "css:#reload");
        _ = await FramesUntilAsync(s, "1 frame, current frame gone: ");

        HostReply top = await AskAsync(s, "top");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("top", 0), (top.Line, top.Code));
        Assert.Equal(("p\"top\"", 0), (who.Line, who.Code));
    }

    // Every tab goes to its top, and the current tab stays current: a switch to another tab reads its top, never the
    // frame an earlier command left current there.
    [Fact]
    public async Task Top_MovesEveryTabToItsTop_AndKeepsTheCurrentTabCurrentAsync()
    {
        const string s = "frames-top-tabs";
        await InFrameAsync(s);
        HostReply opened = await AskAsync(s, "tab", "new", FixtureServer.FramesNestPath);
        Assert.True(opened.Code is 0, opened.Line);
        await ExpectAsync(s, "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath, "frame", "#outer");

        HostReply top = await AskAsync(s, "top");
        HostReply tabs = await AskAsync(s, "tabs");
        HostReply two = await AskAsync(s, "get", "css:#who");
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        HostReply one = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("top", 0), (top.Line, top.Code));
        Assert.StartsWith("2 tabs, current t2: ", tabs.Line, StringComparison.Ordinal);
        Assert.Equal(("p\"nest\"", 0), (Own(two.Line), two.Code));
        Assert.Equal(("p\"top\"", 0), (Own(one.Line), one.Code));
    }

    // A session that has no page yet: top answers top and opens nothing.
    [Fact]
    public async Task Top_WithoutAPage_AnswersTopAsync()
    {
        const string s = "frames-top-no-page";

        HostReply top = await AskAsync(s, "top");

        Assert.Equal(("top", 0), (top.Line, top.Code));
    }

    // The journal of the session holds the commands around it, never top.
    [Fact]
    public async Task Top_IsNeverJournaledAsync()
    {
        const string s = "frames-top-journal";
        await InFrameAsync(s);

        Assert.Equal(("top", 0), Reply(await AskAsync(s, "top")));
        await ExpectAsync(s, "p\"top\"", "get", "css:#who");

        Assert.Empty(await JournalAsync(_lab, s, "top"));
        Assert.Equal(["#x"], Assert.Single(await JournalAsync(_lab, s, "frame")));
        Assert.NotEmpty(await JournalAsync(_lab, s, "get"));
    }

    // ---- a plan run ----

    // The plan: s1 reads the top page, s2 goes into iframe#x, s3 reads it.
    private const string Steps =
        "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"top\"}}," +
        "{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"}," +
        "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"doc x\"}}";

    // A run from its first step in a session an earlier command left in a frame: the sender asks for the top before s1,
    // which reads the top page; the records are the steps alone, and the journal holds no top.
    [Fact]
    public async Task Plan_FromItsFirstStep_StartsAtTheTopAsync()
    {
        const string s = "frames-top-plan";
        await InFrameAsync(s);
        TopSender sender = new(_lab, s);

        PlanRunResult result = await RunAsync(sender, from: null);

        Assert.Equal(1, sender.Tops);
        Assert.Equal(("top", 0), Reply(Assert.Single(sender.Replies)));
        Assert.Equal(
            ["s1 pass", "s2 pass", "s3 pass"],
            result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status)),
            StringComparer.Ordinal);
        Assert.Empty(await JournalAsync(_lab, s, "top"));
    }

    // A run whose first step goes to another tab: an earlier command left that tab in iframe#x and opened a second tab;
    // the top before s1 took every tab to its top, so s2 reads the top page of t1.
    [Fact]
    public async Task Plan_ATabStepToATabLeftInAFrame_ReadsItsTopAsync()
    {
        const string s = "frames-top-plan-tab";
        await InFrameAsync(s);
        HostReply opened = await AskAsync(s, "tab", "new", FixtureServer.FramesNestPath);
        Assert.True(opened.Code is 0, opened.Line);
        TopSender sender = new(_lab, s);
        const string toT1 =
            "{\"id\":\"s1\",\"cmd\":\"tab\",\"value\":\"t1\"}," +
            "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"top\"}}";

        PlanRunResult result = await RunAsync(sender, from: null, steps: toT1);

        Assert.Equal(1, sender.Tops);
        Assert.Equal(
            ["s1 pass", "s2 pass"],
            result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status)),
            StringComparer.Ordinal);
        Assert.Equal("p\"top\"", result.Records[1].Answer);
    }

    // A resumed run goes on in the frame the session is in: no top, and s3 reads iframe#x.
    [Fact]
    public async Task Plan_From_KeepsTheFrameAsync()
    {
        const string s = "frames-top-plan-from";
        await InFrameAsync(s);
        TopSender sender = new(_lab, s);

        PlanRunResult result = await RunAsync(sender, from: "s3");

        Assert.Equal(0, sender.Tops);
        StepRecord record = Assert.Single(result.Records);
        Assert.Equal(("s3", "pass", "p\"doc x\""), (record.Step.Id, PlanRunner.Status(record.Status), record.Answer));
    }

    // The main steps end inside iframe#x; the evidence shoots #swap and the cleanup clicks #remove, buttons of the top page
    // alone (the document of iframe#x has neither).
    private const string Sides =
        ",\"evidence\":[{\"id\":\"e1\",\"cmd\":\"shot\",\"addr\":\"css:#swap\"}]" +
        ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"css:#remove\"}]";

    // The evidence and the cleanup start at the top though the main steps end in a frame: both pass on the top's
    // buttons, and the cleanup's click reached the top page (its frame element is gone). A top before each phase.
    [Fact]
    public async Task Plan_TheEvidenceAndTheCleanup_StartAtTheTopAfterStepsInAFrameAsync()
    {
        const string s = "frames-top-plan-sides";
        await InFrameAsync(s);
        TopSender sender = new(_lab, s);

        PlanRunResult result = await RunAsync(sender, from: null, Sides);

        Assert.Equal(
            ["s1 pass", "s2 pass", "s3 pass", "e1 pass", "c1 pass"],
            result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status)),
            StringComparer.Ordinal);
        Assert.Equal(3, sender.Tops);
        Assert.All(sender.Replies, reply => Assert.Equal(("top", 0), Reply(reply)));
        Assert.Empty(result.Warnings);
        _ = await FramesUntilAsync(s, "0 frames");
    }

    // A resumed run reads s3 in the frame the session is in; its evidence and cleanup still start at the top.
    [Fact]
    public async Task Plan_From_KeepsTheFrame_ButTheEvidenceAndTheCleanupStartAtTheTopAsync()
    {
        const string s = "frames-top-plan-from-sides";
        await InFrameAsync(s);
        TopSender sender = new(_lab, s);

        PlanRunResult result = await RunAsync(sender, from: "s3", Sides);

        Assert.Equal(
            ["s3 pass", "e1 pass", "c1 pass"],
            result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status)),
            StringComparer.Ordinal);
        Assert.Equal(2, sender.Tops);
    }

    private static async Task<PlanRunResult> RunAsync(TopSender sender, string? from, string more = "", string steps = Steps)
    {
        string json = "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"]" + more + ",\"steps\":[" + steps + "]}";
        PlanCompileResult compiled = PlanCompiler.Compile(
            Encoding.UTF8.GetBytes(json),
            new PlanCompileOptions { Now = TimeProvider.System.GetUtcNow(), From = from },
            new Forwarding());
        Assert.True(compiled.Plan is not null, compiled.Refusal);
        PlanRunResult result = await PlanRunner.RunAsync(compiled.Plan, sender, TimeProvider.System, asks: null, Ct)
            .WaitAsync(3 * CommandBound, TimeProvider.System, Ct);
        return result;
    }

    private async Task<string> FramesUntilAsync(string session, string start)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply frames;
        while (true)
        {
            frames = await AskAsync(session, "frames");
            if (frames.Line.StartsWith(start, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        Assert.StartsWith(start, frames.Line, StringComparison.Ordinal);
        return frames.Line;
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    // The parser of the command line, as far as these plans need it: the words after "--" are forwarded.
    private sealed class Forwarding : IPlanParser
    {
        public string? Check(IReadOnlyList<string> words, out IReadOnlyList<string> args)
        {
            int dash = words.ToList().IndexOf("--");
            args = dash < 0 ? [] : [.. words.Skip(dash + 1)];
            return null;
        }
    }

    // The steps go to the host of the lab in the session of the plan; the top is the host's top command, as the
    // executable sends it.
    private sealed class TopSender(LabHost lab, string session) : IPlanHost
    {
        public int Tops { get; private set; }

        // The answers of the top command, in order.
        public List<HostReply> Replies { get; } = [];

        public async Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            HostReply reply = await lab.AskAsync(session, [command, .. args]);
            return reply;
        }

        public async Task<HostReply> TopAsync(CancellationToken cancellationToken)
        {
            Tops++;
            HostReply reply = await lab.AskAsync(session, [PlanContract.TopCommand]);
            Replies.Add(reply);
            return reply;
        }
    }
}
