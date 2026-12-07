using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Cli.Tests;

// SendCapturedAsync, the sender of the plan and the check path, with start-if-missing on and no host running: the
// drop of a plan's arm (dialog disarm) never starts a host, any other command does. The start is seen without a
// process being spawned: the state root holds the file of the old layout, so the guard refuses the state directory
// right where a start would begin, and the refusal line is the answer of a start. A start that was tried answers
// that line; a start that was not tried answers "no host".
public sealed class SendCapturedTests
{
    // The longest any of these tests may take.
    private const int Limit = 60_000;

    // The drop with start-if-missing on and no host: "no host", exit 0, and no start was tried.
    [Fact(Timeout = Limit)]
    public async Task SendCaptured_TheDropWithNoHost_StartsNoHost_AndAnswersNoHostAsync()
    {
        using CliSandbox sandbox = new();
        HostPaths paths = RefusingPaths(sandbox);

        HostReply reply = await Program.SendCapturedAsync(
            new HostClient(paths, "default"),
            "dialog",
            ["disarm"],
            startIfMissing: true,
            TestContext.Current.CancellationToken);

        Assert.Equal(new HostReply("no host", (int)ExitCode.Ok), reply);
        Assert.False(File.Exists(paths.PidPath));
    }

    // The control: the same send of a command that is not the drop tries a start (the guard refuses it with its line),
    // so the harness sees a start, and the "no host" of the drop means that none was tried.
    [Fact(Timeout = Limit)]
    public async Task SendCaptured_ACommandThatIsNotTheDrop_TriesToStartAHostAsync()
    {
        using CliSandbox sandbox = new();
        HostPaths paths = RefusingPaths(sandbox);

        HostReply reply = await Program.SendCapturedAsync(
            new HostClient(paths, "default"),
            "dialog",
            ["accept"],
            startIfMissing: true,
            TestContext.Current.CancellationToken);

        Assert.NotEqual("no host", reply.Line, StringComparer.Ordinal);
        Assert.Equal(
            StateDirectoryCheck.Refused(StateDirectoryRefusal.OldLayout, paths.StateDirectory).Message,
            reply.Line);
    }

    // The paths of the site "lab" whose state root holds the file of the old layout: a start is refused by the guard
    // before any process is spawned.
    private static HostPaths RefusingPaths(CliSandbox sandbox)
    {
        sandbox.MakeStateDirectory("lab");
        File.WriteAllText(StateDirectoryCheck.OldStorageState(sandbox.StateOf("lab")), "{}");
        HostPaths paths = new(sandbox.StateOf("lab"), "lab");
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        return paths;
    }
}
