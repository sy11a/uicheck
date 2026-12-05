using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A request whose answer the page never reads (the calls lab of the fixture: #unread and #unread4 ask the ping and keep
// the answers unread): the browser never tells that its body is in, so net shows its size as pending, and a value of
// its body as the bare word pending: it was not read, which is not a body that is not JSON. net reads all its rows at
// once under one wait: the sizes 3 s together without a path; with a path the bodies up to 10 s together, then the
// sizes of the rows whose body came, 1 s more. A row whose answer the page read shows its size and its value wherever
// it stands in the table, and a body that comes late within the wait gives its value. Each test has a lab of its own: a
// net that waited for the body without end held only the host of its test.
public sealed class NetUnreadTests
{
    // The longest one of these tests may take: a net that waits for the body without end fails the test instead of
    // holding the run.
    private const int Limit = 60_000;

    private const string Glob = "*__calls/ping*";

    private const string LateGlob = "*__calls/late*";

    private const string Unread = "GET /__calls/ping 200 pending";

    // The longest a net without a path may take: its size reads (3 s for the whole command), with room for the rest of
    // the command.
    private static readonly TimeSpan _netBound = TimeSpan.FromSeconds(6);

    // The longest a net with a path may take: its body reads (10 s for the whole command), the sizes after them (1 s),
    // with room for the rest of the command.
    private static readonly TimeSpan _valuedBound = TimeSpan.FromSeconds(13);

    private static int Requests(LabHost lab, string path) => lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // The session on the calls page, after a click on the button given, once the fixture saw the requests it makes
    // (count more than before, of the ping unless another path is given) and a moment more: the answers reached the host.
    private static async Task ClickAsync(
        LabHost lab,
        string session,
        string button,
        int count,
        CancellationToken cancellationToken,
        string path = FixtureServer.CallsPingPath,
        int settle = 500)
    {
        int before = Requests(lab, path);
        Assert.Equal(("clicked css:#" + button, 0), Reply(await lab.AskAsync(session, "act", "css:#" + button)));
        for (int attempt = 0; attempt < 200 && Requests(lab, path) < before + count; attempt++)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.True(Requests(lab, path) >= before + count, "the fixture never saw the requests of #" + button);
        await Task.Delay(settle, cancellationToken);
    }

    private static async Task OpenAsync(LabHost lab, string session) =>
        Assert.Equal(0, (await lab.AskAsync(session, "open", FixtureServer.CallsPath)).Code);

    // A net, and the time it took.
    private static async Task<(HostReply Reply, TimeSpan Took)> NetAsync(LabHost lab, string session, params string[] args)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply reply = await lab.AskAsync(session, ["net", .. args]);
        return (reply, TimeProvider.System.GetElapsedTime(began));
    }

    private static string Seconds(TimeSpan took) => took.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s";

    [Fact(Timeout = Limit)]
    public async Task Net_ARequestWhoseAnswerThePageNeverReads_ShowsPendingForItsSizeAndItsValueAsync()
    {
        const string s = "net-unread";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await OpenAsync(lab, s);
        await ClickAsync(lab, s, "unread", 1, TestContext.Current.CancellationToken);

        (HostReply plain, TimeSpan plainTook) = await NetAsync(lab, s, Glob);
        (HostReply valued, TimeSpan valuedTook) = await NetAsync(lab, s, Glob, "pong");

        Assert.Equal(("1 match: " + Unread, 0), Reply(plain));
        Assert.True(plainTook < _netBound, "net answered after " + Seconds(plainTook));
        Assert.Equal(("1 match: " + Unread + " pong=pending", 0), Reply(valued));
        Assert.True(valuedTook < _valuedBound, "net with a path answered after " + Seconds(valuedTook));
    }

    // Four such rows wait no longer together than the wait of the whole command.
    [Fact(Timeout = Limit)]
    public async Task Net_FourRequestsWhoseAnswersThePageNeverReads_AnswersWithinAFewSecondsAsync()
    {
        const string s = "net-unread-four";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await OpenAsync(lab, s);
        await ClickAsync(lab, s, "unread4", 4, TestContext.Current.CancellationToken);

        (HostReply plain, TimeSpan plainTook) = await NetAsync(lab, s, Glob);
        (HostReply valued, TimeSpan valuedTook) = await NetAsync(lab, s, Glob, "pong");

        Assert.Equal(("4 matches: " + string.Join("; ", Enumerable.Repeat(Unread, 4)), 0), Reply(plain));
        Assert.True(plainTook < _netBound, "net answered after " + Seconds(plainTook));
        Assert.Equal(("4 matches: " + string.Join("; ", Enumerable.Repeat(Unread + " pong=pending", 4)), 0), Reply(valued));
        Assert.True(valuedTook < _valuedBound, "net with a path answered after " + Seconds(valuedTook));
    }

    // The row of an answer the page read keeps its size and its value beside the row of one it never reads.
    [Fact(Timeout = Limit)]
    public async Task Net_ARequestThePageReadBesideOneItNeverReads_ShowsItsSizeAndItsValueAsync()
    {
        const string s = "net-unread-beside";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await OpenAsync(lab, s);
        await ClickAsync(lab, s, "read", 1, TestContext.Current.CancellationToken);
        Assert.Equal(("p\"yes\"", 0), Reply(await lab.AskAsync(s, "get", "css:#done")));
        await ClickAsync(lab, s, "unread", 1, TestContext.Current.CancellationToken);
        string read = "GET /__calls/ping 200 " + "{\"pong\":\"read\"}".Length.ToString(CultureInfo.InvariantCulture) + " B";

        (HostReply plain, TimeSpan plainTook) = await NetAsync(lab, s, Glob);
        (HostReply valued, TimeSpan valuedTook) = await NetAsync(lab, s, Glob, "pong");

        Assert.Equal(("2 matches: " + read + "; " + Unread, 0), Reply(plain));
        Assert.True(plainTook < _netBound, "net answered after " + Seconds(plainTook));
        Assert.Equal(("2 matches: " + read + " pong=p\"read\"; " + Unread + " pong=pending", 0), Reply(valued));
        Assert.True(valuedTook < _valuedBound, "net with a path answered after " + Seconds(valuedTook));
    }

    // A row the page read, listed after four it never reads, still shows its size and its value: the rows are read side
    // by side, so the unread ones before it take none of its wait.
    [Fact(Timeout = Limit)]
    public async Task Net_ARequestThePageReadAfterFourItNeverReads_ShowsItsSizeAndItsValueAsync()
    {
        const string s = "net-unread-after-four";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await OpenAsync(lab, s);
        await ClickAsync(lab, s, "unread4", 4, TestContext.Current.CancellationToken);
        await ClickAsync(lab, s, "read", 1, TestContext.Current.CancellationToken);
        Assert.Equal(("p\"yes\"", 0), Reply(await lab.AskAsync(s, "get", "css:#done")));
        string read = "GET /__calls/ping 200 " + "{\"pong\":\"read\"}".Length.ToString(CultureInfo.InvariantCulture) + " B";

        (HostReply plain, TimeSpan plainTook) = await NetAsync(lab, s, Glob);
        (HostReply valued, TimeSpan valuedTook) = await NetAsync(lab, s, Glob, "pong");

        Assert.Equal(("5 matches: " + string.Join("; ", Enumerable.Repeat(Unread, 4)) + "; " + read, 0), Reply(plain));
        Assert.True(plainTook < _netBound, "net answered after " + Seconds(plainTook));
        Assert.Equal(
            ("5 matches: " + string.Join("; ", Enumerable.Repeat(Unread + " pong=pending", 4)) + "; " + read + " pong=p\"read\"", 0),
            Reply(valued));
        Assert.True(valuedTook < _valuedBound, "net with a path answered after " + Seconds(valuedTook));
    }

    // A body that comes late, past the wait of one size but within the wait of the command, gives its value and its
    // size: the page had not read it yet when the net was asked.
    [Fact(Timeout = Limit)]
    public async Task Net_WithAPath_ABodyThatComesLateWithinTheWait_GivesItsValueAndItsSizeAsync()
    {
        const string s = "net-late-body";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await OpenAsync(lab, s);
        await ClickAsync(lab, s, "late", 1, TestContext.Current.CancellationToken, FixtureServer.CallsLatePath, settle: 0);
        HostReply before = await lab.AskAsync(s, "get", "css:#late-done");
        string size = "{\"pong\":\"late\"}".Length.ToString(CultureInfo.InvariantCulture) + " B";

        (HostReply valued, TimeSpan valuedTook) = await NetAsync(lab, s, LateGlob, "pong");

        Assert.Equal(("p\"no\"", 0), Reply(before));
        Assert.Equal(("1 match: GET /__calls/late 200 " + size + " pong=p\"late\"", 0), Reply(valued));
        Assert.True(valuedTook < _valuedBound, "net with a path answered after " + Seconds(valuedTook));
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);
}
