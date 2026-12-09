using Uicheck.Core.Sites;

namespace Uicheck.Core.Tests.Sites;

// The helpers of the tests of the bounds of the login, shared by SiteLoginBoundTests, SiteLoginDriverBoundTests and
// SiteLoginSignInBoundTests: the profile of the site "lab" and the bounds the tests share. The bounds run on the system
// clock, so the tests wait them for real.
internal static class SiteLoginBoundKit
{
    // The site the profile names, so every answer of the login names its origin.
    internal const string Base = "http://h.example/";

    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    internal const int Limit = 90_000;

    internal static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the probe waits for its page and its element.
    internal static readonly TimeSpan _wait = TimeSpan.FromSeconds(1);

    // The time the operator may take to sign in, when the sign-in must not reach it.
    internal static readonly TimeSpan _signIn = TimeSpan.FromMinutes(1);

    // The time after which a test stops the command, while a call is held.
    internal static readonly TimeSpan _stopAfter = TimeSpan.FromMilliseconds(300);

    // How long after the stop a command may still take when it stops a making or a look: well below the bound of the
    // call (10 s) it would wait out if the stop did not end the wait.
    internal static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(8);

    // How long after the stop a command may still take when it stops the close of the browser: well below the bound of
    // the close (5 s) it would wait out if the stop did not end the wait.
    internal static readonly TimeSpan _closeStopSlack = TimeSpan.FromSeconds(4);

    // How early a timer of a stop or of a wait may fire as the stopwatch reads it: a timer counts the coarse tick of the
    // system clock.
    internal static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The time a go-to or a wait for the element the driver never answers is waited for: the timeout of the probe and
    // the margin of the driver.
    internal static TimeSpan ProbeBound => _wait + LoginCall.Margin;
}
