using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Browser.Tests;

// The note of the host log when the close of a session's browser outlives its wait (the wait `end` gives it): one line
// when the wait ends without the close, one when the close finishes later. The wait is ended by a token cancelled
// before the close is asked (the close needs a round trip to the driver, so it never comes first): no timing race.
public sealed class CloseNoteTests
{
    [Fact]
    public async Task Close_ThatOutlivesItsWait_WritesTheNoteAndThenTheLaterEndAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await lab.AskAsync("s-close", "open", "/");
        Assert.Equal(0, open.Code);
        lab.Probe = async (session, _) =>
        {
            ISessionBrowser browser = session.Browser ?? throw new InvalidOperationException("no browser");
            using CancellationTokenSource ended = new();
            await ended.CancelAsync();
            await browser.CloseAsync(ended.Token);
            return new Answer("closed", ExitCode.Ok);
        };

        HostReply closed = await lab.AskAsync("s-close", "__probe");

        Assert.Equal((0, "closed"), (closed.Code, closed.Line));
        const string Who = "note=the close of the browser of session s-close ";
        Assert.Contains(ReadLog(lab), line => line.EndsWith(Who + "outlived its wait and goes on alone", StringComparison.Ordinal));
        string later = await LaterAsync(lab, Who);
        Assert.EndsWith(Who + "finished later", later, StringComparison.Ordinal);
    }

    // The line of the close's later end, as soon as the log has it (30 s at most).
    private static async Task<string> LaterAsync(LabHost lab, string who)
    {
        DateTimeOffset until = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (true)
        {
            string? later = ReadLog(lab).FirstOrDefault(line =>
                line.Contains(who, StringComparison.Ordinal) && line.Contains(" later", StringComparison.Ordinal));
            if (later is not null || TimeProvider.System.GetUtcNow() > until)
            {
                return later ?? "no later line";
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }

    private static string[] ReadLog(LabHost lab)
    {
        using FileStream stream = new(lab.Paths.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
