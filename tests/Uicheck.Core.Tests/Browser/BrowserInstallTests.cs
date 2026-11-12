using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The install of the browser, with a fake driver: the real driver and the network are never touched.
public sealed class BrowserInstallTests
{
    [Fact]
    public void Run_DriverExitsZero_AnswersInstalled()
    {
        Answer answer = BrowserInstall.Run(_ => 0);

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
    }

    [Fact]
    public void Run_DriverExitsNonZero_AnswersTheExitNumberWithExit3()
    {
        Answer answer = BrowserInstall.Run(_ => 7);

        Assert.Equal(
            "browser install failed: driver exit 7; check the network or HTTPS_PROXY, then run it again",
            answer.Line);
        Assert.Equal(ExitCode.Unavailable, answer.Code);
    }

    [Fact]
    public void Run_DriverThrows_AnswersDriverErrorWithoutTheExceptionText()
    {
        Answer answer = BrowserInstall.Run(_ => throw new DirectoryNotFoundException("secret path /x/y"));

        Assert.Equal("browser install failed: driver error", answer.Line);
        Assert.DoesNotContain("secret", answer.Line, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Unavailable, answer.Code);
    }

    [Fact]
    public void Run_PassesExactlyInstallChromium_Once()
    {
        List<string[]> calls = [];

        _ = BrowserInstall.Run(arguments =>
        {
            calls.Add(arguments);
            return 0;
        });

        string[] only = Assert.Single(calls);
        Assert.Equal(["install", "chromium"], only);
    }

    [Fact]
    public void Run_NullDriver_Throws() =>
        Assert.Throws<ArgumentNullException>(() => BrowserInstall.Run(null!));
}
