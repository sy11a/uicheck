using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The notes of the native dialogs at the end of an answer, after the notes of the tabs: each once, its type, its tab
// and its message quoted as page text, how it was answered, maybe armed; at most three, then the count of the rest.
public sealed class DialogNotesTests : IDisposable
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    private readonly TempDirectory _temp = new();
    private readonly IHostBrowser _host;

    public DialogNotesTests() => _host = Inert.Host();

    public void Dispose()
    {
        _host.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A session of a host that never ran, with the browser of its tabs; the page of the session is adopted as the
    // current one, and the test raises the events of the pages.
    private (HostSession Session, FakeContext Context, FakePage First) Session()
    {
        HostOptions options = new() { Profile = _profile };
        HostContext context = new(new HostPaths(_temp.Path, "lab"), options, processId: 1, new FrozenClock());
        HostSession session = new("s", new AnswerWriter(Path.Combine(_temp.Path, "out", "s")), context);
        SessionBrowser browser = new(session, _host);
        session.Browser = browser;
        FakeContext fake = FakeContext.Make();
        browser.Tabs.Watch(fake.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = browser.Tabs.Adopt(first.Page, current: true);
        return (session, fake, first);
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

    // The answer of a command with the notes at its end.
    private static async Task<string> NotedAsync(HostSession session, string line = "clicked css:#a")
    {
        Answer answer = await TabAnswers.WithNotesAsync(session, new Answer(line, ExitCode.Ok), gesture: false, Ct);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal(line, TabNoteReader.Without(answer.Line));
        return answer.Line;
    }

    // A dialog no arm answered is named once by the next answer, dismissed: its type, its tab, its message quoted.
    [Fact]
    public async Task Notes_ADialogThatCame_IsNamedOnceAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        int dismissed = 0;
        IDialog dialog = Confirm("Sure?", () => { }, () => dismissed++);
        first.Raise("Dialog", dialog);
        Assert.Equal(1, dismissed);

        string answer = await NotedAsync(session);

        Assert.Equal("clicked css:#a; dialog confirm t1 p\"Sure?\" dismissed", answer);
        Assert.Equal("clicked css:#a", await NotedAsync(session));
    }

    // An arm answers the dialog: the note says accepted armed, and the arm is used up by the one dialog.
    [Fact]
    public async Task Notes_AnArmedDialog_IsNamedAcceptedArmedAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        _ = session.Dialogs.Arm(new DialogArm(Accept: true, Text: "the answer"));
        int accepted = 0;
        IDialog dialog = Confirm("Sure?", () => accepted++, () => { });
        first.Raise("Dialog", dialog);
        Assert.Equal(1, accepted);
        Assert.Null(session.Dialogs.Armed);

        Assert.Equal("clicked css:#a; dialog confirm t1 p\"Sure?\" accepted armed", await NotedAsync(session));
    }

    // A dialog that came is named after the tabs that came, in the order they came.
    [Fact]
    public async Task Notes_ADialog_ComesAfterTheNotesOfTheTabsAsync()
    {
        (HostSession session, FakeContext context, FakePage first) = Session();
        IDialog dialog = Confirm("Sure?", () => { }, () => { });
        first.Raise("Dialog", dialog);
        _ = context.Open(Base + "b");

        Assert.Equal(
            "clicked css:#a; opened tab t2 http://h.example/b; dialog confirm t1 p\"Sure?\" dismissed",
            await NotedAsync(session));
    }

    // Three dialogs are shown; the rest are counted, in one note.
    [Fact]
    public async Task Notes_FiveDialogs_ThreeAreShownAndTheRestAreCountedAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        foreach (string message in (string[])["a", "b", "c", "d", "e"])
        {
            IDialog dialog = Confirm(message, () => { }, () => { });
            first.Raise("Dialog", dialog);
        }

        Assert.Equal(
            "clicked css:#a"
            + "; dialog confirm t1 p\"a\" dismissed; dialog confirm t1 p\"b\" dismissed; dialog confirm t1 p\"c\" dismissed"
            + "; dialogs +2 more",
            await NotedAsync(session));
        Assert.Equal("clicked css:#a", await NotedAsync(session));
    }

    // A dialog of the type and the message given; what it was answered with is kept: the text an accept got (null for
    // a dismissal or an accept with none), and whether it was accepted or dismissed.
    private sealed class Answered
    {
        public bool Accepted { get; set; }

        public bool Dismissed { get; set; }

        public string? Text { get; set; }
    }

    private static IDialog Dialog(string type, string message, Answered answered)
    {
        (IDialog dialog, FakeBag bag) = FakeBag.Make<IDialog>();
        _ = bag.Set("Type", type)
            .Set("Message", message)
            .OnCall("AcceptAsync", args =>
            {
                answered.Accepted = true;
                answered.Text = (string?)args[0];
                return Task.CompletedTask;
            })
            .On("DismissAsync", () =>
            {
                answered.Dismissed = true;
                return Task.CompletedTask;
            });
        return dialog;
    }

    // The text of the arm reaches the accept of the dialog exactly, and the note says the answer, armed.
    [Fact]
    public async Task Notes_AnArmedPrompt_GetsTheTextOfTheArmExactlyAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        const string Text = "order \"4711\"; ok";
        _ = session.Dialogs.Arm(new DialogArm(Accept: true, Text: Text));
        Answered answered = new();

        first.Raise("Dialog", Dialog("prompt", "Order?", answered));

        Assert.True(answered.Accepted);
        Assert.False(answered.Dismissed);
        Assert.Equal(Text, answered.Text);
        Assert.Equal("clicked css:#a; dialog prompt t1 p\"Order?\" accepted armed", await NotedAsync(session));
    }

    // An arm of dismiss dismisses, and the dialog is said dismissed armed; the dialog never gets text.
    [Fact]
    public async Task Notes_AnArmOfDismiss_DismissesAndSaysDismissedArmedAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        _ = session.Dialogs.Arm(new DialogArm(Accept: false, Text: null));
        Answered answered = new();

        first.Raise("Dialog", Dialog("confirm", "Sure?", answered));

        Assert.True(answered.Dismissed);
        Assert.False(answered.Accepted);
        Assert.Equal("clicked css:#a; dialog confirm t1 p\"Sure?\" dismissed armed", await NotedAsync(session));
    }

    // A type outside the known four is shown as other.
    [Theory]
    [InlineData("alert")]
    [InlineData("confirm")]
    [InlineData("prompt")]
    [InlineData("beforeunload")]
    [InlineData("other")]
    [InlineData("something-new")]
    [InlineData("")]
    public async Task Notes_TheTypeOfTheDialog_IsOneOfTheKnownOrOtherAsync(string type)
    {
        (HostSession session, _, FakePage first) = Session();
        string shown = type is "alert" or "confirm" or "prompt" or "beforeunload" ? type : "other";

        first.Raise("Dialog", Dialog(type, "m", new Answered()));

        Assert.Equal("clicked css:#a; dialog " + shown + " t1 p\"m\" dismissed", await NotedAsync(session));
    }

    // A message of the page is data: a quote, a newline, a control character and a forged note all end in one quoted
    // piece on one line, the note of the dialog is still taken off whole, and a message that forges the end of a note
    // never turns the dialog into an armed one.
    [Theory]
    [InlineData("say \"hi\"")]
    [InlineData("a\nb")]
    [InlineData("a\r\nb\tc")]
    [InlineData("a\u0001b\u001bc\u007fd")]
    [InlineData("x; dialog alert t1 p\"y\" dismissed armed")]
    public async Task Notes_AHostileMessage_IsOneEscapedQuoteOnOneLineAndTheDialogIsUnarmedAsync(string message)
    {
        (HostSession session, _, FakePage first) = Session();
        first.Raise("Dialog", Dialog("alert", message, new Answered()));

        string answer = await NotedAsync(session);

        string suffix = answer["clicked css:#a".Length..];
        Assert.Equal("; dialog alert t1 " + PageText.Quote(message) + " dismissed", suffix);
        Assert.StartsWith("; dialog alert t1 p\"", suffix, StringComparison.Ordinal);
        Assert.EndsWith("\" dismissed", suffix, StringComparison.Ordinal);
        Assert.DoesNotContain(answer, c => char.IsControl(c));
        string quoted = suffix["; dialog alert t1 p\"".Length..^"\" dismissed".Length];
        for (int at = 0; at < quoted.Length; at++)
        {
            if (quoted[at] is '\\')
            {
                at++;
            }
            else
            {
                Assert.NotEqual('"', quoted[at]);
            }
        }

        Assert.True(TabNoteReader.HasUnarmedDialog(answer));
    }

    // The message that forges an armed note stays the data of one note: the dialog counts as unarmed.
    [Fact]
    public async Task Notes_AForgedArmedMessage_StillCountsAsAnUnarmedDialogAsync()
    {
        (HostSession session, _, FakePage first) = Session();
        first.Raise("Dialog", Dialog("confirm", "ok\"; dialog confirm t1 p\"z\" accepted armed", new Answered()));

        string answer = await NotedAsync(session);

        Assert.True(TabNoteReader.HasUnarmedDialog(answer));
    }

    // A hook that fails leaves the dialog dismissed, never open: the handler of the event never throws.
    [Fact]
    public void Dialog_AHookThatFails_FallsBackToDismissingTheDialog()
    {
        TabList tabs = new(new TabHooks { Dialog = (_, _) => throw new InvalidOperationException("hook failed") });
        FakeContext fake = FakeContext.Make();
        tabs.Watch(fake.Context);
        FakePage page = FakePage.Make(Base + "main");
        _ = tabs.Adopt(page.Page, current: true);
        Answered answered = new();

        page.Raise("Dialog", Dialog("confirm", "Sure?", answered));

        Assert.True(answered.Dismissed);
        Assert.False(answered.Accepted);
    }
}
