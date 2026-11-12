using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The 7 steps of the lab check through the layer (plan section 3).
public sealed partial class LabSevenStepAcuuiTests(LoggedInAcuuiLab fixture, ITestOutputHelper output)
    : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("status=p\"Saved\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Saved { get; }

    [Fact]
    public async Task Lab_SevenSteps_AllAnswerAsContractedAndStayUnder350Async()
    {
        const string s = "seven";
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

        int total = 0;
        foreach (string[] command in steps)
        {
            if (command[0] is "net")
            {
                // The click answers before its request is done.
                await Task.Delay(1000, TestContext.Current.CancellationToken);
            }

            HostReply reply = await _lab.AskAsync(s, command);
            if (command[0] is "net")
            {
                Assert.Matches(Saved, reply.Line);
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"STEP {command[0]} [{reply.Code}] {reply.Line.Length}: {reply.Line}"));
            Assert.Equal(0, reply.Code);
            total += reply.Line.Length;
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"TOTAL {total}"));
        Assert.InRange(total, 1, 350);
    }
}
