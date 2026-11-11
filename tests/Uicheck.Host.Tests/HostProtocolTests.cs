using System.Globalization;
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

        HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");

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
        HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");

        Assert.Equal(0, received);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Frame_OfExactlyOneMebibyteOfJunk_GetsNoReplyAndHostKeepsServingAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        int received = await Wire.SendRawAsync(host.Paths, HostProtocol.MaxFrame, new byte[HostProtocol.MaxFrame]);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");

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

        _ = await Wire.SendJsonAsync(host.Paths, json ?? string.Empty);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");

        Assert.False(host.Outcome.IsCompleted);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task UnknownCommand_AnswersUsageCode2Async()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", "frobnicate");

        Assert.Equal(2, reply.Code);
        Assert.DoesNotContain('\n', reply.Line);
    }

    [Fact]
    public async Task Sessions_AreCounted_AnotherSessionAddsOneAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply first = await Wire.AskAsync(host.Paths, "default", "ping");
        HostReply second = await Wire.AskAsync(host.Paths, "other", "ping");
        HostReply third = await Wire.AskAsync(host.Paths, "other", "ping");

        Assert.EndsWith("sessions=1", first.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", second.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", third.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionNames_AreSanitised_SoPathLikeNamesShareTheirCleanNameAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        _ = await Wire.AskAsync(host.Paths, "a/b", "ping");
        HostReply dashed = await Wire.AskAsync(host.Paths, "a-b", "ping");
        HostReply dots = await Wire.AskAsync(host.Paths, "..", "ping");
        HostReply empty = await Wire.AskAsync(host.Paths, string.Empty, "ping");
        HostReply defaultSession = await Wire.AskAsync(host.Paths, "default", "ping");

        // The start-up ping of the test kit made the default session: two sessions in all.
        Assert.EndsWith("sessions=2", dashed.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", dots.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", empty.Line, StringComparison.Ordinal);
        Assert.EndsWith("sessions=2", defaultSession.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_AnswersStopped_ThenTheHostLeavesAndTheSocketGoesAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", "stop");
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
