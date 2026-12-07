using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The dialog command through its whole run on the fakes: the arm it sets (accept, accept with the text of a prompt,
// dismiss), the old arm a new one replaces, the arm `dialog` alone tells, the words it refuses before any browser comes
// up, and the restart of the page that takes the arm away while the dialogs that came are said all the same.
public sealed class DialogCommandTests : IDisposable
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A session with the file of its login ready and its probe alive (no command probes before a restart), and the
    // browser of the host: a context of its own for every open, each with its page.
    private (HostSession Session, IHostBrowser Host) Started()
    {
        string state = Path.Combine(_temp.Path, "state");
        _ = Directory.CreateDirectory(state);
        HostPaths paths = new(state, "lab");
        Assert.True(StorageState.Save(paths, "{}"));
        HostContext context = new(paths, new HostOptions { Profile = _profile }, processId: 1, new FrozenClock());
        HostSession session = new("s", new AnswerWriter(Path.Combine(_temp.Path, "out", "s")), context);
        session.NoteProbe(context.Time.GetUtcNow());
        return (session, FakeHostBrowser.Make(() => OwnContext()));
    }

    // A context of the fake browser: it makes a page of the site at once, and every page of it goes where it is sent
    // and shows the element of the probe (a probe makes its own page in the context of the session).
    private static object OwnContext()
    {
        FakeContext context = FakeContext.Make();
        context.NewPages = () => Page();
        return context.Context;
    }

    private static FakePage Page()
    {
        FakePage page = FakePage.Make(Base);
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.Set("First", locator)
            .On("WaitForAsync", () => Task.CompletedTask)
            .On("IsVisibleAsync", () => Task.FromResult(true));
        _ = page.On("Locator", () => locator).On("GotoAsync", () => Task.FromResult<IResponse?>(null));
        return page;
    }

    // A dialog of the page of the session: a confirm of the message given, whose answers the test counts.
    private static IDialog Confirm(string message, Action accepted, Action dismissed)
    {
        (IDialog dialog, FakeBag bag) = FakeBag.Make<IDialog>();
        _ = bag.Set("Type", "confirm")
            .Set("Message", message)
            .On("AcceptAsync", () =>
            {
                accepted();
                return Task.CompletedTask;
            })
            .On("DismissAsync", () =>
            {
                dismissed();
                return Task.CompletedTask;
            });
        return dialog;
    }

    // The page of the session now, as the fakes made it.
    private static FakePage Current(HostSession session) => (FakePage)(object)session.Page!;

    // ---- the arm the command sets ----

    [Fact]
    public async Task Run_AnArmOfAccept_IsSetAndSaidAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, ["accept"], Ct);

        Assert.Equal(new Answer("dialog armed accept", ExitCode.Ok), answer);
        Assert.Equal(new DialogArm(Accept: true, Text: null), session.Dialogs.Armed);
    }

    // The text of a prompt is the rest of the words joined, shown quoted as the agent's own text (no page-data marker).
    [Fact]
    public async Task Run_AnArmOfAcceptWithText_ShowsTheTextQuotedAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, ["accept", "order", "4711"], Ct);

        Assert.Equal(new Answer("dialog armed accept \"order 4711\"", ExitCode.Ok), answer);
        Assert.Equal(new DialogArm(Accept: true, Text: "order 4711"), session.Dialogs.Armed);
    }

    [Fact]
    public async Task Run_AnArmOfDismiss_IsSetAndSaidAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, ["dismiss"], Ct);

        Assert.Equal(new Answer("dialog armed dismiss", ExitCode.Ok), answer);
        Assert.Equal(new DialogArm(Accept: false, Text: null), session.Dialogs.Armed);
    }

    // One arm at a time: the new one replaces the old and says so, naming the old one as it was shown.
    [Fact]
    public async Task Run_ANewArm_ReplacesTheOldOneAndSaysSoAsync()
    {
        (HostSession session, IHostBrowser host) = Started();
        _ = await new DialogCommand(host).RunAsync(session, ["accept", "for the prompt"], Ct);

        Answer answer = await new DialogCommand(host).RunAsync(session, ["dismiss"], Ct);

        Assert.Equal(new Answer("dialog armed dismiss (replaced accept \"for the prompt\")", ExitCode.Ok), answer);
        Assert.Equal(new DialogArm(Accept: false, Text: null), session.Dialogs.Armed);
    }

    // `dialog` alone tells the arm: not armed when none is set, the arm as it was set otherwise.
    [Fact]
    public async Task Run_DialogAlone_TellsTheArmAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer none = await new DialogCommand(host).RunAsync(session, [], Ct);
        Assert.Equal(new Answer("dialog not armed", ExitCode.Ok), none);

        _ = await new DialogCommand(host).RunAsync(session, ["accept", "the text"], Ct);

        Answer told = await new DialogCommand(host).RunAsync(session, [], Ct);

        Assert.Equal(new Answer("dialog armed accept \"the text\"", ExitCode.Ok), told);
        Assert.Equal(new DialogArm(Accept: true, Text: "the text"), session.Dialogs.Armed);
    }

    // The words the command does not take are refused before any browser comes up.
    [Theory]
    [InlineData("arm")]
    [InlineData("DISMISS")]
    [InlineData("dismiss", "now")]
    public async Task Run_WordsTheCommandDoesNotTake_AreRefusedWithUsageAsync(params string[] args)
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, args, Ct);

        Assert.Equal(new Answer(DialogWords.Refused, ExitCode.Usage), answer);
        Assert.Null(session.Dialogs.Armed);
        Assert.Null(session.Browser);
    }

    // The text of a prompt over its cap is refused too.
    [Fact]
    public async Task Run_ATextOverItsCap_IsRefusedWithUsageAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, ["accept", new string('a', 257)], Ct);

        Assert.Equal(new Answer(DialogWords.Refused, ExitCode.Usage), answer);
        Assert.Null(session.Browser);
    }

    // `dialog disarm` takes the arm away with no dialog answered by it, and says not armed.
    [Fact]
    public async Task Run_Disarm_TakesTheArmAwayAndSaysNotArmedAsync()
    {
        (HostSession session, IHostBrowser host) = Started();
        _ = await new DialogCommand(host).RunAsync(session, ["accept", "x"], Ct);

        Answer answer = await new DialogCommand(host).RunAsync(session, ["disarm"], Ct);

        Assert.Equal(new Answer("dialog not armed", ExitCode.Ok), answer);
        Assert.Null(session.Dialogs.Armed);
        Assert.Equal("dialog not armed", (await new DialogCommand(host).RunAsync(session, [], Ct)).Line);
    }

    // The text of the agent is quoted as its own: a quote and a newline in it are escaped, and it never carries the
    // marker of page data.
    [Fact]
    public async Task Run_AnArmTextWithAQuote_IsEscapedAndOwnAsync()
    {
        (HostSession session, IHostBrowser host) = Started();

        Answer answer = await new DialogCommand(host).RunAsync(session, ["accept", "say \"hi\""], Ct);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal("dialog armed accept " + PageText.QuoteOwn("say \"hi\"", DialogWords.MaxText), answer.Line);
        Assert.DoesNotContain("p\"", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', answer.Line);
    }

    // ---- the swap of the browser by a cache clear disarms ----

    // A fresh browser the clear of the cache swaps in disarms the dialogs of the session: the arm was set for the pages
    // that are gone. A dialog that came before the swap is still said by the next answer, and one of the fresh page is
    // dismissed without an arm.
    [Fact]
    public async Task CacheClear_TheFreshBrowserSwap_DisarmsAndTheDialogsThatCameAreStillSaidAsync()
    {
        (HostSession session, IHostBrowser host) = Started();
        _ = await new DialogCommand(host).RunAsync(session, [], Ct);
        FakePage old = Current(session);

        int dismissed = 0;
        IDialog before = Confirm("Before?", () => { }, () => dismissed++);
        old.Raise("Dialog", before);
        Assert.Equal(1, dismissed);
        _ = session.Dialogs.Arm(new DialogArm(Accept: true, Text: null));

        Answer cleared = await CacheClear.RunAsync(
            session, host, _profile, blank: true, CacheClear.Deadline, step: null, Ct);

        Assert.Equal(ExitCode.Ok, cleared.Code);
        Assert.NotSame(old, Current(session));
        Assert.Null(session.Dialogs.Armed);

        int fresh = 0;
        IDialog after = Confirm("After?", () => { }, () => fresh++);
        Current(session).Raise("Dialog", after);
        Assert.Equal(1, fresh);

        Answer told = await new DialogCommand(host).RunAsync(session, [], Ct);

        Assert.Equal(
            "dialog not armed; dialog confirm t1 p\"Before?\" dismissed; dialog confirm t1 p\"After?\" dismissed",
            told.Line);
    }

    // ---- the restart of the page disarms ----

    // An arm set before a restart is gone after it: `dialog` alone says not armed, and the dialog after the restart is
    // dismissed without an arm. The dialogs that came before are said by the answer that took them all the same.
    [Fact]
    public async Task Restart_TakesTheArmAway_AndTheDialogsThatCameAreStillSaidAsync()
    {
        (HostSession session, IHostBrowser host) = Started();
        _ = await new DialogCommand(host).RunAsync(session, ["accept"], Ct);

        int accepted = 0;
        IDialog first = Confirm("Sure?", () => accepted++, () => { });
        Current(session).Raise("Dialog", first);
        Assert.Equal(1, accepted);

        // The arm was used up by the dialog: the new one is no replacement. The answer of the command that takes the
        // notes says the dialog that came, accepted armed.
        Answer armed = await new DialogCommand(host).RunAsync(session, ["dismiss"], Ct);
        Assert.Equal("dialog armed dismiss; dialog confirm t1 p\"Sure?\" accepted armed", armed.Line);

        ((FakeHostBrowser)(object)host).Generation = 1;
        session.Browser!.MarkDead();
        Answer restarted = await new DialogCommand(host).RunAsync(session, [], Ct);
        Assert.Equal("page restarted: reopened http://h.example/, marks lost; dialog not armed", restarted.Line);

        int dismissed = 0;
        IDialog second = Confirm("Again?", () => { }, () => dismissed++);
        Current(session).Raise("Dialog", second);
        Assert.Equal(1, dismissed);

        Answer after = await new DialogCommand(host).RunAsync(session, [], Ct);
        Assert.Equal("dialog not armed; dialog confirm t1 p\"Again?\" dismissed", after.Line);
    }
}
