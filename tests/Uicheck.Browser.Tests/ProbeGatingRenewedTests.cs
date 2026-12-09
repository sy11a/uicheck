using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;
using static Uicheck.Browser.Tests.ProbeGatingKit;

namespace Uicheck.Browser.Tests;

// The gating of the probe of the login on the login a new sign-in renews while a session holds the context of the old
// one: the next command of the session answers the login renewed (exit 3), after a cache clear as well as after a dead
// page, whose restart opens its new context from the file the new sign-in wrote. The tests of the expired login are in
// ProbeGatingTests.
public sealed class ProbeGatingRenewedTests
{
    // A new sign-in writes the file of the state while the session holds its context of the old one.
    [Fact]
    public async Task NextCommand_AfterANewSignInUnderTheLiveContext_AnswersLoginRenewedCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Fixture.InvalidateLoginSessions();
        HostReply first = await lab.AskAsync("renewed", "open", "/");
        string before = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        Answer signedIn = await SiteLogin.SignInAsync(
            LabProfile.Make(lab.Fixture.BaseAddress, withBuild: true),
            lab.Paths,
            TimeSpan.FromSeconds(30),
            headless: true,
            TestContext.Current.CancellationToken);
        string renewed = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);

        HostReply reply = await lab.AskAsync("renewed", "open", "/");

        Assert.Equal("login expired: run uicheck login lab", first.Line);
        Assert.Equal("login saved: lab", signedIn.Line);
        Assert.NotEqual(before, renewed, StringComparer.Ordinal);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login renewed: rerun after uicheck stop", reply.Line);
        Assert.Equal(renewed, await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken));
    }

    // A new sign-in writes the file of the state after the cache clear carried the old context over.
    [Fact]
    public async Task NextProbe_AfterACacheClearAndANewSignIn_AnswersLoginRenewedCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply opened = await lab.AskAsync("swapped", "open", "/");
        HostReply clear = await lab.AskAsync("swapped", "cache", "clear");
        string before = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        await LoseTheLoginAsync(lab, "swapped");
        Answer signedIn = await SiteLogin.SignInAsync(
            LabProfile.Make(lab.Fixture.BaseAddress, withBuild: true),
            lab.Paths,
            TimeSpan.FromSeconds(30),
            headless: true,
            TestContext.Current.CancellationToken);
        string renewed = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);

        HostReply reply = await lab.AskAsync("swapped", "open", "/");

        Assert.Equal(0, opened.Code);
        Assert.Equal(0, clear.Code);
        Assert.Equal("login saved: lab", signedIn.Line);
        Assert.NotEqual(before, renewed, StringComparer.Ordinal);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login renewed: rerun after uicheck stop", reply.Line);
    }

    // The restart of a dead page opens its new context from the file, which a new sign-in has written by then.
    [Fact]
    public async Task NextCommand_AfterANewSignInAndADeadPage_RestartsWithTheRenewedLoginAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply opened = await lab.AskAsync("restarted", "open", "/");
        await LoseTheLoginAsync(lab, "restarted");
        HostReply lost = await lab.AskAsync("restarted", "open", "/");
        Answer signedIn = await SiteLogin.SignInAsync(
            LabProfile.Make(lab.Fixture.BaseAddress, withBuild: true),
            lab.Paths,
            TimeSpan.FromSeconds(30),
            headless: true,
            TestContext.Current.CancellationToken);
        HostReply gone = await lab.AskAsync("restarted", "__page-gone");

        HostReply reply = await lab.AskAsync("restarted", "get", "css:#desc");

        Assert.Equal(0, opened.Code);
        Assert.Equal("login expired: run uicheck login lab", lost.Line);
        Assert.Equal("login saved: lab", signedIn.Line);
        Assert.Equal("page gone", gone.Line);
        Assert.True(reply.Code is 0, reply.Line);
        Assert.StartsWith(
            "page restarted: reopened " + lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority) + "/, marks lost; ",
            reply.Line,
            StringComparison.Ordinal);
        Assert.False(reply.Line.StartsWith("login renewed: ", StringComparison.Ordinal), reply.Line);
    }
}
