using System.Text.RegularExpressions;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The writer of a parked test: a pure function from the steps of a journal to the source of a test. The text of a
// journal is the text of a page, so every line of the body must be one of the allowed call shapes, and the page may
// only be inside a literal.
public sealed partial class ParkedTestWriterTests
{
    // One literal: plain characters and \uXXXX escapes only.
    private const string L = "\"(?:[A-Za-z0-9 _.,:;/#()\\[\\]=*?!@+-]|\\\\u[0-9a-f]{4})*\"";

    private const string N = "-?[0-9]+";

    private const string Expect = "new NetExpect\\(" + L + ", " + N + "(?:, " + L + ")?\\)";

    private const string Args = L + "(?:, " + L + ")*";

    // Every call shape the writer may emit, and nothing else on a line of the body.
    private const string BodyLine =
        "^        await (?:OpenAsync\\(" + Args + "\\)"
        + "|SetAsync\\(" + Args + "\\)"
        + "|ActAsync\\(" + Args + "\\)"
        + "|PressAsync\\(" + Args + "\\)"
        + "|TabAsync\\(" + Args + "\\)"
        + "|FrameAsync\\(" + L + "\\)"
        + "|ExpectGetAsync\\(" + L + "(?:, " + L + ")+\\)"
        + "|ExpectNetAsync\\(" + L + ", (?:" + L + "|null), " + N + "(?:, " + Expect + ")*\\)"
        + "|ExpectFreshAsync\\(\\)"
        + "|ExpectTreeAsync\\(" + L + ", " + L + "\\)"
        + "|ExpectShotAsync\\(" + L + ", " + L + "\\)"
        + "|MarkAsync\\(\\)"
        + "); // step [0-9]+ (?:open|set|act|press|tab|frame|get|net|cache|tree|shot|mark)\\z";

    // The fixed second line of the header: no journal text in it.
    internal const string SecretLine = "// Values typed with set are replayed as recorded: check that none is a secret.";

    private const string FreshCache = "build=p\"2025.1\" page=p\"2025.1\" stale=no from_cache=yes transfer=0 delivery=0";

