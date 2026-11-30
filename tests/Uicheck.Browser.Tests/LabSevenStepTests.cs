using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The 7 steps of the lab check through the core addresses.
public sealed class LabSevenStepTests(LoggedInLab fixture, ITestOutputHelper output) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task Lab_SevenSteps_AllAnswerAsContractedAsync()
    {
        const string s = "seven";
        string[][] steps =
        [
            ["open", "/"],
            ["set", "css:#desc", "seven step check"],
            ["act", "role:button[name=\"Save\"]"],
            ["net", "*save*", "status"],
            ["get", "css:#status"],
            ["find", "ITM-"],
            ["cache"],
            ["shot", "css:#f1"],
        ];

        int total = 0;
        foreach (string[] command in steps)
        {
            if (command[0] is "net")
            {
                // The click answers before its request is done.
                await Task.Delay(1000, TestContext.Current.CancellationToken);
            }

            HostReply reply = await _lab.AskAsync(s, command);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"STEP {command[0]} [{reply.Code}] {reply.Line.Length}: {reply.Line}"));
            Assert.Equal(0, reply.Code);
            Assert.False(command[0] is "net" && reply.Line.StartsWith("0 matches", StringComparison.Ordinal), reply.Line);
            total += reply.Line.Length;
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"TOTAL {total}"));
        Assert.InRange(total, 1, 3000);
    }
}
