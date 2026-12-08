using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// Login probe gating.
public sealed class ProbeGatingTests
{
    [Fact]
    public async Task FirstCommand_WithNoStorageState_AnswersCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: false);

        HostReply reply = await lab.AskAsync("nostate", "open", "/");

        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

    [Fact]
    public async Task FirstCommandOfANewSession_AfterTheServerEndedTheLogin_AnswersLoginExpiredCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply ok = await lab.AskAsync("alive", "open", "/");
        lab.Fixture.InvalidateLoginSessions();

        HostReply reply = await lab.AskAsync("fresh", "open", "/");

        Assert.Equal(0, ok.Code);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

    // The probe of the first command fails and the session keeps its live context, so the next command probes again.
    [Fact]
    public async Task NextCommand_WithTheStateFileUntouched_StillAnswersLoginExpiredAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Fixture.InvalidateLoginSessions();
        HostReply first = await lab.AskAsync("kept", "open", "/");

        HostReply reply = await lab.AskAsync("kept", "open", "/");

        Assert.Equal(3, first.Code);
        Assert.Equal("login expired: run uicheck login lab", first.Line);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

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

    // The cache clear carries the live state of the old context over, whose text is not the text of the file: the file
    // has one line end more here. The file itself does not change, so the login is lost and not renewed.
    [Fact]
    public async Task NextProbe_AfterACacheClearWithTheStateFileUntouched_AnswersLoginExpiredCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await AddALineEndToTheStateFileAsync(lab);
        HostReply opened = await lab.AskAsync("cleared", "open", "/");
        HostReply clear = await lab.AskAsync("cleared", "cache", "clear");
        await LoseTheLoginAsync(lab, "cleared");

        HostReply reply = await lab.AskAsync("cleared", "open", "/");

        Assert.Equal(0, opened.Code);
        Assert.Equal(0, clear.Code);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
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

    private static async Task AddALineEndToTheStateFileAsync(LabHost lab)
    {
        string saved = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        Assert.True(StorageState.Save(lab.Paths, saved + "\n"));
    }

    // The site forgets its sign-ins, and the session forgets its last probe, so its next command probes again.
    private static async Task LoseTheLoginAsync(LabHost lab, string session)
    {
        lab.Fixture.InvalidateLoginSessions();
        lab.Probe = (live, _) =>
        {
            live.NoteProbe(DateTimeOffset.MinValue);
            return Task.FromResult(new Answer("probe forgotten", ExitCode.Ok));
        };
        HostReply forgotten = await lab.AskAsync(session, "__probe");
        Assert.Equal("probe forgotten", forgotten.Line);
    }
}
