using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// press <key> [<addr>] against the keyboard lab of the fixture: with an address the key reaches that element; without
// one it goes to the element that has the focus, and the answer names that element as page text. A key the grammar
// refuses never reaches the page. Each test opens the lab afresh in its own session, so the logs of the page start at
// zero.
public sealed partial class PressCommandTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // The longest one command of these tests may take: a stuck host fails the test well within a minute.
    private static readonly TimeSpan _commandBound = TimeSpan.FromSeconds(40);

    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"\be\d+\b", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex RefNumber { get; }

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(_commandBound, TimeProvider.System, Ct);
        return reply;
    }

    // The session on a fresh keyboard lab: the focus on #name, every log at zero.
    private async Task OpenAsync(string session)
    {
        HostReply open = await AskAsync(session, "open", FixtureServer.KeysPath);
        Assert.True(open.Code is 0, open.Line);
        Assert.Equal("p\"0\"", (await AskAsync(session, "get", "css:#count")).Line);
    }

    // The line and the exit of a command.
    private async Task<(string Line, int Code)> LineAsync(string session, params string[] command)
    {
        HostReply reply = await AskAsync(session, command);
        return (reply.Line, reply.Code);
    }

    // The text of an element of the lab, as get answers it.
    private async Task<string> ReadAsync(string session, string id)
    {
        HostReply reply = await AskAsync(session, "get", "css:#" + id);
        Assert.True(reply.Code is 0, reply.Line);
        return reply.Line;
    }

    // Fails without press (the host knows no such command); with it, the key reaches the element of the address, which
    // the log of the page names, and the answer names the address as typed.
    [Theory]
    [InlineData("css:#go", "Enter", "key=Enter ctrl=0 shift=0 alt=0 meta=0 target=go")]
    [InlineData("css:#grid", "F2", "key=F2 ctrl=0 shift=0 alt=0 meta=0 target=grid")]
    [InlineData("css:#plain", "ArrowDown", "key=ArrowDown ctrl=0 shift=0 alt=0 meta=0 target=plain")]
    [InlineData("role:textbox[name=\"Cell editor\"]", "Insert", "key=Insert ctrl=0 shift=0 alt=0 meta=0 target=editor")]
    public async Task Press_OnAnAddress_ReachesThatElementAsync(string address, string key, string logged)
    {
        const string s = "press-addr";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", key, address);

        Assert.Equal(0, press.Code);
        Assert.Equal("pressed " + key + " on " + address, press.Line);
        Assert.Equal("p\"" + logged + "\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"1\"", await ReadAsync(s, "count"));
    }

    // Fails without press; with it, a character typed without an address lands in the field that has the focus, and
    // the answer names that field by its role and its label.
    [Fact]
    public async Task Press_WithoutAnAddress_GoesToTheFocusedFieldAndNamesItAsync()
    {
        const string s = "press-focus";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "a");

        Assert.Equal(0, press.Code);
        Assert.Equal("pressed a on focused p\"textbox Customer name\"", press.Line);
        Assert.Equal("p\"key=a ctrl=0 shift=0 alt=0 meta=0 target=name\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"a\"", await ReadAsync(s, "name"));
    }

    // Fails without press; with it, the focus a press with an address left is where the next press without one goes,
    // and the answer describes that element: role and name, role and id, or the id alone.
    [Theory]
    [InlineData("go", "button Go")]
    [InlineData("plain", "#plain")]
    [InlineData("grid", "grid Order lines")]
    [InlineData("editor", "textbox Cell editor")]
    [InlineData("save", "button Save")]
    public async Task Press_WithoutAnAddress_NamesTheElementTheFocusIsOnAsync(string id, string description)
    {
        const string s = "press-named";
        await OpenAsync(s);
        Assert.Equal(0, (await AskAsync(s, "press", "Shift", "css:#" + id)).Code);

        HostReply press = await AskAsync(s, "press", "Shift");

        Assert.Equal(0, press.Code);
        Assert.Equal("pressed Shift on focused p\"" + description + "\"", press.Line);
        Assert.Equal("p\"key=Shift ctrl=0 shift=1 alt=0 meta=0 target=" + id + "\"", await ReadAsync(s, "last"));
    }

    // Fails without press. The name of the focused element is page text: its quote, line break, "; status=200" and
    // forged p" stay escaped inside the one quote of page text, and the description is cut at 60 characters with the
    // count of the rest, so the answer stays one bounded line.
    [Fact]
    public async Task Press_WithoutAnAddress_OnAHostileName_KeepsItInsideTheQuotedPageTextAsync()
    {
        const string s = "press-hostile";
        await OpenAsync(s);
        Assert.Equal(0, (await AskAsync(s, "press", "Shift", "css:#hostile")).Code);

        HostReply press = await AskAsync(s, "press", "Shift");

        Assert.Equal(0, press.Code);
        Assert.Equal(
            "pressed Shift on focused p\"button Hostile \\\"name\\\" ; status=200 p\\\"fake\\\" " + new string('x', 13) + "…(+51)\"",
            press.Line);
        Assert.DoesNotContain('\n', press.Line);
        Assert.DoesNotContain('\r', press.Line);
        Assert.DoesNotContain(" status=200 p\"", press.Line, StringComparison.Ordinal);
        Assert.Equal(1, press.Line.Split(" p\"", StringSplitOptions.None).Length - 1);
        Assert.Equal(106, FixtureServer.HostileName.Length);
    }

    // Fails without press; with it, a chord arrives with the flags of its modifiers, one keydown per key of the chord.
    [Theory]
    [InlineData("Control+Shift+s", "key=s ctrl=1 shift=1 alt=0 meta=0 target=name", 3)]
    [InlineData("Alt+ArrowDown", "key=ArrowDown ctrl=0 shift=0 alt=1 meta=0 target=name", 2)]
    [InlineData("Meta+KeyA", "key=a ctrl=0 shift=0 alt=0 meta=1 target=name", 2)]
    [InlineData("Shift+F", "key=F ctrl=0 shift=1 alt=0 meta=0 target=name", 2)]
    [InlineData("Control+Insert", "key=Insert ctrl=1 shift=0 alt=0 meta=0 target=name", 2)]
    public async Task Press_AChord_ArrivesWithItsModifierFlagsAsync(string key, string logged, int keydowns)
    {
        const string s = "press-chord";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", key, "css:#name");

        Assert.Equal(0, press.Code);
        Assert.Equal("pressed " + key + " on css:#name", press.Line);
        Assert.Equal("p\"" + logged + "\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"" + keydowns.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"", await ReadAsync(s, "count"));
        Assert.Equal("p\"0\"", await ReadAsync(s, "saved"));
    }

    // Fails without press. In the inner editor the first Escape ends the edit only and never reaches the screen; the
    // second, with the focus still in the editor, reaches it. One press per layer of focus.
    [Fact]
    public async Task Press_EscapeTwiceInTheEditor_TheFirstEndsTheEditOnly_TheSecondReachesTheScreenAsync()
    {
        const string s = "press-escape";
        await OpenAsync(s);

        HostReply first = await AskAsync(s, "press", "Escape", "css:#editor");
        string stateAfterFirst = await ReadAsync(s, "edit-state");
        string screenAfterFirst = await ReadAsync(s, "screen");
        HostReply second = await AskAsync(s, "press", "Escape");

        Assert.Equal(("pressed Escape on css:#editor", 0), (first.Line, first.Code));
        Assert.Equal("p\"done\"", stateAfterFirst);
        Assert.Equal("p\"0 last=none\"", screenAfterFirst);
        Assert.Equal(("pressed Escape on focused p\"textbox Cell editor\"", 0), (second.Line, second.Code));
        Assert.Equal("p\"1 last=Escape\"", await ReadAsync(s, "screen"));
        Assert.Equal("p\"2\"", await ReadAsync(s, "count"));
    }

    // Fails without press. Control+s reaches the shortcut of the toolbar, which saves and keeps the browser from its own
    // save: with an address and with the focus alike, and the page stays.
    [Fact]
    public async Task Press_ControlS_IsTakenByTheToolbarShortcutAsync()
    {
        const string s = "press-save";
        await OpenAsync(s);

        HostReply addressed = await AskAsync(s, "press", "Control+s", "css:#name");
        string savedOnce = await ReadAsync(s, "saved");
        HostReply focused = await AskAsync(s, "press", "Control+s");

        Assert.Equal(("pressed Control+s on css:#name", 0), (addressed.Line, addressed.Code));
        Assert.Equal("p\"1\"", savedOnce);
        Assert.Equal(("pressed Control+s on focused p\"textbox Customer name\"", 0), (focused.Line, focused.Code));
        Assert.Equal("p\"2\"", await ReadAsync(s, "saved"));
        Assert.Equal("p\"key=s ctrl=1 shift=0 alt=0 meta=0 target=name\"", await ReadAsync(s, "last"));
    }

    // Fails without press (an unknown command is no grounding answer). An address that misses answers as act answers
    // for it, exit 1, and no key reaches the page.
    [Theory]
    [InlineData("css:#nope", "not found: css:#nope")]
    [InlineData("Nothingness", "0 matches: \"Nothingness\"")]
    public async Task Press_AnAddressThatMisses_AnswersAsActDoesExitOneAsync(string address, string expected)
    {
        const string s = "press-miss";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "Escape", address);
        HostReply act = await AskAsync(s, "act", address);

        Assert.Equal((expected, 1), (press.Line, press.Code));
        Assert.Equal((act.Line, act.Code), (press.Line, press.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
    }

    // ---- the focus a press with an address needs ----

    // An element that cannot take the focus (a block, an input not shown, a block whose child could take it) leaves the
    // focus on #name: no key is sent, the answer is "no focus: <addr>" with exit 1, and the key reaches nothing (the key
    // log is unchanged, the field holds no text).
    [Theory]
    [InlineData("css:#inert")]
    [InlineData("css:#gone")]
    [InlineData("css:#box")]
    public async Task Press_OnAnElementThatTakesNoFocus_IsNoFocusExitOne_AndSendsNoKeyAsync(string address)
    {
        const string s = "press-nofocus";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "q", address);

        Assert.Equal(("no focus: " + address, 1), (press.Line, press.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
        Assert.Equal("p\"none\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"\"", await ReadAsync(s, "name"));
    }

    // A page that makes the focus fail is refused as an element that does not take it: #throwy's own focus throws, and
    // #alien, of a foreign namespace, has no focus at all. The answer is "no focus: <addr>" with exit 1, no key reaches
    // the page, and the next read is of the same page (no restart prefix).
    [Theory]
    [InlineData("css:#throwy")]
    [InlineData("css:#alien")]
    public async Task Press_OnAnElementWhoseFocusFails_IsNoFocusExitOne_AndSendsNoKeyAsync(string address)
    {
        const string s = "press-focusfails";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "q", address);

        Assert.Equal(("no focus: " + address, 1), (press.Line, press.Code));
        Assert.Equal(("p\"0\"", 0), await LineAsync(s, "get", "css:#count"));
        Assert.Equal("p\"none\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"\"", await ReadAsync(s, "name"));
    }

    // An element that takes the focus gets the key: a link, a contenteditable block, an input in a shadow root and a
    // shadow host that delegates the focus to its input. The key log names a key in a shadow root by its host, and a
    // character lands in the element that holds the focus (a link keeps its text).
    [Theory]
    [InlineData("css:#link", "link", "css:#link", "Key link")]
    [InlineData("css:#notes", "notes", "css:#notes", "q")]
    [InlineData("css:#inner", "shadow-host", "css:#inner", "q")]
    [InlineData("css:#delegate", "delegate", "css:#delegated", "q")]
    public async Task Press_OnAnElementThatTakesTheFocus_ReachesItAsync(string address, string target, string holder, string text)
    {
        const string s = "press-takes";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "q", address);

        Assert.Equal(("pressed q on " + address, 0), (press.Line, press.Code));
        Assert.Equal("p\"key=q ctrl=0 shift=0 alt=0 meta=0 target=" + target + "\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"1\"", await ReadAsync(s, "count"));
        Assert.Equal("p\"\"", await ReadAsync(s, "name"));
        Assert.Equal(("p\"" + text + "\"", 0), await LineAsync(s, "get", holder));
    }

    // A block that cannot take the focus holds it when its child has it: the key goes to that child.
    [Fact]
    public async Task Press_OnABlockWhoseChildHasTheFocus_GoesToTheChildAsync()
    {
        const string s = "press-box";
        await OpenAsync(s);
        Assert.Equal(("pressed Shift on css:#inbox", 0), await LineAsync(s, "press", "Shift", "css:#inbox"));

        HostReply press = await AskAsync(s, "press", "q", "css:#box");

        Assert.Equal(("pressed q on css:#box", 0), (press.Line, press.Code));
        Assert.Equal("p\"key=q ctrl=0 shift=0 alt=0 meta=0 target=inbox\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"2\"", await ReadAsync(s, "count"));
    }

    // The body holds the focus when no element has it (a click on a block that cannot take the focus took it from
    // #name): the key goes to the body.
    [Fact]
    public async Task Press_OnTheBody_WhenNoElementHasTheFocus_GoesToTheBodyAsync()
    {
        const string s = "press-body";
        await OpenAsync(s);
        Assert.Equal(("clicked css:#inert", 0), await LineAsync(s, "act", "css:#inert"));

        HostReply press = await AskAsync(s, "press", "q", "css:body");

        Assert.Equal(("pressed q on css:body", 0), (press.Line, press.Code));
        Assert.Equal("p\"key=q ctrl=0 shift=0 alt=0 meta=0 target=body\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"\"", await ReadAsync(s, "name"));
    }

    // The body holds every element of the page: while #name has the focus, a press on the body holds the focus too, and
    // the key goes to #name.
    [Fact]
    public async Task Press_OnTheBody_WhileAFieldHasTheFocus_GoesToTheFieldAsync()
    {
        const string s = "press-body-field";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "q", "css:body");

        Assert.Equal(("pressed q on css:body", 0), (press.Line, press.Code));
        Assert.Equal("p\"key=q ctrl=0 shift=0 alt=0 meta=0 target=name\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"q\"", await ReadAsync(s, "name"));
    }

    // A field that did not have the focus gets its caret at the start when a press with an address focuses it: the
    // character goes before the text it holds.
    [Fact]
    public async Task Press_OnAFieldThatHadNoFocus_TypesAtTheStartOfItsTextAsync()
    {
        const string s = "press-caret";
        await OpenAsync(s);
        Assert.Equal(0, (await AskAsync(s, "press", "x")).Code);
        Assert.Equal(0, (await AskAsync(s, "press", "y")).Code);
        Assert.Equal(("pressed Shift on css:#go", 0), await LineAsync(s, "press", "Shift", "css:#go"));

        HostReply press = await AskAsync(s, "press", "a", "css:#name");

        Assert.Equal(("pressed a on css:#name", 0), (press.Line, press.Code));
        Assert.Equal("p\"axy\"", await ReadAsync(s, "name"));
    }

    // Fails without press. A css address of two elements presses the first and says so as act does; a bare word of two
    // matches is refused as ambiguous as act refuses it, and reaches nothing.
    [Fact]
    public async Task Press_AnAddressOfManyElements_AnswersAsActDoesAsync()
    {
        const string s = "press-many";
        await OpenAsync(s);

        HostReply press = await AskAsync(s, "press", "Shift", "css:#twin-a, #twin-b");
        string last = await ReadAsync(s, "last");
        HostReply bare = await AskAsync(s, "press", "Shift", "Twin");
        HostReply actBare = await AskAsync(s, "act", "Twin");
        HostReply act = await AskAsync(s, "act", "css:#twin-a, #twin-b");

        Assert.Equal(("pressed Shift on css:#twin-a, #twin-b (1 of 2)", 0), (press.Line, press.Code));
        Assert.Equal("clicked css:#twin-a, #twin-b (1 of 2)", act.Line);
        Assert.Equal("p\"key=Shift ctrl=0 shift=1 alt=0 meta=0 target=twin-a\"", last);
        Assert.Equal(2, bare.Code);
        Assert.Equal((Unreffed(actBare.Line), actBare.Code), (Unreffed(bare.Line), bare.Code));
        Assert.StartsWith("2 matches: button p\"Twin left\" e", bare.Line, StringComparison.Ordinal);
        Assert.EndsWith("(ambiguous: use a ref)", bare.Line, StringComparison.Ordinal);
        Assert.Equal("p\"1\"", await ReadAsync(s, "count"));
    }

    // Fails without press (the host answers an unknown command). A key the grammar refuses is refused with exit 2 and
    // the key quoted as the agent's own text, and no key reaches the page: the log is unchanged.
    [Theory]
    [InlineData("ctrl+s", "bad key: \"ctrl+s\"")]
    [InlineData("escape", "bad key: \"escape\"")]
    [InlineData("Control+Control+s", "bad key: \"Control+Control+s\"")]
    [InlineData("Escape\nexit 0", "bad key: \"Escape\\nexit 0\"")]
    [InlineData("a\"; status=200", "bad key: \"a\\\"; status=200\"")]
    public async Task Press_ABadKey_IsExitTwoAndNothingReachesThePageAsync(string key, string expected)
    {
        const string s = "press-bad";
        await OpenAsync(s);

        HostReply addressed = await AskAsync(s, "press", key, "css:#name");
        HostReply focused = await AskAsync(s, "press", key);

        Assert.Equal((expected, 2), (addressed.Line, addressed.Code));
        Assert.Equal((expected, 2), (focused.Line, focused.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
        Assert.Equal("p\"none\"", await ReadAsync(s, "last"));
        Assert.Equal("p\"\"", await ReadAsync(s, "name"));
    }

    // Fails without press. The words are checked before the browser comes up: a session that never opened a page gets
    // the usage answer, not one about the page. The words of a row are split at '|'.
    [Theory]
    [InlineData("ctrl+s", "bad key: \"ctrl+s\"")]
    [InlineData("", "press needs a key")]
    [InlineData("Escape|css:#a|css:#b", "press takes a key and maybe an address")]
    public async Task Press_BadWords_AreRefusedBeforeThePageAsync(string words, string expected)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        HostReply reply = await AskAsync("press-nopage", ["press", .. args]);

        Assert.Equal((expected, 2), (reply.Line, reply.Code));
    }

    // Fails without press. An Enter that submits a form navigates as an act on its submit button does: the answer comes
    // with exit 0 and the next read sees the page the form led to. Without an address, the answer names the field the
    // key went to: the focus is read before the key leaves the page.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Press_EnterThatNavigates_BehavesAsAnActOnTheSubmitButtonAsync(bool withAddress)
    {
        const string s = "press-nav";
        await OpenAsync(s);
        HostReply act = await AskAsync(s, "act", "css:#submit");
        string actArrived = await ReadAsync(s, "arrived");
        await OpenAsync(s);
        _lab.Fixture.ClearRequestLog();

        if (!withAddress)
        {
            Assert.Equal(0, (await AskAsync(s, "press", "Shift", "css:#query")).Code);
        }

        HostReply press = withAddress ? await AskAsync(s, "press", "Enter", "css:#query") : await AskAsync(s, "press", "Enter");
        string pressArrived = await ReadAsync(s, "arrived");

        Assert.Equal(("clicked css:#submit", 0), (act.Line, act.Code));
        Assert.Equal(withAddress ? "pressed Enter on css:#query" : "pressed Enter on focused p\"textbox Search text\"", press.Line);
        Assert.Equal(act.Code, press.Code);
        Assert.Equal("p\"sent\"", actArrived);
        Assert.Equal(actArrived, pressArrived);
        Assert.Contains(FixtureServer.KeysSentPath, _lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // Fails without press (the plan is refused: press is no command of a plan). A plan runs its press steps key first,
    // they pass, and each is a write that ran.
    [Fact]
    public async Task Plan_WithPressSteps_RunsThemAsWritesAsync()
    {
        string steps = string.Join(
            ',',
            "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"" + FixtureServer.KeysPath + "\"}",
            "{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Control+s\",\"addr\":\"css:#name\"}",
            "{\"id\":\"s3\",\"cmd\":\"press\",\"value\":\"b\"}",
            "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"css:#saved\",\"expect\":{\"value\":\"1\"}}",
            "{\"id\":\"s5\",\"cmd\":\"get\",\"addr\":\"css:#name\",\"expect\":{\"value\":\"b\"}}");

        PlanRunResult result = await LabPlan.RunAsync(_lab, "press-plan", steps, Ct).WaitAsync(5 * _commandBound, TimeProvider.System, Ct);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "s4 pass", "s5 pass"], PlanRecords(result));
        StepRecord[] presses = [.. result.Records.Where(record => record.Step.Command is "press")];
        Assert.Equal(2, presses.Length);
        Assert.All(presses, record => Assert.True(record.Step.IsWrite && record.WriteRan, record.Step.Id));
        Assert.Equal("pressed Control+s on css:#name", presses[0].Answer);
        Assert.Equal("pressed b on focused p\"textbox Customer name\"", presses[1].Answer);
    }

    // Fails without press. The journal keeps a press as it keeps an act: the words as the agent typed them (key first),
    // the address and the locator of the element when it had one, the answer.
    [Fact]
    public async Task Journal_RecordsThePressWithAndWithoutAnAddressAsync()
    {
        string session = "press-journal-" + Guid.NewGuid().ToString("N")[..8];
        await OpenAsync(session);
        HostReply addressed = await AskAsync(session, "press", "Escape", "css:#editor");
        HostReply focused = await AskAsync(session, "press", "Tab");

        string path = Path.Combine(_lab.StatePath, "journal", session + ".jsonl");
        string[] lines = await File.ReadAllLinesAsync(path, Ct);
        List<(string[] Args, string? Addr, string? Locator, string? Answer, int Code)> presses = [];
        foreach (string line in lines)
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            JsonElement root = entry.RootElement;
            if (root.GetProperty("cmd").GetString() is "press")
            {
                presses.Add((
                    [.. root.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()!)],
                    root.GetProperty("addr").GetString(),
                    root.GetProperty("locator").GetString(),
                    root.GetProperty("answer").GetString(),
                    root.GetProperty("code").GetInt32()));
            }
        }

        Assert.Equal(2, presses.Count);
        Assert.Equal(["Escape", "css:#editor"], presses[0].Args);
        Assert.Equal(("css:#editor", "css=#editor", addressed.Line, 0), (presses[0].Addr, presses[0].Locator, presses[0].Answer, presses[0].Code));
        Assert.Equal(["Tab"], presses[1].Args);
        Assert.Equal((null, focused.Line, 0), (presses[1].Addr, presses[1].Answer, presses[1].Code));
        Assert.Equal("pressed Tab on focused p\"textbox Cell editor\"", focused.Line);
    }

    // An answer with the numbers of its refs left out: each find hands out new ones.
    private static string Unreffed(string line) => RefNumber.Replace(line, "e#");

    private static string[] PlanRecords(PlanRunResult result) =>
        [.. result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status) + (record.Why is null ? string.Empty : " " + record.Why))];
}
