using Uicheck.Acuui;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Browser.Tests;

// The journal half of the park exit check, in this process: the 7 steps of the lab check through the host park into a
// test with one call per step, in the order of the journal, and the baseline of the marked shot. The child
// `dotnet test` of that test from the shipped template and package is Uicheck.Host.Tests/ParkExitTests: a
// process start makes a test large (R-025).
public sealed class ParkExitTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task SevenStepJournal_ParksIntoOneCallPerStepAndTheShotBaselineAsync()
    {
        const string session = "exit-journal";
        await SevenStepsAsync(session);

        string parkDir = Directory.CreateTempSubdirectory("uct-park-").FullName;
        try
        {
            Assert.SkipWhen(GitWorkTree.Find(parkDir) is not null, "the temp directory lies inside a git work tree");
            Answer answer = ParkCommand.Run(new ParkArguments
            {
                Site = "lab",
                ParkDir = parkDir,
                StateDirectory = _lab.StatePath,
                JournalPath = Path.Combine(_lab.StatePath, "journal", HostPaths.SafeName(session) + ".jsonl"),
                Journal = session,
                Name = "LabCheck",
                ShotAsserts = [7],
                Layer = new AcuuiLayer(),
                Version = "0.0.0",
            });

            Assert.True(answer.Code is ExitCode.Ok, answer.Line);
            Assert.Contains(" steps=7 ", answer.Line, StringComparison.Ordinal);
            Assert.Contains(" baselines=1 category=SO301000 repo=none", answer.Line, StringComparison.Ordinal);
            string pending = Path.Combine(parkDir, "parked", "pending");
            string[] calls =
            [
                .. (await File.ReadAllLinesAsync(Path.Combine(pending, "LabCheck.cs"), TestContext.Current.CancellationToken))
                    .Where(line => line.Contains(" // step ", StringComparison.Ordinal))
                    .Select(line => line[(line.IndexOf(" // step ", StringComparison.Ordinal) + 4)..]),
            ];
            Assert.Equal(
                ["step 1 open", "step 2 set", "step 3 act", "step 4 net", "step 5 get", "step 6 cache", "step 7 shot"],
                calls,
                StringComparer.Ordinal);
            Assert.True(File.Exists(Path.Combine(pending, "LabCheck.step7.verified.png")));
        }
        finally
        {
            Directory.Delete(parkDir, recursive: true);
        }
    }

    // The 7 steps of the lab check (LabSevenStepAcuuiTests), each exit 0.
    private async Task SevenStepsAsync(string session)
    {
        string[][] steps =
        [
            ["open", "SO301000"],
            ["set", "Order.Description", "lab check"],
            ["act", "save"],
            ["net", "*save*", "status"],
            ["get", "Details"],
            ["cache"],
            ["shot", "Order.OrderNbr"],
        ];
        foreach (string[] command in steps)
        {
            if (command[0] is "net")
            {
                // The click answers before its request is done.
                await Task.Delay(1000, TestContext.Current.CancellationToken);
            }

            HostReply reply = await _lab.AskAsync(session, command);
            Assert.True(reply.Code is 0, command[0] + ": " + reply.Line);
        }
    }
}
