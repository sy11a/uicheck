using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The page opens and closes popups on its own timers (24 of them, one every 150 ms, each closed by itself or by the
// page shortly after; after the last the page closes any still open and says the churn is done once all are closed)
// while commands run in a loop. The loop starts as soon as the click that starts the churn is
// answered and runs at least two whole rounds of its commands, and on until the page says the churn is done: the
// commands run beside the popups from the start of the churn to its end, however slow the machine is. No command
// hangs, the current tab is read every time, no answer names a tab that the list contradicts once the churn is over,
// and the host is still alive. Without the tabs the popups are never seen; with a list that is not guarded, the events
// of the pages beside the commands break it.
public sealed partial class TabStressTests
{
    // The longest one command may take under the churn: a command never waits on the events of the pages.
    private static readonly TimeSpan _oneCommand = TimeSpan.FromSeconds(15);

    // The least count of whole rounds of the commands the loop runs.
    private const int Rounds = 2;

    [GeneratedRegex(@"^(opened|closed) tab t(?<n>\d+)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex NoteOfATab { get; }

    [GeneratedRegex(@"\bt(?<n>\d+) ", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ListedTab { get; }

    [Fact]
    public async Task Churn_CommandsBesidePopupsThatComeAndGo_NeverHangAndStayConsistentAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        const string s = "tabs-churn";
        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.TabsPath)).Code);
        HostReply churn = await AskAsync(lab, s, "act", "css:#churn");
        Assert.Equal(0, churn.Code);
        List<string> notes = [.. Notes(churn.Line)];
        string[][] rounds = [["get", "css:#who"], ["tabs"], ["net", "*__tabs/brief*"], ["errors"], ["net", "--all-tabs", "*__tabs/brief*"], ["get", "css:#churned"]];

        long start = TimeProvider.System.GetTimestamp();
        int asked = 0;
        string churned = string.Empty;
        while (asked < Rounds * rounds.Length || churned is not "p\"done\"")
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(45), "the churn did not end");
            string[] command = rounds[asked % rounds.Length];
            long sent = TimeProvider.System.GetTimestamp();
            HostReply reply = await lab.AskAsync(s, command).WaitAsync(_oneCommand, TimeProvider.System, TestContext.Current.CancellationToken);
            Assert.True(TimeProvider.System.GetElapsedTime(sent) < _oneCommand, string.Join(' ', command));
            Assert.True(reply.Code is 0, string.Join(' ', command) + ": " + reply.Line);
            notes.AddRange(Notes(reply.Line));
            if (command is ["get", "css:#who"])
            {
                Assert.Equal("p\"main\"", Own(reply.Line));
            }

            if (command is ["get", "css:#churned"])
            {
                churned = Own(reply.Line);
            }

            asked++;
        }

        (HostReply tabs, List<string> settled) = await TabsUntilAsync(lab, s, "1 tab,");
        notes.AddRange(settled);
        HostReply ping = await lab.AskAsync("default", "ping");

        Assert.Equal("1 tab, current t1: t1 " + Origin(lab) + FixtureServer.TabsPath, Own(tabs.Line));
        Assert.Equal(0, ping.Code);

        // Every tab a note names is a popup of the churn (t2 to t25), never the current one, and every tab it said
        // came is gone from the list now that the churn is over.
        int[] named = [.. notes.Select(note => NoteOfATab.Match(note)).Where(match => match.Success)
            .Select(match => int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture)),
        ];
        Assert.NotEmpty(named);
        Assert.All(named, number => Assert.InRange(number, 2, 25));
        int[] listed = [.. ListedTab.Matches(Own(tabs.Line)).Select(match => int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal([1], listed);
        Assert.Equal("p\"main\"", Own((await AskAsync(lab, s, "get", "css:#who")).Line));
    }
}
