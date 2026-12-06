using Uicheck.Core.Host;
using Xunit;
using Xunit.Sdk;

namespace Uicheck.Browser.Tests;

// The time bound of a command that must not wait for a screen or a dashboard of the acuui layer. The layer waits up to
// its ready wait (20 s) for a screen or a dashboard to be ready, and a command held by that wait takes the whole wait.
// A command that is not held answers far under half of it, even on a loaded machine.
internal static class AcuuiReadyWait
{
    // The ready wait of the acuui layer, the same for a screen and a dashboard.
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    // Half the ready wait: a command quicker than that was not held to the end of the wait.
    internal static readonly TimeSpan Half = Wait / 2;

    // The most tries of a read: the first and two more.
    private const int Tries = 3;

    // A command and the time it took.
    internal static async Task<(HostReply Reply, TimeSpan Took)> TimedAsync(LabHost lab, string session, params string[] command)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply reply = await lab.AskAsync(session, command);
        return (reply, TimeProvider.System.GetElapsedTime(began));
    }

    // Sends a command once and asserts it answered under half the ready wait; for a command that cannot be sent again
    // without a change, such as an open.
    internal static async Task<HostReply> OnceAsync(LabHost lab, string session, params string[] command)
    {
        (HostReply reply, TimeSpan took) = await TimedAsync(lab, session, command);
        Assert.True(took < Half, $"{string.Join(' ', command)} took {took}, not under {Half}: {reply.Line}");
        return reply;
    }

    // Sends a read that changes nothing up to three times, each try giving the exit code of the first, until one try
    // takes less than half the ready wait, and returns the answer of that try for the caller to check (a find names its
    // match by a fresh element reference each time, so the lines of the tries may differ): a burst of load on the machine slows one try, not
    // every one. A read held by the wait takes the whole wait on every try, so no try passes and the test fails with
    // the time of each.
    internal static async Task<HostReply> ReadAsync(LabHost lab, string session, params string[] command)
    {
        List<TimeSpan> took = [];
        int? first = null;
        for (int index = 0; index < Tries; index++)
        {
            (HostReply reply, TimeSpan time) = await TimedAsync(lab, session, command);
            first ??= reply.Code;
            Assert.True(first == reply.Code, reply.Line);
            took.Add(time);
            if (time < Half)
            {
                return reply;
            }
        }

        throw FailException.ForFailure($"{string.Join(' ', command)}: no try under {Half}: {string.Join(", ", took.Select(time => $"{time}"))}");
    }
}
