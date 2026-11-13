using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Parked.Tests;

internal static class ParkedAssert
{
    // The message of the failure of a step: a parked test fails with an NUnit assertion.
    public static async Task<string> FailureAsync(Func<Task> step)
    {
        NUnit.Framework.AssertionException exception =
            await Assert.ThrowsAsync<NUnit.Framework.AssertionException>(step);
        return exception.Message;
    }

    // The line of the cache command up to the timing of the bundle, which differs from page to page.
    public static string CacheVerdict(string line)
    {
        int timing = line.IndexOf(" from_cache=", StringComparison.Ordinal);
        Assert.True(timing > 0, line);
        return line[..timing];
    }

    // The hints at the end of the line of the cache command of a layer; empty when there are none.
    public static string CacheHints(string line)
    {
        int hints = line.IndexOf("; hints: ", StringComparison.Ordinal);
        return hints < 0 ? string.Empty : line[hints..];
    }

    // The same step of the host and of the helper: the line of the host with exit 0 is what the helper
    // expects, and any other answer of the host is the line the helper fails with.
    public static async Task ParityOfGetAsync(LabHost lab, string session, LabParked test, string address)
    {
        HostReply host = await lab.AskAsync(session, "get", address);
        if (host.Code is 0)
        {
            await test.ExpectGetStepAsync(host.Line, address);
            return;
        }

        string message = await FailureAsync(async () => await test.ExpectGetStepAsync("p\"x\"", address));
        Assert.Equal(host.Line, message);
    }
}
