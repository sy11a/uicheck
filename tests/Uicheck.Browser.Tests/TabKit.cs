using Uicheck.Core.Host;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Browser.Tests;

// The helpers of the tab tests: a command of a lab bounded in time, the answer of a command without the notes of the
// tabs at its end, those notes, and a bounded wait on the list of the tabs.
internal static class TabKit
{
    // The longest one command of these tests may take: a stuck host fails the test well within a minute.
    public static readonly TimeSpan CommandBound = TimeSpan.FromSeconds(40);

    // The longest a wait for the tabs to settle may take.
    public static readonly TimeSpan SettleBound = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The origin of the fixture as an answer shows it for the site itself.
    public static string Origin(LabHost lab) => lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);

    public static async Task<HostReply> AskAsync(LabHost lab, string session, params string[] command)
    {
        HostReply reply = await lab.AskAsync(session, command).WaitAsync(CommandBound, TimeProvider.System, Ct);
        return reply;
    }

    // The answer of the command itself: without the head of a restart and the notes of the tabs at its end.
    public static string Own(string line) => AnswerReading.Own(line, out _);

    // The notes of the tabs at the end of an answer, each without its "; ".
    public static string[] Notes(string line)
    {
        string rest = line[TabNoteReader.Without(line).Length..];
        return rest.Length is 0 ? [] : rest[2..].Split("; ");
    }

    // Asks for the list of the tabs until it starts with what the test waits for, with the notes of every answer on the way;
    // the test fails when the list does not get there in time.
    public static async Task<(HostReply Last, List<string> Notes)> TabsUntilAsync(LabHost lab, string session, string start)
    {
        List<string> notes = [];
        long began = TimeProvider.System.GetTimestamp();
        HostReply tabs;
        while (true)
        {
            tabs = await AskAsync(lab, session, "tabs");
            notes.AddRange(Notes(tabs.Line));
            if (Own(tabs.Line).StartsWith(start, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        Assert.True(Own(tabs.Line).StartsWith(start, StringComparison.Ordinal), tabs.Line);
        return (tabs, notes);
    }

    // The words of every journal entry of a command in a session, in order.
    public static async Task<List<string[]>> JournalAsync(LabHost lab, string session, string command)
    {
        string path = Path.Combine(lab.StatePath, "journal", session + ".jsonl");
        string[] lines = await File.ReadAllLinesAsync(path, Ct);
        List<string[]> found = [];
        foreach (string line in lines)
        {
            using System.Text.Json.JsonDocument entry = System.Text.Json.JsonDocument.Parse(line);
            System.Text.Json.JsonElement root = entry.RootElement;
            if (string.Equals(root.GetProperty("cmd").GetString(), command, StringComparison.Ordinal))
            {
                found.Add([.. root.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()!)]);
            }
        }

        return found;
    }
}
