using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// Framing and dispatch of the host, in process (decision 0002 B1, B14).
[Collection("host")]
public sealed partial class HostProtocolTests
{
    [Fact]
    public async Task Ping_RoundTrip_AnswersTheLineShapeAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.Equal(0, reply.Code);
        Match match = PingLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        Assert.Equal(Environment.ProcessId.ToString(CultureInfo.InvariantCulture), match.Groups["pid"].Value);
    }

    [Fact]
    public async Task Frame_LargerThanOneMebibyte_DropsTheConnectionAndHostKeepsServingAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        int received = await Wire.SendRawAsync(host.Paths, HostProtocol.MaxFrame + 1, []);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.Equal(0, received);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Frame_OfExactlyOneMebibyteOfJunk_GetsNoReplyAndHostKeepsServingAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        int received = await Wire.SendRawAsync(host.Paths, HostProtocol.MaxFrame, new byte[HostProtocol.MaxFrame]);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.Equal(0, received);
        Assert.Equal(0, reply.Code);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("{}")]
    [InlineData("{\"args\":null,\"session\":null}")]
    [InlineData("{\"args\":[1],\"session\":\"x\"}")]
    public async Task MalformedRequest_DoesNotCrashTheHostAsync(string? json)
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        byte[] body = Encoding.UTF8.GetBytes(json ?? string.Empty);
        _ = await Wire.SendRawAsync(host.Paths, body.Length, body);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.False(host.Outcome.IsCompleted);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task UnknownCommand_AnswersUsageCode2Async()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "frobnicate");

        Assert.Equal(2, reply.Code);
        Assert.DoesNotContain('\n', reply.Line);
    }

    [Fact]
    public async Task Sessions_AreCounted_AnotherSessionAddsOneAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply first = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");
        HostReply second = await Wire.AskAsync(host.Paths, "other", 10_000, "ping");
        HostReply third = await Wire.AskAsync(host.Paths, "other", 10_000, "ping");

        Assert.EndsWith("sessions=1", first.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", second.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", third.Line, StringComparison.Ordinal);
    }

    // A path-like name, an empty one or one with a character outside [A-Za-z0-9._-] is refused with a fixed
    // line: no session is made, the name is not echoed, and a clean neighbour such as "a-b" stays a session
    // of its own.
    [Theory]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("-a")]
    [InlineData(".a")]
    [InlineData("a\u001b[31m")]
    [InlineData("é")]
    public async Task SessionNames_PathLikeEmptyOrBadCharacters_AreRefusedCode2AndMakeNoSessionAsync(string name)
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply refused = await Wire.AskAsync(host.Paths, name, 10_000, "ping");
        HostReply unknownCommand = await Wire.AskAsync(host.Paths, name, 10_000, "frobnicate");
        HostReply dashed = await Wire.AskAsync(host.Paths, "a-b", 10_000, "ping");

        Assert.Equal(("bad session name", 2), (refused.Line, refused.Code));
        Assert.Equal(("bad session name", 2), (unknownCommand.Line, unknownCommand.Code));

        // The start-up ping of the test kit made the default session; "a-b" is the second one.
        Assert.EndsWith("sessions=2", dashed.Line, StringComparison.Ordinal);
        Assert.False(host.Outcome.IsCompleted);
    }

    [Fact]
    public async Task SessionNames_Of64CharactersAndCleanOnes_AreSessions_65CharactersAreRefusedAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply longest = await Wire.AskAsync(host.Paths, new string('a', 64), 10_000, "ping");
        HostReply mixed = await Wire.AskAsync(host.Paths, "A9.b_c-d", 10_000, "ping");
        HostReply digit = await Wire.AskAsync(host.Paths, "9", 10_000, "ping");
        HostReply tooLong = await Wire.AskAsync(host.Paths, new string('a', 65), 10_000, "ping");

        Assert.Equal(0, longest.Code);
        Assert.EndsWith("sessions=2", longest.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=3", mixed.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=4", digit.Line, StringComparison.Ordinal);
        Assert.Equal(("bad session name", 2), (tooLong.Line, tooLong.Code));
    }

    [Fact]
    public async Task Sessions_The33rd_IsRefusedTooManySessions_AndTheKnownOnesStillAnswerAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        // The start-up ping of the test kit made the default session: 31 more fill the host.
        HostReply last = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");
        for (int index = 1; index < 32; index++)
        {
            last = await Wire.AskAsync(host.Paths, "s" + index.ToString(CultureInfo.InvariantCulture), 10_000, "ping");
            Assert.Equal(0, last.Code);
        }

        HostReply over = await Wire.AskAsync(host.Paths, "s32", 10_000, "ping");
        HostReply overAgain = await Wire.AskAsync(host.Paths, "s33", 10_000, "frobnicate");
        HostReply known = await Wire.AskAsync(host.Paths, "s31", 10_000, "ping");
        HostReply first = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.Equal(32, HostContext.MaxSessions);
        Assert.EndsWith("sessions=32", last.Line, StringComparison.Ordinal);
        Assert.Equal(("too many sessions (max 32)", 2), (over.Line, over.Code));
        Assert.Equal(("too many sessions (max 32)", 2), (overAgain.Line, overAgain.Code));
        Assert.Equal(0, known.Code);
        Assert.EndsWith("sessions=32", known.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=32", first.Line, StringComparison.Ordinal);
    }

    // #25: session names do not tell the case apart: "A" and "a" are one session (one mark counter, one journal
    // file, named as the session was first spelt) and count once toward the cap of 32.
    [Fact]
    public async Task SessionNames_DifferingOnlyInCase_AreOneSession_OneJournal_CountedOnceAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply upper = await Wire.AskAsync(host.Paths, "A", 10_000, "mark");
        HostReply lower = await Wire.AskAsync(host.Paths, "a", 10_000, "mark");
        HostReply pingLower = await Wire.AskAsync(host.Paths, "a", 10_000, "ping");

        // The start-up ping made "default"; with "A" that is two: 30 more fill the host.
        HostReply last = pingLower;
        for (int index = 1; index <= 30; index++)
        {
            last = await Wire.AskAsync(host.Paths, "s" + index.ToString(CultureInfo.InvariantCulture), 10_000, "ping");
            Assert.Equal(0, last.Code);
        }

        HostReply lowerWhenFull = await Wire.AskAsync(host.Paths, "a", 10_000, "mark");
        HostReply upperWhenFull = await Wire.AskAsync(host.Paths, "A", 10_000, "ping");
        HostReply other = await Wire.AskAsync(host.Paths, "B", 10_000, "ping");
        string[] journals = Directory.GetFiles(Path.Combine(state.Path, "journal"));
        string[] lines = journals.Length is 1
            ? await File.ReadAllLinesAsync(journals[0], TestContext.Current.CancellationToken)
            : [];

        Assert.Equal(("mark 1", 0), (upper.Line, upper.Code));
        Assert.Equal(("mark 2", 0), (lower.Line, lower.Code));
        Assert.EndsWith("sessions=2", pingLower.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=32", last.Line, StringComparison.Ordinal);
        Assert.Equal(("mark 3", 0), (lowerWhenFull.Line, lowerWhenFull.Code));
        Assert.EndsWith("sessions=32", upperWhenFull.Line, StringComparison.Ordinal);
        Assert.Equal(("too many sessions (max 32)", 2), (other.Line, other.Code));
        // On Windows SafeName gives the name in lower case by design (the file system does not tell the case apart).
        Assert.Equal("A.jsonl", Path.GetFileName(Assert.Single(journals)), ignoreCase: OperatingSystem.IsWindows());
        Assert.Equal(3, lines.Count(line => line.Length > 0));
    }

    // The client checks the reply the way the host checks a request: a frame over the cap, a negative length,
    // bytes that are not the JSON of a reply, a reply with no line or an unknown exit code give the fixed line.
    [Theory]
    [InlineData("over-cap")]
    [InlineData("negative")]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("\"a string\"")]
    [InlineData("{\"code\":0}")]
    [InlineData("{\"line\":5,\"code\":0}")]
    [InlineData("{\"line\":\"x\",\"code\":99}")]
    [InlineData("{\"line\":\"x\",\"code\":-1}")]
    public async Task Reply_Malformed_IsHostReplyMalformedCode3Async(string reply)
    {
        byte[] frame = reply switch
        {
            "over-cap" => FakeHost.Frame(HostProtocol.MaxFrame + 1, []),
            "negative" => FakeHost.Frame(-1, []),
            _ => FakeHost.Frame(reply),
        };

        HostReply? answered = await AskFakeAsync(frame);

        Assert.NotNull(answered);
        Assert.Equal(("host reply malformed", 3), (answered.Line, answered.Code));
    }

    [Fact]
    public async Task Reply_WellFormed_PassesThrough_AndAPipeClosedBeforeAWholeReplyIsNullAsync()
    {
        HostReply? good = await AskFakeAsync(FakeHost.Frame("{\"line\":\"fine\",\"code\":4}"));
        HostReply? cut = await AskFakeAsync(FakeHost.Frame(100, new byte[10]));
        HostReply? none = await AskFakeAsync([]);

        Assert.Equal(new HostReply("fine", 4), good);
        Assert.Null(cut);
        Assert.Null(none);
    }

    [Fact]
    public async Task Stop_CleanExit_DeletesTheProcessNumberFileAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);
        bool pidWhileUp = File.Exists(host.Paths.PidPath);

        _ = await Wire.AskAsync(host.Paths, "default", 10_000, "stop");
        HostOutcome outcome = await host.Outcome.WaitAsync(
            TimeSpan.FromSeconds(15),
            TimeProvider.System,
            TestContext.Current.CancellationToken);

        Assert.True(pidWhileUp);
        Assert.Equal(0, outcome.Code);
        Assert.False(File.Exists(host.Paths.PidPath));
    }

    // A fake host takes the request, writes the bytes back and closes; the client reads with the real protocol.
    private static async Task<HostReply?> AskFakeAsync(byte[] reply)
    {
        using TempState state = new();
        state.Create();
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await using NamedPipeClientStream pipe = new(".", state.Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        // The fake listens before the client connects: its pipe is made before the first await.
        Task serve = ServeOnceAsync(state.Paths, reply, timeout.Token);
        await pipe.ConnectAsync(10_000, timeout.Token);
        HostReply? answered = await HostProtocol.SendAsync(pipe, "ping", [], "default", timeout.Token);
        await serve;
        return answered;
    }

    // Takes one request, writes the reply bytes (if any) and closes: a reply that is not whole ends there.
    private static async Task ServeOnceAsync(HostPaths paths, byte[] reply, CancellationToken cancellationToken)
    {
        await using FakeHost fake = new(paths);
        _ = await fake.AcceptAsync(cancellationToken);
        if (reply.Length is 0)
        {
            return;
        }

        await fake.WriteAsync(reply, cancellationToken);
    }

    [Fact]
    public async Task Stop_AnswersStopped_ThenTheHostLeavesAndTheSocketGoesAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "stop");
        HostOutcome outcome = await host.Outcome.WaitAsync(
            TimeSpan.FromSeconds(15),
            TimeProvider.System,
            TestContext.Current.CancellationToken);

        Assert.Equal(("stopped", 0), (reply.Line, reply.Code));
        Assert.Equal(0, outcome.Code);
        Assert.False(File.Exists(host.Paths.SocketPath));
    }

    [GeneratedRegex(@"^host pid=(?<pid>\d+) up=\d+s sessions=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PingLine { get; }
}
