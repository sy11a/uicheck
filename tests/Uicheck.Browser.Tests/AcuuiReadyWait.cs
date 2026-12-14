using System.Globalization;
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
        HostReply reply = await OnceAsync(lab, session, Half, command);
        return reply;
    }

    // The same against a bound the caller gives (see HeldControlAsync): the failure carries the measured time.
    internal static async Task<HostReply> OnceAsync(LabHost lab, string session, TimeSpan bound, params string[] command)
    {
        (HostReply reply, TimeSpan took) = await TimedAsync(lab, session, command);
        Assert.True(took < bound, $"{string.Join(' ', command)} took {took}, not under {bound}: {reply.Line}");
        return reply;
    }

    // The control of a load-tolerant bound: a screen that never builds itself (LD302000) is held by the acuui layer for
    // its whole ready wait, so opening it measures, in this run and under this load, what a held command costs. A
    // command that is not held is asserted under half of that (HalfOf), a command that is held takes as long as the
    // control and fails. The control is asserted to be held at all: it answers the timeout, after at least the wait.
    internal static async Task<TimeSpan> HeldControlAsync(LabHost acuuiLab, string session)
    {
        (HostReply reply, TimeSpan took) = await TimedAsync(acuuiLab, session, "open", "LD302000");
        Assert.True(reply.Code is 4 && took >= Wait - TimeSpan.FromMilliseconds(500), $"the held control open LD302000 took {took}, exit {reply.Code.ToString(CultureInfo.InvariantCulture)}: {reply.Line}");
        return took;
    }

    // The bound of a command that is not held, from the measured control.
    internal static TimeSpan HalfOf(TimeSpan control) => control / 2;

    // Sends a read that changes nothing, against a bound the caller gives; see the version without a bound.
    internal static async Task<HostReply> ReadAsync(LabHost lab, string session, TimeSpan bound, params string[] command)
    {
        HostReply reply = await ReadBoundedAsync(lab, session, bound, command);
        return reply;
    }

    // Sends a read that changes nothing up to three times, each try giving the exit code of the first, until one try
    // takes less than half the ready wait, and returns the answer of that try for the caller to check (a find names its
    // match by a fresh element reference each time, so the lines of the tries may differ): a burst of load on the machine slows one try, not
    // every one. A read held by the wait takes the whole wait on every try, so no try passes and the test fails with
    // the time of each.
    internal static async Task<HostReply> ReadAsync(LabHost lab, string session, params string[] command)
    {
        HostReply reply = await ReadBoundedAsync(lab, session, Half, command);
        return reply;
    }

    private static async Task<HostReply> ReadBoundedAsync(LabHost lab, string session, TimeSpan bound, string[] command)
    {
        List<TimeSpan> took = [];
        int? first = null;
        for (int index = 0; index < Tries; index++)
        {
            (HostReply reply, TimeSpan time) = await TimedAsync(lab, session, command);
            first ??= reply.Code;
            Assert.True(first == reply.Code, reply.Line);
            took.Add(time);
            if (time < bound)
            {
                return reply;
            }
        }

        throw FailException.ForFailure($"{string.Join(' ', command)}: no try under {bound}: {string.Join(", ", took.Select(time => $"{time}"))}");
    }
}