    [GeneratedRegex(BodyLine, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    internal static partial Regex AllowedLine { get; }

    private static ParkStep Step(int number, string command, string[] args, string answer = "ok", int code = 0, string? address = null) =>
        new(number, command, args, address, locator: null, answer, code, mark: 0);

    private static ParkResult Write(
        ParkStep[] steps,
        int[]? trees = null,
        int[]? shots = null,
        string name = "SalesOrderSave",
        string site = "lab",
        string category = "SO301000",
        string version = "1.2.3") =>
        ParkedTestWriter.Write(new ParkRequest(site, name, steps, trees ?? [], shots ?? [], category, version));

    // The source a test of the shape must have, byte for byte.
    internal static string Expected(string name, string categoryLiteral, string siteLiteral, string version, params string[] body)
    {
        string calls = string.Concat(body.Select(line => "        " + line + "\n"));
        return "// Parked by uicheck " + version + ". Review, then move to parked/ to accept.\n"
            + SecretLine + "\n"
            + "using NUnit.Framework;\n"
            + "using Uicheck.Testing;\n"
            + "\n"
            + "namespace Parked;\n"
            + "\n"
            + "[TestFixture]\n"
            + "[Category(" + categoryLiteral + ")]\n"
            + "public sealed class " + name + " : ParkedTest\n"
            + "{\n"
            + "    protected override string Site => " + siteLiteral + ";\n"
            + "\n"
            + "    [Test]\n"
            + "    public async Task " + name + "Async()\n"
            + "    {\n"
            + calls
            + "    }\n"
            + "}\n";
    }

    // The lines of the body of the method of the test.
    internal static string[] BodyOf(string source, string name)
    {
        string[] lines = source.Split('\n');
        int start = Array.IndexOf(lines, "    public async Task " + name + "Async()") + 2;
        int end = Array.IndexOf(lines, "    }", start);
        return lines[start..end];
    }

    private static string[] Trimmed(string source) =>
        [.. BodyOf(source, "SalesOrderSave").Select(line => line.TrimStart())];

    private static string One(ParkStep step, int[]? trees = null, int[]? shots = null)
    {
        ParkResult result = Write([step, Step(99, "open", ["Z"])], trees, shots);
        Assert.True(result.IsWritten, result.Error);
        string[] body = BodyOf(result.Source!, "SalesOrderSave");
        return body.Length is 2 ? body[0].TrimStart() : "(skipped)";
    }

    // --- the example of the brief ---

    [Fact]
    public void Write_TheSevenStepJournal_GivesTheExampleFileByteForByte()
    {
        ParkStep[] steps =
        [
            Step(1, "open", ["SO301000"], "SO301000 loaded"),
            Step(2, "set", ["Order.Description", "lab check"], "ok"),
            Step(3, "act", ["save"], "ok"),
            Step(4, "net", ["*save*", "status"], "1 match: POST /api/save 200 1,234 B status=p\"Saved\""),
            Step(5, "get", ["Details"], "p\"3 rows\""),
            Step(6, "cache", [], FreshCache),
            Step(7, "shot", ["Order.OrderNbr"], "/home/u/state/out/s/shot-7.png 100x50 tokens=12"),
        ];

        ParkResult result = Write(steps, shots: [7]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(7, result.Replayed);
        Assert.Equal(4, result.Asserts);
        Assert.Equal(0, result.Skipped);
        const string Example =
            "// Parked by uicheck 1.2.3. Review, then move to parked/ to accept.\n" +
            "// Values typed with set are replayed as recorded: check that none is a secret.\n" +
            "using NUnit.Framework;\n" +
            "using Uicheck.Testing;\n" +
            "\n" +
            "namespace Parked;\n" +
            "\n" +
            "[TestFixture]\n" +
            "[Category(\"SO301000\")]\n" +
            "public sealed class SalesOrderSave : ParkedTest\n" +
            "{\n" +
            "    protected override string Site => \"lab\";\n" +
            "\n" +
            "    [Test]\n" +
            "    public async Task SalesOrderSaveAsync()\n" +
            "    {\n" +
            "        await OpenAsync(\"SO301000\"); // step 1 open\n" +
            "        await SetAsync(\"Order.Description\", \"lab check\"); // step 2 set\n" +
            "        await ActAsync(\"save\"); // step 3 act\n" +
            "        await ExpectNetAsync(\"*save*\", \"status\", 1, new NetExpect(\"POST\", 200, \"p\\u0022Saved\\u0022\")); // step 4 net\n" +
            "        await ExpectGetAsync(\"p\\u00223 rows\\u0022\", \"Details\"); // step 5 get\n" +
            "        await ExpectFreshAsync(); // step 6 cache\n" +
            "        await ExpectShotAsync(\"Order.OrderNbr\", \"step7\"); // step 7 shot\n" +
            "    }\n" +
            "}\n";
        Assert.Equal(Example, result.Source);
        Assert.DoesNotContain('\r', result.Source!);
        Assert.NotEqual((char)0xFEFF, result.Source![0]);
    }

    // --- the mapping rules ---

    [Fact]
    public void Write_OpenSetAct_ReplayEveryArgumentInOrder_AndNeverTheAddressOrLocator()
    {
        ParkStep set = new(2, "set", ["Order.Description", "v", "extra"], "Order.Description", "role=textbox", "ok", 0, 0);

        Assert.Equal("await OpenAsync(\"A\"); // step 1 open", One(Step(1, "open", ["A"])));
        Assert.Equal("await OpenAsync(\"A\", \"B\"); // step 1 open", One(Step(1, "open", ["A", "B"])));
        Assert.Equal("await SetAsync(\"Order.Description\", \"v\", \"extra\"); // step 2 set", One(set));
        Assert.Equal("await ActAsync(\"save\"); // step 3 act", One(Step(3, "act", ["save"])));
        Assert.Equal("await ActAsync(\"a\", \"b\"); // step 3 act", One(Step(3, "act", ["a", "b"])));
    }

    // A press replays its key first, then its address when it had one: the arguments as the agent typed them.
    [Fact]
    public void Write_Press_ReplaysTheKeyFirstThenTheAddress()
    {
        string focused = One(Step(2, "press", ["Escape"], "pressed Escape on focused p\"textbox Name\""));
        string addressed = One(Step(2, "press", ["Control+s", "css:#grid"], "pressed Control+s on css:#grid"));
        string bare = One(Step(2, "press", ["Enter", "Order.Lines[0].Qty"]));

        Assert.Equal("await PressAsync(\"Escape\"); // step 2 press", focused);
        Assert.Equal("await PressAsync(\"Control+s\", \"css:#grid\"); // step 2 press", addressed);
        Assert.Equal("await PressAsync(\"Enter\", \"Order.Lines[0].Qty\"); // step 2 press", bare);
        Assert.All(new[] { focused, addressed, bare }, line => Assert.Matches(AllowedLine, "        " + line));
    }

    // The answer of a press is never replayed: the focused element it named is page text.
    [Fact]
    public void Write_PressWithAHostileAnswer_LeavesTheAnswerOutOfTheSource()
    {
        ParkResult result = Write(
        [
            Step(1, "open", ["/"]),
            Step(2, "press", ["Escape"], "pressed Escape on focused p\"textbox a\\\"); System.IO.File.Delete(\\\"x\""),
        ]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(["await OpenAsync(\"/\"); // step 1 open", "await PressAsync(\"Escape\"); // step 2 press"], Trimmed(result.Source!));
        Assert.DoesNotContain("System.IO", result.Source, StringComparison.Ordinal);
    }

    // The key is the agent's text: a quote or a line break reaches the source only escaped inside the literal.
    [Fact]
    public void Write_PressWithAHostileKey_ReachesTheSourceOnlyAsAnEscapedLiteral()
    {
        const string Key = "a\"); System.IO.File.Delete(\"x\n// z";

        ParkResult result = Write([Step(1, "open", ["/"]), Step(2, "press", [Key, "css:#a"])]);

        Assert.True(result.IsWritten, result.Error);
        string[] body = BodyOf(result.Source!, "SalesOrderSave");
        Assert.Equal("await PressAsync(" + CSharpLiteral.Of(Key) + ", \"css:#a\"); // step 2 press", body[1].TrimStart());
        Assert.All(body, line => Assert.Matches(AllowedLine, line));
        Assert.DoesNotContain("\"); System", result.Source, StringComparison.Ordinal);
    }

    // A press takes a key and maybe an address: none or more than two arguments are a journal park cannot read.
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Write_PressWithNoneOrThreeArguments_RefusesTheWholeTest(int count)
    {
        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, "press", [.. Enumerable.Repeat("Escape", count)])]);

        Assert.False(result.IsWritten);
        Assert.Null(result.Source);
        Assert.Equal("step 2 has an answer park cannot read", result.Error);
    }

    // --- the tabs: the steps that switch, open or close a tab replay their words; the notes of the tabs at the end of an
    // answer are the session's and are never asserted ---

    // A tab step replays its words as the agent typed them; its answer is never replayed.
    [Fact]
    public void Write_TabSteps_ReplayTheirWords()
    {
        string newTab = One(Step(2, "tab", ["new", "SO301000"], "new tab t2: opened http://h/SO301000; opened tab t3 http://h/x"));
        string switched = One(Step(3, "tab", ["t2"], "switched to t2 http://h/SO301000"));
        string bare = One(Step(3, "tab", ["2"], "switched to t2 http://h/SO301000"));
        string closed = One(Step(4, "tab", ["close", "t2"], "closed tab t2; current t1"));

        Assert.Equal("await TabAsync(\"new\", \"SO301000\"); // step 2 tab", newTab);
        Assert.Equal("await TabAsync(\"t2\"); // step 3 tab", switched);
        Assert.Equal("await TabAsync(\"2\"); // step 3 tab", bare);
        Assert.Equal("await TabAsync(\"close\", \"t2\"); // step 4 tab", closed);
        Assert.All(new[] { newTab, switched, bare, closed }, line => Assert.Matches(AllowedLine, "        " + line));
    }

    // Words the tab command does not take are a journal park cannot read: the whole test is refused.
    [Theory]
    [InlineData("")]
    [InlineData("t0")]
    [InlineData("new")]
    [InlineData("close|x")]
    [InlineData("t2|t3")]
    public void Write_TabWithWordsTheCommandDoesNotTake_RefusesTheWholeTest(string words)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, "tab", args)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 2 has an answer park cannot read", result.Error);
    }

    // The target of a new tab is the agent's text: it reaches the source only escaped inside the literal.
    [Fact]
    public void Write_TabNewWithAHostileTarget_ReachesTheSourceOnlyAsAnEscapedLiteral()
    {
        const string Target = "/a\"); System.IO.File.Delete(\"x\n// z";

        ParkResult result = Write([Step(1, "open", ["/"]), Step(2, "tab", ["new", Target])]);

        Assert.True(result.IsWritten, result.Error);
        string[] body = BodyOf(result.Source!, "SalesOrderSave");
        Assert.Equal("await TabAsync(\"new\", " + CSharpLiteral.Of(Target) + "); // step 2 tab", body[1].TrimStart());
        Assert.All(body, line => Assert.Matches(AllowedLine, line));
    }

    // --- the frames: a frame step replays its word; the list of the frames is skipped ---

    // A frame step replays its one word as the agent typed it; its answer is never replayed.
    [Fact]
    public void Write_FrameSteps_ReplayTheirWord()
    {
        string id = One(Step(2, "frame", ["#x"], "frame #x http://h/x"));
        string top = One(Step(3, "frame", ["top"], "frame top http://h/"));
        string name = One(Step(4, "frame", ["main"], "frame main http://h/main loading"));

        Assert.Equal("await FrameAsync(\"#x\"); // step 2 frame", id);
        Assert.Equal("await FrameAsync(\"top\"); // step 3 frame", top);
        Assert.Equal("await FrameAsync(\"main\"); // step 4 frame", name);
        Assert.All(new[] { id, top, name }, line => Assert.Matches(AllowedLine, "        " + line));
    }

    // Words the frame command does not take are a journal park cannot read: the whole test is refused.
    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#x|#y")]
    [InlineData("#x\");System.IO.File.Delete(\"x")]
    [InlineData("Main")]
    public void Write_FrameWithWordsTheCommandDoesNotTake_RefusesTheWholeTest(string words)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, "frame", args)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 2 has an answer park cannot read", result.Error);
    }

    // The list of the frames reads nothing a parked test asserts: it is skipped, and the steps around it are replayed in
    // order.
    [Fact]
    public void Write_TheListOfTheFrames_IsSkipped()
    {
        ParkResult result = Write(
        [
            Step(1, "open", ["A"]),
            Step(2, "frames", [], "1 frame: depth=1 id=p\"x\" name=- http://h/x"),
            Step(3, "frame", ["#x"], "frame #x http://h/x"),
            Step(4, "get", ["css:#who"], "p\"doc x\""),
        ]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(
            [
                "await OpenAsync(\"A\"); // step 1 open",
                "await FrameAsync(\"#x\"); // step 3 frame",
                "await ExpectGetAsync(\"p\\u0022doc x\\u0022\", \"css:#who\"); // step 4 get",
            ],
            Trimmed(result.Source!));
        Assert.Equal(1, result.Skipped);
    }

    // The list of the tabs and a net that read every tab are skipped: a parked test reads the net of its current tab.
    [Fact]
    public void Write_TabsAndANetOfEveryTab_AreSkipped()
    {
        ParkResult result = Write(
        [
            Step(1, "open", ["A"]),
            Step(2, "tabs", [], "2 tabs, current t1: t1 http://h/A; t2 http://h/B"),
            Step(3, "net", ["*save*", "status", "--all-tabs"], "1 match: t2 POST /api/save 200 12 B status=p\"Saved\""),
            Step(4, "net", ["--all-tabs", "*save*"], "1 match: t1 POST /api/save 200 12 B"),
        ]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(["await OpenAsync(\"A\"); // step 1 open"], Trimmed(result.Source!));
        Assert.Equal(3, result.Skipped);
    }

    // A get is asserted on its own answer: the notes of the tabs at its end are left out, page text that imitates a
    // note stays whole inside its quote.
    [Theory]
    [InlineData("p\"Open\"; opened tab t2 http://h/x; closed tab t3 (cap)", "p\\u0022Open\\u0022")]
    [InlineData("p\"Open\"; 2 other tabs lost", "p\\u0022Open\\u0022")]
    [InlineData("p\"Open; closed tab t2\"", "p\\u0022Open; closed tab t2\\u0022")]
    public void Write_AGetWithTabNotes_AssertsItsOwnAnswer(string answer, string literal)
    {
        string line = One(Step(2, "get", ["Order.Status"], answer));

        Assert.Equal("await ExpectGetAsync(\"" + literal + "\", \"Order.Status\"); // step 2 get", line);
    }

    // A net whose answer ends with notes is read whole without them.
    [Fact]
    public void Write_ANetWithTabNotes_IsReadWithoutThem()
    {
        string line = One(Step(4, "net", ["*save*", "status"], "1 match: POST /api/save 200 12 B status=p\"Saved\"; opened tab t2 http://h/x loading"));

        Assert.Equal("await ExpectNetAsync(\"*save*\", \"status\", 1, new NetExpect(\"POST\", 200, \"p\\u0022Saved\\u0022\")); // step 4 net", line);
    }

    // --- a ref address: the replay has no session, so the locator of the journal stands for the ref ---

    private const string SaveLocator = "role=button[name=\"Save\" s] >> nth=0";

    private static ParkStep RefStep(int number, string command, string[] args, string? locator, string answer = "ok") =>
        new(number, command, args, args.Length > 0 ? args[0] : null, locator, answer, 0, 0);

    // Fails on the base commit: the address was copied verbatim, so the line held "ref:e1".
    [Fact]
    public void Write_ActSetAndGetByARef_ReplayTheCssAddressOfTheLocator_AndKeepTheOtherArgumentsAndTheAnswer()
    {
        string css = CSharpLiteral.Of("css:" + SaveLocator);

        string act = One(RefStep(1, "act", ["ref:e1"], SaveLocator));
        string set = One(RefStep(2, "set", ["ref:e2", "lab value"], SaveLocator));
        string get = One(RefStep(3, "get", ["ref:e3"], SaveLocator, "p\"Save\""));

        Assert.Equal("await ActAsync(" + css + "); // step 1 act", act);
        Assert.Equal("await SetAsync(" + css + ", \"lab value\"); // step 2 set", set);
        Assert.Equal("await ExpectGetAsync(\"p\\u0022Save\\u0022\", " + css + "); // step 3 get", get);
        Assert.All(new[] { act, set, get }, line => Assert.DoesNotContain("ref:", line, StringComparison.Ordinal));
        Assert.All(new[] { act, set, get }, line => Assert.Matches(AllowedLine, "        " + line));
        Assert.Contains("css:role=button[name=\\u0022Save\\u0022 s] ", act, StringComparison.Ordinal);
    }

    // The address of a press is its second argument: a ref there becomes the css address of the locator of the
    // journal, the key stays as typed; a ref with no locator refuses the whole test.
    [Fact]
    public void Write_PressByARef_ReplaysTheCssAddressOfTheLocatorAsItsSecondArgument()
    {
        ParkStep press = new(2, "press", ["Enter", "ref:e1"], "ref:e1", SaveLocator, "pressed Enter on ref:e1", 0, 0);
        ParkStep lost = new(2, "press", ["Enter", "ref:e1"], "ref:e1", locator: null, "pressed Enter on ref:e1", 0, 0);
        ParkStep keyLikeARef = new(2, "press", ["ref:e1"], address: null, SaveLocator, "pressed ref:e1", 0, 0);

        Assert.Equal("await PressAsync(\"Enter\", " + CSharpLiteral.Of("css:" + SaveLocator) + "); // step 2 press", One(press));
        Assert.Equal("step 2 ref has no locator in the journal", Write([Step(1, "open", ["/"]), lost]).Error);
        Assert.Equal("await PressAsync(\"ref:e1\"); // step 2 press", One(keyLikeARef));
    }

    // Fails on the base commit: the marked tree and shot copied "ref:e4" and "ref:e5".
    [Fact]
    public void Write_AMarkedTreeAndShotByARef_ReplayTheCssAddressOfTheLocator_AndKeepTheBaselineName()
    {
        ParkStep[] steps =
        [
            Step(1, "open", ["/"]),
            RefStep(2, "tree", ["ref:e4", "3"], "css=#hdr", "tree answer"),
            RefStep(3, "shot", ["ref:e5"], SaveLocator, "/x/out/s/a.png 10x10 tokens=1"),
        ];

        ParkResult result = Write(steps, trees: [2], shots: [3]);

        Assert.True(result.IsWritten, result.Error);
        string[] expected =
        [
            "await OpenAsync(\"/\"); // step 1 open",
            "await ExpectTreeAsync(" + CSharpLiteral.Of("css:css=#hdr") + ", \"step2\"); // step 2 tree",
            "await ExpectShotAsync(" + CSharpLiteral.Of("css:" + SaveLocator) + ", \"step3\"); // step 3 shot",
        ];
        Assert.Equal(expected, Trimmed(result.Source!));
        Assert.DoesNotContain("ref:", result.Source, StringComparison.Ordinal);
        Assert.All(BodyOf(result.Source!, "SalesOrderSave"), line => Assert.Matches(AllowedLine, line));
    }

    // Fails on the base commit: the step was written with "ref:eN" and the test was not refused.
    [Theory]
    [InlineData("act", null)]
    [InlineData("act", "")]
    [InlineData("act", " \t\n")]
    [InlineData("set", null)]
    [InlineData("set", "   ")]
    [InlineData("get", null)]
    [InlineData("get", " ")]
    [InlineData("tree", null)]
    [InlineData("shot", "\t")]
    public void Write_ARefStepWithNoLocatorInTheJournal_RefusesTheWholeTest(string command, string? locator)
    {
        string[] args = command is "set" ? ["ref:e2", "v"] : ["ref:e2"];
        ParkStep[] steps = [Step(1, "open", ["/"]), RefStep(2, command, args, locator, "p\"x\"")];

        ParkResult result = command switch
        {
            "tree" => Write(steps, trees: [2]),
            "shot" => Write(steps, shots: [2]),
            _ => Write(steps),
        };

        Assert.False(result.IsWritten);
        Assert.Null(result.Source);
        Assert.Equal("step 2 ref has no locator in the journal", result.Error);
    }

    // Holds on the base commit too (no vacuity claim): an address that is no ref is replayed as typed, the locator
    // of the journal unused, so the layer resolves it again at run time.
    [Theory]
    [InlineData("css:#x")]
    [InlineData("role:button[name=\"Save\"]")]
    [InlineData("Save")]
    [InlineData("REF:e1")]
    [InlineData(" ref:e1")]
    public void Write_ANonRefAddressWithALocator_IsReplayedAsTyped(string address)
    {
        string typed = CSharpLiteral.Of(address);

        Assert.Equal("await ActAsync(" + typed + "); // step 1 act", One(RefStep(1, "act", [address], SaveLocator)));
        Assert.Equal("await SetAsync(" + typed + ", \"v\"); // step 1 set", One(RefStep(1, "set", [address, "v"], SaveLocator)));
        Assert.Equal("await ExpectGetAsync(\"p\\u0022x\\u0022\", " + typed + "); // step 1 get", One(RefStep(1, "get", [address], SaveLocator, "p\"x\"")));
        Assert.DoesNotContain("nth=0", One(RefStep(1, "act", [address], SaveLocator)), StringComparison.Ordinal);
    }

    // An open is never rewritten, even when its target starts with ref: and the journal holds a locator.
    [Fact]
    public void Write_AnOpenOfARefTarget_IsReplayedAsTyped() =>
        Assert.Equal("await OpenAsync(\"ref:e1\"); // step 1 open", One(RefStep(1, "open", ["ref:e1"], SaveLocator)));

    // Fails on the base commit (the line held ref:e1 and not the locator). The locator is page text: quotes,
    // backslashes and a newline reach the source only escaped inside the literal.
    [Fact]
    public void Write_AHostileLocatorOfARef_ReachesTheSourceOnlyAsAnEscapedLiteral()
    {
        const string Hostile = "a\"); System.IO.File.Delete(\"x\\y\n// z";

        ParkResult result = Write([Step(1, "open", ["/"]), RefStep(2, "act", ["ref:e1"], Hostile), RefStep(3, "get", ["ref:e1"], Hostile, "p\"x\"")]);

        Assert.True(result.IsWritten, result.Error);
        string source = result.Source!;
        string[] body = BodyOf(source, "SalesOrderSave");
        string css = CSharpLiteral.Of("css:" + Hostile);
        Assert.Equal("await ActAsync(" + css + "); // step 2 act", body[1].TrimStart());
        Assert.Equal("await ExpectGetAsync(\"p\\u0022x\\u0022\", " + css + "); // step 3 get", body[2].TrimStart());
        Assert.All(body, line => Assert.Matches(AllowedLine, line));
        Assert.Equal(Expected("SalesOrderSave", "\"SO301000\"", "\"lab\"", "1.2.3", [.. body.Select(line => line.TrimStart())]), source);
        Assert.True(source.All(unit => unit is '\n' or (>= ' ' and <= '~')), "the source is plain ASCII");
        Assert.DoesNotContain("ref:", source, StringComparison.Ordinal);
        Assert.DoesNotContain("\"); System", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("open", 0)]
    [InlineData("set", 0)]
    [InlineData("set", 1)]
    [InlineData("act", 0)]
    [InlineData("get", 0)]
    [InlineData("net", 0)]
    public void Write_AStepWithTooFewArguments_RefusesTheWholeTestAndWritesNothing(string command, int count)
    {
        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, command, [.. Enumerable.Repeat("a", count)], "1 match")]);

        Assert.False(result.IsWritten);
        Assert.Null(result.Source);
        Assert.Equal("step 2 has an answer park cannot read", result.Error);
    }

    [Fact]
    public void Write_Get_TheWholeAnswerLineIsOneLiteral_NothingIsUnquotedAndThereIsNoCutFlag()
    {
        Assert.Equal("await ExpectGetAsync(\"p\\u00223 rows\\u0022\", \"Details\"); // step 1 get", One(Step(1, "get", ["Details"], "p\"3 rows\"")));
        Assert.Equal("await ExpectGetAsync(\"3 rows\", \"D\"); // step 1 get", One(Step(1, "get", ["D"], "3 rows")));
        Assert.Equal("await ExpectGetAsync(\"no such element\", \"D\", \"E\"); // step 1 get", One(Step(1, "get", ["D", "E"], "no such element")));
        Assert.Equal("await ExpectGetAsync(\"p\\u0022abc\", \"D\"); // step 1 get", One(Step(1, "get", ["D"], "p\"abc")));
        Assert.Equal("await ExpectGetAsync(\"p\\u0022a\\u0022 tail\", \"D\"); // step 1 get", One(Step(1, "get", ["D"], "p\"a\" tail")));
        Assert.Equal("await ExpectGetAsync(\"p\\u0022\\u0022\", \"D\"); // step 1 get", One(Step(1, "get", ["D"], "p\"\"")));
        string quoted = PageText.Quote("say \"hi\"");
        Assert.Equal("await ExpectGetAsync(" + CSharpLiteral.Of(quoted) + ", \"D\"); // step 1 get", One(Step(1, "get", ["D"], quoted)));
    }

    // Old code (571393e): GetCall unquoted the answer with PageTextValue and added a cut flag; a value that ends in
    // "...(+3)" came out as a kept prefix with cut=true, so the literal was not the answer line. Fails there.
    [Fact]
    public void Write_Get_AValueEndingInPlusThreeAndAReallyCutValue_BothKeepTheirExactAnswerLine()
    {
        string endsLikeACut = PageText.Quote("abc…(+3)");
        string reallyCut = PageText.Quote(new string('a', 100));

        Assert.Equal("await ExpectGetAsync(" + CSharpLiteral.Of(endsLikeACut) + ", \"D\"); // step 1 get", One(Step(1, "get", ["D"], endsLikeACut)));
        Assert.Equal("await ExpectGetAsync(" + CSharpLiteral.Of(reallyCut) + ", \"D\"); // step 1 get", One(Step(1, "get", ["D"], reallyCut)));
        Assert.NotEqual(PageText.Quote("abc…(+3)"), PageText.Quote("abc"), StringComparer.Ordinal);
        Assert.DoesNotContain("true", One(Step(1, "get", ["D"], reallyCut)), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_Net_WithAndWithoutAPath()
    {
        Assert.Equal(
            "await ExpectNetAsync(\"*save*\", \"status\", 1, new NetExpect(\"POST\", 200, \"p\\u0022Saved\\u0022\")); // step 1 net",
            One(Step(1, "net", ["*save*", "status"], "1 match: POST /api/save 200 1,234 B status=p\"Saved\"")));
        Assert.Equal(
            "await ExpectNetAsync(\"*save*\", null, 1, new NetExpect(\"POST\", 200)); // step 1 net",
            One(Step(1, "net", ["*save*"], "1 match: POST /api/save 200 1,234 B")));
    }

    [Fact]
    public void Write_Net_SeveralMatchesZeroMatchesAndASpilledAnswer()
    {
        Assert.Equal(
            "await ExpectNetAsync(\"*\", null, 2, new NetExpect(\"GET\", 200), new NetExpect(\"POST\", 201)); // step 1 net",
            One(Step(1, "net", ["*"], "2 matches: GET /a 200 10 B; POST /b 201 5 B")));
        Assert.Equal(
            "await ExpectNetAsync(\"*x*\", null, 0); // step 1 net",
            One(Step(1, "net", ["*x*"], "0 matches")));
        Assert.Equal(
            "await ExpectNetAsync(\"*\", null, 3, new NetExpect(\"GET\", 200), new NetExpect(\"GET\", 201)); // step 1 net",
            One(Step(1, "net", ["*"], "3 matches: GET /a 200 1 B; GET /b 201 2 B; +1 more: /s/spill-1.txt, uicheck more 1 --from 2")));
    }

    [Fact]
    public void Write_Net_AScalarValueAndAQuotedPath_AndAQuotedOrUnknownMethodIsRefused()
    {
        Assert.Equal(
            "await ExpectNetAsync(\"*\", \"n\", 1, new NetExpect(\"GET\", 200, \"42\")); // step 1 net",
            One(Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=42")));
        Assert.Equal(
            "await ExpectNetAsync(\"*\", \"n\", 1, new NetExpect(\"GET\", 200, \"missing\")); // step 1 net",
            One(Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=missing")));
        Assert.Equal(
            "await ExpectNetAsync(\"*\", null, 1, new NetExpect(\"GET\", 200)); // step 1 net",
            One(Step(1, "net", ["*"], "1 match: GET p\"/a b\" 200 1 B")));
        Assert.Equal("step 1 has an answer park cannot read", Write([Step(1, "net", ["*"], "1 match: p\"PURGE\" /a 204 0 B")]).Error);
        Assert.Equal("step 1 has an answer park cannot read", Write([Step(1, "net", ["*"], "1 match: PURGE /a 204 0 B")]).Error);
        Assert.Equal("step 1 has an answer park cannot read", Write([Step(1, "net", ["*"], "1 match: p\"GET\" /a 200 0 B")]).Error);
    }

    // Old code (571393e): NetAnswerReader unquoted the value with PageTextValue, so p"true" and true (and p"200"
    // and 200, p"missing" and missing) gave the same NetExpect text. Fails there: the lines were equal.
    [Fact]
    public void Write_Net_AStringANumberABooleanAndAMissingPath_GiveDistinctArguments()
    {
        string[] values = ["p\"true\"", "true", "p\"200\"", "200", "p\"missing\"", "missing", "p\"null\"", "null"];
        string[] lines =
        [
            .. values.Select(value => One(Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=" + value))),
        ];

        Assert.Equal(values.Length, lines.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("new NetExpect(\"GET\", 200, \"p\\u0022true\\u0022\")", lines[0], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"true\")", lines[1], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"p\\u0022200\\u0022\")", lines[2], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"200\")", lines[3], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"p\\u0022missing\\u0022\")", lines[4], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"missing\")", lines[5], StringComparison.Ordinal);
        Assert.Contains("new NetExpect(\"GET\", 200, \"null\")", lines[7], StringComparison.Ordinal);
        string noPath = One(Step(1, "net", ["*"], "1 match: GET /a 200 1 B"));
        Assert.DoesNotContain(lines, line => line.Contains("new NetExpect(\"GET\", 200)", StringComparison.Ordinal));
        Assert.Contains("new NetExpect(\"GET\", 200))", noPath, StringComparison.Ordinal);
    }

    // A value the answer cut shows its start only: like a pending request it is no answer to assert, so a step whose
    // answer cut the value of any listed match is refused, a quote (…(+N) before its closing quote) or a number (… at
    // its end). A value that was not cut is still parked.
    [Theory]
    [InlineData("1 match: GET /a 200 1 B n=p\"a…(+3)\"")]
    [InlineData("1 match: GET /a 200 1 B n=abc…")]
    [InlineData("2 matches: GET /a 200 1 B n=p\"x\"; GET /b 200 1 B n=p\"a…(+3)\"")]
    [InlineData("2 matches: GET /a 200 1 B n=12; GET /b 200 1 B n=1234…")]
    [InlineData("2 matches: GET /a 200 1 B n=p\"a…(+3)\"; GET /b 200 1 B n=12")]
    public void Write_Net_AnAnswerThatCutAValue_RefusesTheStep(string answer)
    {
        ParkResult result = Write([Step(1, "net", ["*", "n"], answer)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 1 has an answer park cannot read", result.Error);
    }

    [Fact]
    public void Write_Net_AQuoteThePageTextCut_RefusesTheStep()
    {
        string cut = PageText.Quote(new string('a', 100));

        ParkResult result = Write([Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=" + cut)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 1 has an answer park cannot read", result.Error);
    }

    [Fact]
    public void Write_Net_ValuesThatWereNotCut_AreStillParked()
    {
        string quote = PageText.Quote(new string('a', 80));

        Assert.Equal(
            "await ExpectNetAsync(\"*\", \"n\", 1, new NetExpect(\"GET\", 200, " + CSharpLiteral.Of(quote) + ")); // step 1 net",
            One(Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=" + quote)));
        Assert.Contains(
            "new NetExpect(\"GET\", 200, \"p\\u0022a\\u2026\\u0022\")",
            One(Step(1, "net", ["*", "n"], "1 match: GET /a 200 1 B n=p\"a…\"")),
            StringComparison.Ordinal);
        Assert.Equal(
            "await ExpectNetAsync(\"*\", \"n\", 2, new NetExpect(\"GET\", 200, \"12\"), new NetExpect(\"GET\", 200, \"p\\u0022x\\u0022\")); // step 1 net",
            One(Step(1, "net", ["*", "n"], "2 matches: GET /a 200 1 B n=12; GET /b 200 1 B n=p\"x\"")));
    }

    [Theory]
    [InlineData("1 match: POST /a pending", null)]
    [InlineData("2 matches: GET /a 200 1 B", null)]
    [InlineData("1 match: GET /a 200 1 B junk", null)]
    [InlineData("1 match: GET /a 200 1 B; GET /b 200 1 B", null)]
    [InlineData("1 match: TRACE /a 200 1 B", null)]
    [InlineData("3 matches: GET /a 200 1 B; +5 more: /s", null)]
    [InlineData("1 match GET /a 200 1 B", null)]
    [InlineData("many matches", null)]
    [InlineData("", null)]
    [InlineData("0 matches junk", null)]
    [InlineData("1 match: GET /a 200 1 B", "n")]
    [InlineData("1 match: GET /a 200 1 B m=1", "n")]
    public void Write_Net_AnAnswerThatCannotBeReadWhole_RefusesTheStep(string answer, string? path)
    {
        string[] args = path is null ? ["*"] : ["*", path];

        ParkResult result = Write([Step(1, "net", args, answer)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 1 has an answer park cannot read", result.Error);
    }

    // A request that failed stays in the net with "failed" in the place of the status: a step that lists one has no
    // status to assert, and park refuses it as unreadable.
    [Theory]
    [InlineData("1 match: GET /a failed", null)]
    [InlineData("1 match: GET /a failed n=not-json", "n")]
    [InlineData("2 matches: GET /a 200 1 B; GET /b failed", null)]
    [InlineData("2 matches: GET /b failed; GET /a 200 1 B n=1", "n")]
    public void Write_Net_AnAnswerThatListsAFailedRequest_RefusesTheStep(string answer, string? path)
    {
        string[] args = path is null ? ["*"] : ["*", path];

        ParkResult result = Write([Step(1, "net", args, answer)]);

        Assert.False(result.IsWritten);
        Assert.Equal("step 1 has an answer park cannot read", result.Error);
    }

    [Fact]
    public void Write_Net_AStatusWithoutASize_IsStillAMatch()
    {
        string line = One(Step(1, "net", ["*"], "1 match: POST /a 200 pending"));

        Assert.Equal("await ExpectNetAsync(\"*\", null, 1, new NetExpect(\"POST\", 200)); // step 1 net", line);
    }

    [Theory]
    [InlineData(FreshCache, true)]
    [InlineData("build=unknown page=unknown stale=no", true)]
    [InlineData("build=p\"1\" page=p\"1\" stale=no", true)]
    [InlineData("build=p\"1\" page=p\"2\" stale=yes from_cache=no transfer=0 delivery=0", false)]
    [InlineData("build=unknown page=p\"2\" stale=unknown", false)]
    [InlineData("build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown", false)]
    [InlineData("stale=no", false)]
    [InlineData("build=p\"1\" page=p\"1\" stale=nope", false)]
    [InlineData("no build settings for site lab", false)]
    [InlineData("", false)]
    public void Write_Cache_OnlyAFreshVerdictBecomesAnAssert(string answer, bool replayed)
    {
        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, "cache", [], answer)]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(replayed ? 2 : 1, result.Replayed);
        Assert.Equal(replayed ? 1 : 0, result.Asserts);
        Assert.Equal(replayed ? 0 : 1, result.Skipped);
        Assert.Equal(replayed, result.Source!.Contains("await ExpectFreshAsync(); // step 2 cache\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Write_CacheWithArguments_IsSkippedEvenWhenFresh()
    {
        ParkResult result = Write([Step(1, "open", ["A"]), Step(2, "cache", ["clear"], FreshCache)]);

        Assert.Equal(1, result.Replayed);
        Assert.Equal(1, result.Skipped);
        Assert.DoesNotContain("ExpectFresh", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_TreeAndShot_OnlyWhenMarked()
    {
        ParkStep tree = Step(2, "tree", ["Details", "3"], "tree answer");
        ParkStep shot = Step(3, "shot", ["Order.OrderNbr"], "/x/out/s/a.png 10x10 tokens=1");
        ParkStep open = Step(1, "open", ["A"]);

        ParkResult none = Write([open, tree, shot]);
        ParkResult marked = Write([open, tree, shot], trees: [2], shots: [3]);

        Assert.Equal(1, none.Replayed);
        Assert.Equal(2, none.Skipped);
        Assert.Equal(0, none.Asserts);
        Assert.DoesNotContain("Expect", none.Source, StringComparison.Ordinal);
        Assert.Equal(3, marked.Replayed);
        Assert.Equal(2, marked.Asserts);
        string[] expected =
        [
            "await OpenAsync(\"A\"); // step 1 open",
            "await ExpectTreeAsync(\"Details\", \"step2\"); // step 2 tree",
            "await ExpectShotAsync(\"Order.OrderNbr\", \"step3\"); // step 3 shot",
        ];
        Assert.Equal(expected, Trimmed(marked.Source!));
    }

    [Theory]
    [InlineData("tree", "tree", 2)]
    [InlineData("shot", "tree", 2)]
    [InlineData("tree", "shot", 2)]
    [InlineData("open", "tree", 1)]
    [InlineData("tree", "tree", 9)]
    [InlineData("tree", "shot", 9)]
    public void Write_AMarkOnAStepThatIsNotOfThatCommandOrNotInTheRange_IsRefused(string command, string markedAs, int number)
    {
        ParkStep[] steps = [Step(1, "open", ["A"]), Step(2, command, ["x"])];
        int[] marks = [number];

        ParkResult result = markedAs is "tree" ? Write(steps, trees: marks) : Write(steps, shots: marks);

        if (command == markedAs && number is 2)
        {
            Assert.True(result.IsWritten, result.Error);
            return;
        }

        Assert.False(result.IsWritten);
        Assert.Equal(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"step {number} is not a {markedAs}"), result.Error);
    }

    [Fact]
    public void Write_FindMapErrorsMarkCacheClearAndUnknownNames_AreSkippedAndCounted()
    {
        ParkStep[] steps =
        [
            Step(1, "open", ["A"]),
            Step(2, "find", ["x"]),
            Step(3, "map", []),
            Step(4, "errors", []),
            Step(5, "mark", ["m"]),
            Step(6, "cache", ["clear"], "cleared"),
            Step(7, "tree", ["R"]),
            Step(8, "shot", ["R"]),
            Step(9, "frobnicate", ["x"]),
            Step(10, "OPEN", ["x"]),
            Step(11, "open ", ["x"]),
            Step(12, string.Empty, []),
        ];

        ParkResult result = Write(steps);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(1, result.Replayed);
        Assert.Equal(11, result.Skipped);
        Assert.Equal(0, result.Asserts);
        string[] expected = ["await OpenAsync(\"A\"); // step 1 open"];
        Assert.Equal(expected, Trimmed(result.Source!));
    }

    // A mark that a net step of the steps follows is the reset of the net of the test; a mark that none follows is
    // skipped. The arguments of the mark never reach the call.
    [Fact]
    public void Write_AMarkThatANetStepFollows_IsMarkAsync_AndOtherMarksAreSkipped()
    {
        ParkStep[] steps =
        [
            Step(1, "mark", ["early"]),
            Step(2, "open", ["/"]),
            Step(3, "mark", ["m\"); X(\""]),
            Step(4, "act", ["save"]),
            Step(5, "mark", []),
            Step(6, "net", ["*save*"], "1 match: POST /api/save 200 10 B"),
            Step(7, "mark", []),
            Step(8, "get", ["D"], "p\"x\""),
        ];

        ParkResult result = Write(steps);

        Assert.True(result.IsWritten, result.Error);
        string[] expected =
        [
            "await MarkAsync(); // step 1 mark",
            "await OpenAsync(\"/\"); // step 2 open",
            "await MarkAsync(); // step 3 mark",
            "await ActAsync(\"save\"); // step 4 act",
            "await MarkAsync(); // step 5 mark",
            "await ExpectNetAsync(\"*save*\", null, 1, new NetExpect(\"POST\", 200)); // step 6 net",
            "await ExpectGetAsync(\"p\\u0022x\\u0022\", \"D\"); // step 8 get",
        ];
        Assert.Equal(expected, Trimmed(result.Source!));
        Assert.Equal(7, result.Replayed);
        Assert.Equal(2, result.Asserts);
        Assert.Equal(1, result.Skipped);
        Assert.All(BodyOf(result.Source!, "SalesOrderSave"), line => Assert.Matches(AllowedLine, line));
    }

    [Fact]
    public void Write_AMarkWithNoNetAfterIt_IsSkippedEvenWithANetBeforeIt()
    {
        ParkResult result = Write([Step(1, "open", ["/"]), Step(2, "net", ["*"], "0 matches"), Step(3, "mark", [])]);

        Assert.True(result.IsWritten, result.Error);
        Assert.DoesNotContain("MarkAsync", result.Source, StringComparison.Ordinal);
        Assert.Equal(1, result.Skipped);
    }

    // A cache step whose args are exactly ["clear"] is the reset of the net, as a mark: written as MarkAsync with the
    // comment cache when a net follows, skipped when none does. No argument text reaches the source.
    [Fact]
    public void Write_ACacheClearThatANetStepFollows_IsMarkAsyncNamedCache_AndOneWithNoNetIsSkipped()
    {
        ParkStep[] steps =
        [
            Step(1, "open", ["/"]),
            Step(2, "cache", ["clear"], "cleared"),
            Step(3, "act", ["save"]),
            Step(4, "net", ["*save*"], "1 match: POST /api/save 200 10 B"),
            Step(5, "cache", ["clear"], "cleared"),
        ];

        ParkResult result = Write(steps);

        Assert.True(result.IsWritten, result.Error);
        string[] expected =
        [
            "await OpenAsync(\"/\"); // step 1 open",
            "await MarkAsync(); // step 2 cache",
            "await ActAsync(\"save\"); // step 3 act",
            "await ExpectNetAsync(\"*save*\", null, 1, new NetExpect(\"POST\", 200)); // step 4 net",
        ];
        Assert.Equal(expected, Trimmed(result.Source!));
        Assert.Equal(4, result.Replayed);
        Assert.Equal(1, result.Asserts);
        Assert.Equal(1, result.Skipped);
        Assert.DoesNotContain("clear", result.Source, StringComparison.OrdinalIgnoreCase);
        Assert.All(BodyOf(result.Source!, "SalesOrderSave"), line => Assert.Matches(AllowedLine, line));
    }

    // A cache step with other or more arguments is no reset: skipped as before, and a hostile second argument is not in
    // the source.
    [Theory]
    [InlineData("clear", "\"); System.IO.File.Delete(\"x\n// y")]
    [InlineData("clear", "clear")]
    [InlineData("Clear", null)]
    [InlineData("clear\n", null)]
    [InlineData(" clear", null)]
    public void Write_ACacheStepThatIsNotExactlyClear_IsSkippedEvenWithANetAfterIt(string first, string? second)
    {
        string[] args = second is null ? [first] : [first, second];
        ParkResult result = Write(
        [
            Step(1, "open", ["/"]),
            Step(2, "cache", args, "cleared"),
            Step(3, "net", ["*save*"], "0 matches"),
        ]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(1, result.Skipped);
        Assert.DoesNotContain("MarkAsync", result.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("Delete", result.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("// step 2", result.Source, StringComparison.Ordinal);
    }

    // The range rule runs in the writer. The constructor with the whole journal applies all of it; the old constructor
    // takes the steps as the journal, so only the in-range part applies (nothing before the range: never refused for an
    // open before it).
    [Fact]
    public void Write_TheRangeRule_WithTheWholeJournalRefuses_AndWithTheOldConstructorDoesNot()
    {
        ParkStep[] journal =
        [
            Step(1, "open", ["/"]),
            Step(2, "act", ["first"]),
            Step(3, "act", ["save"]),
            Step(4, "net", ["*save*"], "1 match: POST /api/save 200 10 B"),
        ];
        ParkStep[] range = journal[2..];

        ParkResult whole = ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [], [], "c", "1", journal));
        ParkResult old = ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [], [], "c", "1"));
        ParkResult nullJournal = ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [], [], "c", "1", journal: null));

        Assert.False(whole.IsWritten);
        Assert.Equal("step 4 net needs the steps since the last mark", whole.Error);
        Assert.True(old.IsWritten, old.Error);
        Assert.True(nullJournal.IsWritten, nullJournal.Error);
        Assert.Equal(range, new ParkRequest("lab", "N", range, [], [], "c", "1").Journal);
        Assert.Equal(journal, new ParkRequest("lab", "N", range, [], [], "c", "1", journal).Journal);
    }

    // A reset in the journal between the open and the range, or in the range before the net, lifts the refusal;
    // a reset after the first net or before the open does not.
    // The journal is the commands in order, numbered from 1; R is the reset, the range is from step 3 to the end.
    [Theory]
    [InlineData("mark", "open R act net", true)]
    [InlineData("cache", "open R act net", true)]
    [InlineData("mark", "open act R net", true)]
    [InlineData("cache", "open act R net", true)]
    [InlineData("mark", "R open act net", false)]
    [InlineData("cache", "R open act net", false)]
    [InlineData("mark", "open act act net R net", false)]
    [InlineData("cache", "open act act net R net", false)]
    public void Write_TheRangeRule_AResetLiftsItOnlyBetweenTheOpenAndTheFirstNet(string reset, string shape, bool written)
    {
        string[] commands = shape.Split(' ');
        ParkStep[] journal =
        [
            .. commands.Select((command, index) => command switch
            {
                "R" => Step(index + 1, reset, reset is "cache" ? ["clear"] : [], "ok"),
                "net" => Step(index + 1, "net", ["*save*"], "0 matches"),
                _ => Step(index + 1, command, ["/"]),
            }),
        ];
        ParkStep[] range = journal[2..];

        ParkResult result = ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [], [], "c", "1", journal));

        Assert.Equal(written, result.IsWritten);
        Assert.Equal(written ? null : "step 4 net needs the steps since the last mark", result.Error);
    }

    // The order of the refusals: the name and the site first, then the range rule, then a failed step and a marked
    // step of the wrong command.
    [Fact]
    public void Write_TheRangeRule_ComesAfterTheNameAndTheSiteAndBeforeAFailedStep()
    {
        ParkStep[] journal =
        [
            Step(1, "open", ["/"]),
            Step(2, "act", ["save"], code: 3),
            Step(3, "net", ["*save*"], "1 match: POST /api/save 200 10 B"),
        ];
        ParkStep[] range = journal[1..];

        Assert.Equal(
            ParkName.BadName,
            ParkedTestWriter.Write(new ParkRequest("lab", "bad", range, [], [], "c", "1", journal)).Error);
        Assert.Equal(
            "bad site name",
            ParkedTestWriter.Write(new ParkRequest("a/b", "SalesOrderSave", range, [], [], "c", "1", journal)).Error);
        Assert.Equal(
            "step 3 net needs the steps since the last mark",
            ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [2], [9], "c", "1", journal)).Error);
        Assert.Equal(
            "step 2 failed in the journal: exit 3",
            ParkedTestWriter.Write(new ParkRequest("lab", "SalesOrderSave", range, [], [], "c", "1")).Error);
    }

    [Fact]
    public void Write_NoReplayableStep_IsNothingToPark()
    {
        ParkResult result = Write([Step(1, "find", ["x"]), Step(2, "mark", [])]);

        Assert.False(result.IsWritten);
        Assert.Equal("nothing to park", result.Error);
        Assert.Equal(ParkedTestWriter.NothingToPark, result.Error);
        Assert.Equal("nothing to park", Write([]).Error);
    }

    [Fact]
    public void Write_AStepThatFailedInTheJournal_RefusesTheTestEvenWhenTheCommandIsSkipped()
    {
        Assert.Equal("step 2 failed in the journal: exit 3", Write([Step(1, "open", ["A"]), Step(2, "act", ["x"], code: 3)]).Error);
        Assert.Equal("step 2 failed in the journal: exit 1", Write([Step(1, "open", ["A"]), Step(2, "find", ["x"], code: 1)]).Error);
        Assert.Equal("step 2 failed in the journal: exit -1", Write([Step(1, "open", ["A"]), Step(2, "cache", [], FreshCache, code: -1)]).Error);
    }

    [Fact]
    public void Write_ATextOverTheLimitOfALiteral_RefusesTheStepAsTooLong()
    {
        string big = new('a', CSharpLiteral.MaxUnits + 1);

        Assert.Equal("step 2 too long", Write([Step(1, "open", ["A"]), Step(2, "act", [big])]).Error);
        Assert.Equal("step 1 too long", Write([Step(1, "get", ["D"], big)]).Error);
        Assert.Equal("step 1 too long", Write([Step(1, "net", [big], "0 matches")]).Error);
        Assert.True(Write([Step(1, "act", [new string('a', CSharpLiteral.MaxUnits)])]).IsWritten);
    }

    [Fact]
    public void Write_ALongQuoteOfPageTextInAGetAnswer_NeverMakesATooLongLiteral()
    {
        ParkResult result = Write([Step(1, "get", ["D"], PageText.Quote(new string('"', 5000)))]);

        Assert.True(result.IsWritten, result.Error);
        Assert.Matches(AllowedLine, BodyOf(result.Source!, "SalesOrderSave")[0]);
    }

    // --- the names, the header ---

    [Theory]
    [InlineData("SalesOrderSave")]
    [InlineData("A")]
    [InlineData("A1")]
    [InlineData("Con2")]
    [InlineData("Class")]
    public void IsValid_PascalCaseLettersAndDigits_IsAName(string name)
    {
        Assert.True(ParkName.IsValid(name));
        Assert.True(Write([Step(1, "open", ["A"])], name: name).IsWritten);
    }

    [Fact]
    public void IsValid_64CharactersIsTheLongestName()
    {
        Assert.True(ParkName.IsValid("A" + new string('b', 63)));
        Assert.False(ParkName.IsValid("A" + new string('b', 64)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("salesOrder")]
    [InlineData("class")]
    [InlineData("1Abc")]
    [InlineData("_A")]
    [InlineData("Sales_Order")]
    [InlineData("Sales.Order")]
    [InlineData("Sales/Order")]
    [InlineData("Sales\\Order")]
    [InlineData("..")]
    [InlineData("A..")]
    [InlineData("Sales Order")]
    [InlineData("Sales-Order")]
    [InlineData("A\n")]
    [InlineData("A\0")]
    [InlineData("École")]
    [InlineData("Café")]
    [InlineData("A١")]
    [InlineData("Con")]
    [InlineData("CON")]
    [InlineData("Prn")]
    [InlineData("AUX")]
    [InlineData("Nul")]
    [InlineData("Com1")]
    [InlineData("COM9")]
    [InlineData("LPT1")]
    [InlineData("Lpt9")]
    public void IsValid_AnythingElse_IsNotAName(string name)
    {
        Assert.False(ParkName.IsValid(name));
        Assert.Equal(ParkName.BadName, Write([Step(1, "open", ["A"])], name: name).Error);
    }

    // Old code (571393e) refused none of these: the names of the template and the helpers compiled into a file that
    // does not compile. Each fails there (IsValid was true).
    [Theory]
    [InlineData("Site")]
    [InlineData("Task")]
    [InlineData("ParkedTest")]
    [InlineData("Parked")]
    [InlineData("NetExpect")]
    [InlineData("Open")]
    [InlineData("Set")]
    [InlineData("Act")]
    [InlineData("ExpectGet")]
    [InlineData("ExpectNet")]
    [InlineData("ExpectFresh")]
    [InlineData("ExpectTree")]
    [InlineData("ExpectShot")]
    [InlineData("SaveAndOpen")]
    [InlineData("BulkAct")]
    public void IsValid_ANameOfTheTemplateOrEndingInAHelper_IsNotAName(string name)
    {
        Assert.False(ParkName.IsValid(name));
        Assert.Equal(ParkName.BadName, Write([Step(1, "open", ["A"])], name: name).Error);
    }

    // Near misses the code accepts (pinned): the template names only match whole, the helper names only as a
    // case-sensitive suffix.
    [Theory]
    [InlineData("SalesOrderSave")]
    [InlineData("Opening")]
    [InlineData("Opener")]
    [InlineData("Sites")]
    [InlineData("Site2")]
    [InlineData("Tasks")]
    [InlineData("ParkedTests")]
    [InlineData("NetExpects")]
    [InlineData("Reset")]
    [InlineData("Offset")]
    [InlineData("Compact")]
    [InlineData("ExpectGets")]
    [InlineData("OpenOrder")]
    [InlineData("site")]
    public void IsValid_NearMissesOfThoseNames_AreStillNames(string name)
        => Assert.Equal(char.IsAsciiLetterUpper(name[0]), ParkName.IsValid(name));

    [Fact]
    public void Write_TheSecondLineOfTheHeader_IsTheFixedWarningAboutSecrets()
    {
        ParkResult result = Write([Step(1, "set", ["Secret.Field", "hunter2\n// evil"])]);

        string[] lines = result.Source!.Split('\n');
        Assert.Equal("// Parked by uicheck 1.2.3. Review, then move to parked/ to accept.", lines[0]);
        Assert.Equal("// Values typed with set are replayed as recorded: check that none is a secret.", lines[1]);
        Assert.Equal("using NUnit.Framework;", lines[2]);
        Assert.DoesNotContain("hunter2", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void IsValid_Null_IsNotAName() => Assert.False(ParkName.IsValid(null));

    [Fact]
    public void Write_ABadSite_IsRefused()
    {
        Assert.Equal("bad site name", Write([Step(1, "open", ["A"])], site: "a/b").Error);
        Assert.Equal("bad site name", Write([Step(1, "open", ["A"])], site: "\"); X(\"").Error);
        Assert.Equal("bad site name", Write([Step(1, "open", ["A"])], site: string.Empty).Error);
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("0.1.0-beta.1+abc", "0.1.0-beta.1+abc")]
    [InlineData("", "unknown")]
    [InlineData("1 2", "unknown")]
    [InlineData("1.2.3\nusing Evil;", "unknown")]
    [InlineData("1.2.3 */", "unknown")]
    [InlineData("vé", "unknown")]
    public void Write_TheVersionInTheHeader_IsPlainOrUnknown(string version, string shown)
    {
        ParkResult result = Write([Step(1, "open", ["A"])], version: version);

        Assert.StartsWith("// Parked by uicheck " + shown + ". Review, then move to parked/ to accept.\n", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_AVersionOf65Characters_IsUnknownAndOf64IsShown()
    {
        Assert.StartsWith("// Parked by uicheck unknown.", Write([Step(1, "open", ["A"])], version: new string('1', 65)).Source, StringComparison.Ordinal);
        Assert.StartsWith("// Parked by uicheck " + new string('1', 64) + ".", Write([Step(1, "open", ["A"])], version: new string('1', 64)).Source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SO301000", "SO301000")]
    [InlineData("lab", "lab")]
    [InlineData("a_b.c-d", "a_b.c-d")]
    [InlineData("bad cat", "lab")]
    [InlineData("a\"b", "lab")]
    [InlineData("", "lab")]
    public void Write_TheCategoryIsKeptOnlyWhenItIsPlain_ElseTheSiteName(string category, string shown)
    {
        ParkResult result = Write([Step(1, "open", ["A"])], category: category);

        Assert.Contains("[Category(\"" + shown + "\")]\n", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_ASiteNameThatIsNotACategory_StillGoesThroughALiteral()
    {
        ParkResult result = Write([Step(1, "open", ["A"])], site: "lab", category: new string('a', 65));

        Assert.Contains("[Category(\"lab\")]", result.Source, StringComparison.Ordinal);
        Assert.Contains("protected override string Site => \"lab\";", result.Source, StringComparison.Ordinal);
    }

    // --- Category ---

    [Fact]
    public void Category_TheLayerAnswersForTheFirstOpenTarget_ElseTheSiteName()
    {
        RecordingLayer layer = new("SO301000");
        ParkStep[] steps = [Step(1, "set", ["x", "y"]), Step(2, "open", ["SO301000", "z"]), Step(3, "open", ["IN202500"])];

        Assert.Equal("SO301000", ParkName.Category(layer, steps, "lab"));
        Assert.Equal(["SO301000"], layer.Asked);
        Assert.Equal("lab", ParkName.Category(layer: null, steps, "lab"));
        Assert.Equal("lab", ParkName.Category(layer, [Step(1, "set", ["x", "y"])], "lab"));
        Assert.Equal("lab", ParkName.Category(layer, [Step(1, "open", [])], "lab"));
        Assert.Equal("lab", ParkName.Category(new RecordingLayer(answer: null), steps, "lab"));
        Assert.Equal("lab", ParkName.Category(new RecordingLayer("bad category"), steps, "lab"));
        Assert.Equal("lab", ParkName.Category(new RecordingLayer("a\"); X(\""), steps, "lab"));
        Assert.Equal("lab", ParkName.Category(new RecordingLayer(new string('a', 65)), steps, "lab"));
        Assert.Equal(new string('a', 64), ParkName.Category(new RecordingLayer(new string('a', 64)), steps, "lab"));
        Assert.Equal("lab", ParkName.Category(new RecordingLayer(string.Empty), steps, "lab"));
    }

    // --- the hostile journal ---

    [Fact]
    public void Write_AHostileJournal_ProducesOnlyAllowedLinesWithThePageOnlyInsideLiterals()
    {
        List<string> failures = [];
        foreach (string hostile in CSharpLiteralTests.Hostile)
        {
            string label = string.Concat(hostile.Select(unit => ((int)unit).ToString("x4", System.Globalization.CultureInfo.InvariantCulture) + " "));
            ParkStep[] steps =
            [
                new(1, "open", [hostile], hostile, hostile, hostile, 0, 0),
                new(2, "set", [hostile, hostile], hostile, hostile, hostile, 0, 0),
                new(3, "act", [hostile], hostile, hostile, hostile, 0, 0),
                new(4, "get", [hostile, hostile], hostile, hostile, hostile, 0, 0),
                new(5, "get", [hostile], hostile, hostile, PageText.Quote(hostile), 0, 0),
                new(6, "net", [hostile, hostile], hostile, hostile, "1 match: POST " + PageText.Quote(hostile) + " 200 1 B " + hostile + "=" + PageText.Quote(hostile), 0, 0),
                new(7, "net", [hostile], hostile, hostile, "1 match: POST /a 200 1 B", 0, 0),
                new(8, "tree", [hostile, hostile], hostile, hostile, hostile, 0, 0),
                new(9, "shot", [hostile], hostile, hostile, hostile, 0, 0),
                new(10, "cache", [], hostile, hostile, hostile, 0, 0),
                new(11, hostile, [hostile], hostile, hostile, hostile, 0, 0),
                new(12, "find", [hostile], hostile, hostile, hostile, 0, 0),
            ];

            ParkResult result = Write(steps, trees: [8], shots: [9]);

            if (!result.IsWritten)
            {
                failures.Add(label + "refused: " + result.Error);
                continue;
            }

            string source = result.Source!;
            string[] body = BodyOf(source, "SalesOrderSave");
            bool shape = body.Length is 9 && body.All(line => AllowedLine.IsMatch(line));
            bool skeleton = source == Expected("SalesOrderSave", "\"SO301000\"", "\"lab\"", "1.2.3", [.. body.Select(line => line.TrimStart())]);
            bool plain = source.All(unit => unit is '\n' or (>= ' ' and <= '~'));
            if (!shape || !skeleton || !plain)
            {
                failures.Add(label + "shape=" + shape + " skeleton=" + skeleton + " plain=" + plain);
            }
        }

        Assert.True(failures is [], string.Join(" | ", failures));
    }

    [Fact]
    public void Write_AHostileCommandName_IsNeverEchoedAndTheStepIsSkipped()
    {
        string[] hostile = ["\"); System.IO.File.Delete(\"x", "open\n// step", "*/ using Evil; /*", "OPEN", "set" + CSharpLiteralTests.Unit(0x2028), "ACT", "open\0"];
        ParkStep[] steps = [Step(1, "open", ["A"]), .. hostile.Select((name, index) => Step(index + 2, name, ["x", "y"], FreshCache))];

        ParkResult result = Write(steps);

        Assert.True(result.IsWritten, result.Error);
        Assert.Equal(hostile.Length, result.Skipped);
        Assert.Equal(1, result.Replayed);
        Assert.Equal(Expected("SalesOrderSave", "\"SO301000\"", "\"lab\"", "1.2.3", "await OpenAsync(\"A\"); // step 1 open"), result.Source);
    }

    [Fact]
    public void Write_AHostileCategoryAndAddress_NeverReachTheSource()
    {
        ParkStep step = new(1, "open", ["A"], "\"); Evil(\"", "*/ Evil /*", "ok", 0, 0);

        ParkResult result = Write([step], category: "\"); Evil(\"");

        Assert.Equal(Expected("SalesOrderSave", "\"lab\"", "\"lab\"", "1.2.3", "await OpenAsync(\"A\"); // step 1 open"), result.Source);
    }

    [Fact]
    public void Write_ANullRequest_Throws() =>
        _ = Assert.Throws<ArgumentNullException>(() => ParkedTestWriter.Write(request: null!));

    // A layer that answers what the test says and remembers what it was asked.
    private sealed class RecordingLayer(string? answer) : IParkLayer
    {
        public List<string> Asked { get; } = [];

        public string? Category(string openTarget)
        {
            Asked.Add(openTarget);
            return answer;
        }
    }
}
