using System.Runtime.CompilerServices;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Browser;

namespace Uicheck.Core.Tests.Sites;

// The helpers of the bound tests of the probe of the login, shared by LoginProbeBoundTests and
// LoginProbeCallBoundTests: the profile of the site "lab", the bounds the tests share, a fake context whose making of a
// page the tests hold or complete, the pause of a while of the system clock, and the leaving of a failed task nobody
// observes behind with its collection. The bounds run on the system clock, so the tests wait them for real.
internal static class LoginProbeBoundKit
{
    // The site the profile names, so every answer of the probe names its origin.
    internal const string Base = "http://h.example/";

    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    internal const int Limit = 60_000;

    internal static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the probe waits for its page and its element.
    internal static readonly TimeSpan _wait = TimeSpan.FromSeconds(1);

    // The time after which a test stops the command, while the making is held.
    internal static readonly TimeSpan _stopAfter = TimeSpan.FromMilliseconds(300);

    // How long after the stop the probe may still take: well below the bound of the making (10 s) it would wait out
    // if the stop did not end the wait.
    internal static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(8);

    // How early a timer of a stop or of a wait may fire as the stopwatch reads it: a timer counts the coarse tick of the
    // system clock.
    internal static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // A fake context whose making of a page ends with the page given, or goes on until the test ends it.
    internal static (FakeContext Context, FakeMaking Making) Context(ProbePage? page)
    {
        FakeContext context = FakeContext.Make();
        FakeMaking making = new();
        context.NewPage = making;
        if (page is not null)
        {
            making.Complete(page.Fake);
        }

        return (context, making);
    }

    // A failed task nobody observes. Nothing keeps it alive after this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void FaultUnobserved(string message)
    {
        TaskCompletionSource source = new();
        source.SetException(new InvalidOperationException(message));
    }

    // Collects what has ended and runs the finalizers, which raise the event for a failed task nobody observed; the
    // continuations that observe a failure run on the pool just after it, so each round yields first.
    internal static async Task CollectAsync()
    {
        for (int round = 0; round < 10; round++)
        {
            await Task.Yield();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
