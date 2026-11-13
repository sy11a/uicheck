using System.Diagnostics;
using System.Globalization;
using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The reader of the test results file, on hand-written documents of the shape the trx logger writes. No real file of
// the logger is available to the small tier: the exit test of M3 produces one.
public sealed class TrxReaderTests
{
    private const string Ns = TrxText.Ns;

    // The milliseconds a read of a file that is no regular file may take.
    private const int AtOnce = 5000;

    // The marks that reorder the text: right-to-left override, left-to-right isolate, right-to-left mark.
    private const string Rlo = "\x202E";
    private const string Lri = "\x2066";
    private const string Rlm = "\x200F";

    // A whole document of the tests: their results, then their definitions.
    private static string Trx(params TrxTest[] tests) => TrxText.Document(tests);

    // One test of the parked class (its definition Parked.<C>, <C>Async); a null class gives the result alone, with
    // no definition. The message goes to Output/ErrorInfo/Message, escaped for XML; the inner XML goes last.
    private static TrxTest Result(
        string? className,
        string? outcome,
        string? duration = TrxText.Duration,
        string? message = null,
        string inner = "")
    {
        string id = TrxText.NewId();
        return new TrxTest(
            TrxText.Result(id, outcome, duration, message, inner),
            className is null ? string.Empty : TrxText.Definition(id, "Parked." + className, className + "Async"));
    }

    // A TestDefinitions block of the definitions.
    private static string Definitions(params string[] definitions) => "<TestDefinitions>" + string.Concat(definitions) + "</TestDefinitions>";

    private static TrxReport Read(string document)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(document));
        return TrxReader.Read(stream);
    }

    private static TrxResult One(string document)
    {
        TrxReport report = Read(document);
        Assert.True(report.HasResults);
        return Assert.Single(report.Results);
    }

    private static string Names(TrxReport report) => string.Join(',', report.Results.Select(result => result.Name));

    private static void NoResults(TrxReport report)
    {
        Assert.False(report.HasResults);
        Assert.Empty(report.Results);
    }

    [Fact]
    public void Read_FourOutcomes_AreReadInTheirOrder()
    {
        TrxReport report = Read(Trx(
            Result("A", "Passed", "00:00:12.4000000"),
            Result("B", "Failed", "00:00:03.2500000", "Expected p\"Saved\" but was p\"Error\""),
            Result("C", "Skipped", "00:00:00"),
            Result("D", "NotExecuted", "00:00:00")));

        Assert.True(report.HasResults);
        TrxResult[] expected =
            [
                new TrxResult("A", TrxOutcome.Passed, TimeSpan.FromSeconds(12.4), Message: null) { HasClassName = true },
                new TrxResult("B", TrxOutcome.Failed, TimeSpan.FromSeconds(3.25), "Expected p\"Saved\" but was p\"Error\"") { HasClassName = true },
                new TrxResult("C", TrxOutcome.Skipped, TimeSpan.Zero, Message: null) { HasClassName = true },
                new TrxResult("D", TrxOutcome.Skipped, TimeSpan.Zero, Message: null) { HasClassName = true },
            ];
        Assert.Equal(expected, report.Results);
    }

    [Theory]
    [InlineData("Passed", TrxOutcome.Passed)]
    [InlineData("Failed", TrxOutcome.Failed)]
    [InlineData("Error", TrxOutcome.Failed)]
    [InlineData("Timeout", TrxOutcome.Failed)]
    [InlineData("Aborted", TrxOutcome.Failed)]
    [InlineData("NotExecuted", TrxOutcome.Skipped)]
    [InlineData("Inconclusive", TrxOutcome.Skipped)]
    [InlineData("Pending", TrxOutcome.Skipped)]
    [InlineData("Bogus", TrxOutcome.Skipped)]
    [InlineData("passed", TrxOutcome.Skipped)]
    [InlineData("error", TrxOutcome.Skipped)]
    [InlineData("", TrxOutcome.Skipped)]
    [InlineData(null, TrxOutcome.Skipped)]
    public void Read_Outcome_IsMapped(string? outcome, TrxOutcome expected) =>
        Assert.Equal(expected, One(Trx(Result("A", outcome))).Outcome);

    // A test that errored, timed out or was aborted did not pass: it is a failure of the run, exit 1.
    [Theory]
    [InlineData("Error")]
    [InlineData("Timeout")]
    [InlineData("Aborted")]
    public void Read_AnOutcomeThatDidNotPass_FailsTheRun(string outcome)
    {
        using TempDirectory temp = new();
        TrxReport report = Read(Trx(Result("A", "Passed", "00:00:01"), Result("B", outcome, "00:00:02", "boom")));

        Answer answer = RunAnswer.Result(new AnswerWriter(temp.Path), [new RunCategory("SO1", report.Results)], RunFreshness.Yes, TimeSpan.FromSeconds(3), traceDirectory: null);

        Assert.Equal("2 tests: 1 passed 1 failed 0 skipped screens=1 fresh=yes 3s: FAIL SO1 B 2.0s p\"boom\"; PASS SO1 A 1.0s", answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
    }

    // A test that did not run, or whose outcome is a word the reader does not know, is skipped, never a failure.
    [Theory]
    [InlineData("NotExecuted")]
    [InlineData("Inconclusive")]
    [InlineData("Pending")]
    [InlineData("Bogus")]
    public void Read_AnOutcomeThatDidNotRun_IsSkippedInTheRun(string outcome)
    {
        using TempDirectory temp = new();
        TrxReport report = Read(Trx(Result("A", "Passed", "00:00:01"), Result("B", outcome, "00:00:00")));

        Answer answer = RunAnswer.Result(new AnswerWriter(temp.Path), [new RunCategory("SO1", report.Results)], RunFreshness.Yes, TimeSpan.FromSeconds(3), traceDirectory: null);

        Assert.Equal("2 tests: 1 passed 0 failed 1 skipped screens=1 fresh=yes 3s: PASS SO1 A 1.0s; SKIP SO1 B 0.0s", answer.Line);
    }

    // The class of a result comes from its definition alone: className="Parked.<C>" and name="<C>Async".
    [Theory]
    [InlineData("Parked.SalesOrderSave", "SalesOrderSaveAsync", "SalesOrderSave", true)]
    [InlineData("Parked.A_1", "A_1Async", "A_1", true)]
    [InlineData("SalesOrderSave", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Other.SalesOrderSave", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("parked.SalesOrderSave", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.Inner.SalesOrderSave", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Other.Parked.SalesOrderSave", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave+Nested", "NestedAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave+Nested", "SalesOrderSave+NestedAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave", "OtherAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave", "SalesOrderSave", "test1", false)]
    [InlineData("Parked.SalesOrderSave", "SalesOrderSaveAsync(1)", "test1", false)]
    [InlineData("Parked.SalesOrderSave", "Parked.SalesOrderSave.SalesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave", "salesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave ", "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.1A", "1AAsync", "test1", false)]
    [InlineData("Parked._A", "_AAsync", "test1", false)]
    [InlineData("Parked.x\"y", "x\"yAsync", "test1", false)]
    [InlineData("Parked.A b", "A bAsync", "test1", false)]
    [InlineData("Parked.É", "ÉAsync", "test1", false)]
    [InlineData("Parked.", "Async", "test1", false)]
    [InlineData("Parked", "ParkedAsync", "test1", false)]
    [InlineData("", "", "test1", false)]
    [InlineData(null, "SalesOrderSaveAsync", "test1", false)]
    [InlineData("Parked.SalesOrderSave", null, "test1", false)]
    public void Read_Definition_GivesTheClassOrTheStandIn(string? className, string? method, string name, bool hasClassName)
    {
        TrxResult result = One(Trx(TrxText.Defined(className, method, "Passed")));

        Assert.Equal(name, result.Name);
        Assert.Equal(hasClassName, result.HasClassName);
    }

    // The test name of the result says nothing: with no definition of its id, a result has no class.
    [Theory]
    [InlineData("Parked.A.AAsync")]
    [InlineData("A.AAsync")]
    [InlineData("AAsync")]
    public void Read_ATestNameWithNoDefinition_IsTheStandIn(string testName)
    {
        TrxResult result = One(Trx(new TrxTest(TrxText.Result(TrxText.NewId(), "Passed", testName: testName), Definition: string.Empty)));

        Assert.Equal(("test1", false), (result.Name, result.HasClassName));
    }

    // A result with no id, or an id another definition holds, is no class; a definition of another id names nothing.
    [Fact]
    public void Read_AResultWithNoIdOrAnotherId_IsTheStandIn()
    {
        string other = TrxText.NewId();
        TrxReport report = Read(TrxText.Document(
            [TrxText.Result(id: null, "Passed"), TrxText.Result(TrxText.NewId(), "Passed")],
            [TrxText.Definition(other, "Parked.A", "AAsync")]));

        Assert.Equal("test1,test2", Names(report));
        Assert.All(report.Results, result => Assert.False(result.HasClassName));
    }

    // An id defined twice names no class, whether the two agree or not.
    [Theory]
    [InlineData("A", "A")]
    [InlineData("A", "B")]
    public void Read_TwoDefinitionsOfOneId_NameNoClass(string first, string second)
    {
        string id = TrxText.NewId();
        TrxReport report = Read(TrxText.Document(
            [TrxText.Result(id, "Passed")],
            [TrxText.Definition(id, "Parked." + first, first + "Async"), TrxText.Definition(id, "Parked." + second, second + "Async")]));

        Assert.Equal(("test1", false), (Assert.Single(report.Results).Name, report.Results[0].HasClassName));
    }

    // A UnitTest with two TestMethod elements names no class; a TestMethod deeper than the UnitTest, of another
    // namespace or outside TestDefinitions is not its method.
    [Theory]
    [InlineData("<UnitTest id=\"{id}\"><TestMethod className=\"Parked.A\" name=\"AAsync\" /><TestMethod className=\"Parked.A\" name=\"AAsync\" /></UnitTest>")]
    [InlineData("<UnitTest id=\"{id}\"><Execution><TestMethod className=\"Parked.A\" name=\"AAsync\" /></Execution></UnitTest>")]
    [InlineData("<UnitTest id=\"{id}\"><TestMethod xmlns=\"urn:other\" className=\"Parked.A\" name=\"AAsync\" /></UnitTest>")]
    [InlineData("<UnitTest xmlns=\"urn:other\" id=\"{id}\"><TestMethod className=\"Parked.A\" name=\"AAsync\" /></UnitTest>")]
    [InlineData("<Other id=\"{id}\"><TestMethod className=\"Parked.A\" name=\"AAsync\" /></Other>")]
    [InlineData("<UnitTest><TestMethod className=\"Parked.A\" name=\"AAsync\" /></UnitTest>")]
    public void Read_ADefinitionOfAnotherShape_NamesNoClass(string definition)
    {
        string id = TrxText.NewId();

        TrxReport report = Read(TrxText.Document([TrxText.Result(id, "Passed")], [definition.Replace("{id}", id, StringComparison.Ordinal)]));

        Assert.Equal(("test1", false), (Assert.Single(report.Results).Name, report.Results[0].HasClassName));
    }

    // A definition outside TestDefinitions is none.
    [Fact]
    public void Read_ADefinitionOutsideTestDefinitions_NamesNoClass()
    {
        string id = TrxText.NewId();
        string document = "<TestRun xmlns=\"" + Ns + "\"><Results>" + TrxText.Result(id, "Passed") + "</Results>"
            + "<Other>" + TrxText.Definition(id, "Parked.A", "AAsync") + "</Other>"
            + "<Results><TestDefinitions>" + TrxText.Definition(id, "Parked.A", "AAsync") + "</TestDefinitions></Results></TestRun>";

        Assert.Equal(("test1", false), (One(document).Name, One(document).HasClassName));
    }

    // The definitions may come before the results: the class is joined all the same.
    [Fact]
    public void Read_DefinitionsBeforeTheResults_AreJoined()
    {
        TrxTest a = Result("A", "Passed");
        string document = "<TestRun xmlns=\"" + Ns + "\">" + Definitions(a.Definition) + "<Results>" + a.Result + "</Results></TestRun>";

        Assert.Equal(("A", true), (One(document).Name, One(document).HasClassName));
    }

    // Two results of one defined id are both of its class.
    [Fact]
    public void Read_TwoResultsOfOneId_AreBothOfItsClass()
    {
        TrxTest a = Result("A", "Passed");

        Assert.Equal("A,A", Names(Read(TrxText.Document([a.Result, a.Result], [a.Definition]))));
    }

    [Fact]
    public void Read_ClassOf64Characters_IsKeptAnd65IsNot()
    {
        string c64 = "A" + new string('b', 63);
        string c65 = "A" + new string('b', 64);

        TrxReport report = Read(Trx(Result(c64, "Passed"), Result(c65, "Passed")));

        Assert.Equal(c64 + ",test2", Names(report));
    }

    [Fact]
    public void Read_StandInNames_CountTheResultsOfTheFile()
    {
        TrxReport report = Read(Trx(
            Result(className: null, "Passed"),
            Result("A", "Passed"),
            TrxText.Defined("Parked.Other", "OtherTestAsync", "Failed"),
            Result("B", "Passed")));

        Assert.Equal("test1,A,test3,B", Names(report));
    }

    [Theory]
    [InlineData("00:00:12.4000000", 12_400)]
    [InlineData("00:00:12.4", 12_400)]
    [InlineData("00:01:02.0500000", 62_050)]
    [InlineData("1.02:03:04", 93_784_000)]
    [InlineData("00:00:00", 0)]
    [InlineData("", 0)]
    [InlineData("bad", 0)]
    [InlineData("-00:00:01", 0)]
    [InlineData(null, 0)]
    public void Read_Duration_IsTheConstantFormatOrZero(string? duration, long milliseconds) =>
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), One(Trx(Result("A", "Passed", duration))).Duration);

    [Theory]
    [InlineData("first\nsecond", "first")]
    [InlineData("first\r\nsecond", "first")]
    [InlineData("\n   \n\t\nthird line\nfourth", "third line")]
    [InlineData("  padded  ", "  padded  ")]
    [InlineData("say \"hi\" & 'bye' <b>", "say \"hi\" & 'bye' <b>")]
    [InlineData("a" + Rlo + "b" + Lri + "c" + Rlm + "d", "a" + Rlo + "b" + Lri + "c" + Rlm + "d")]
    public void Read_Message_IsItsFirstLineThatHoldsText(string message, string expected) =>
        Assert.Equal(expected, One(Trx(Result("A", "Failed", message: message))).Message);

    [Theory]
    [InlineData("")]
    [InlineData("   \n \t ")]
    public void Read_BlankMessage_IsNull(string message) =>
        Assert.Null(One(Trx(Result("A", "Failed", message: message))).Message);

    [Fact]
    public void Read_MessageOf10KB_IsCutTo1024()
    {
        string message = new('m', 10 * 1024);

        TrxResult result = One(Trx(Result("A", "Failed", message: message + "\nrest")));

        Assert.Equal(new string('m', 1024), result.Message);
    }

    [Fact]
    public void Read_StackTraceAndOutput_NeverReachTheResult()
    {
        TrxResult result = One(Trx(Result("A", "Failed", message: "boom")));

        Assert.Equal("boom", result.Message);
        Assert.DoesNotContain("Secret", result.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("standard output", result.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Output><StdOut>out</StdOut></Output>")]
    [InlineData("<ErrorInfo><Message>not under Output</Message></ErrorInfo>")]
    [InlineData("<Output><Message>not under ErrorInfo</Message></Output>")]
    [InlineData("<Output><ErrorInfo><X><Message>too deep</Message></X></ErrorInfo></Output>")]
    [InlineData("<Output xmlns=\"urn:other\"><ErrorInfo><Message>other namespace</Message></ErrorInfo></Output>")]
    public void Read_AMessageInAnotherPlace_IsNotTheMessage(string inner) =>
        Assert.Null(One(Trx(Result("A", "Failed", inner: inner))).Message);

    [Fact]
    public void Read_NestedInnerResults_AreIgnored()
    {
        // The inner results are defined too: they are ignored for where they stand, not for a missing definition.
        TrxTest innerFailed = Result("Inner", "Failed", message: "inner failure");
        TrxTest innerPassed = Result("Other", "Passed");
        string inner = "<InnerResults>" + innerFailed.Result + innerPassed.Result + "</InnerResults>";
        TrxTest a = Result("A", "Passed", inner: inner);

        TrxReport report = Read(Trx(a with { Definition = a.Definition + innerFailed.Definition + innerPassed.Definition }, Result("B", "Passed")));

        Assert.Equal("A,B", Names(report));
        Assert.All(report.Results, result => Assert.Null(result.Message));
    }

    [Fact]
    public void Read_ResultsOutsideResults_AreIgnored()
    {
        TrxTest x = Result("X", "Failed");
        TrxTest y = Result("Y", "Failed");
        TrxTest a = Result("A", "Passed");
        TrxTest z = Result("Z", "Failed");
        TrxTest w = Result("W", "Failed");
        string document = "<TestRun xmlns=\"" + Ns + "\">"
            + "<Other>" + x.Result + "</Other>"
            + y.Result
            + "<Results>" + a.Result
            + "<Group>" + z.Result + "</Group>"
            + w.Result.Replace("<UnitTestResult ", "<UnitTestResult xmlns=\"urn:other\" ", StringComparison.Ordinal)
            + "</Results>"
            + Definitions(x.Definition, y.Definition, a.Definition, z.Definition, w.Definition)
            + "</TestRun>";

        TrxResult result = One(document);

        Assert.Equal("A", result.Name);
    }

    [Fact]
    public void Read_TwoResultsBlocks_AreBothRead()
    {
        TrxTest a = Result("A", "Passed");
        TrxTest b = Result("B", "Passed");
        string document = "<TestRun xmlns=\"" + Ns + "\">"
            + "<Results>" + a.Result + "</Results>"
            + Definitions(a.Definition, b.Definition)
            + "<Results>" + b.Result + "</Results></TestRun>";

        Assert.Equal("A,B", Names(Read(document)));
    }

    // Two TestDefinitions blocks are both read.
    [Fact]
    public void Read_TwoDefinitionsBlocks_AreBothRead()
    {
        TrxTest a = Result("A", "Passed");
        TrxTest b = Result("B", "Passed");
        string document = "<TestRun xmlns=\"" + Ns + "\">"
            + "<Results>" + a.Result + b.Result + "</Results>"
            + Definitions(a.Definition) + "<TestSettings />" + Definitions(b.Definition) + "</TestRun>";

        Assert.Equal("A,B", Names(Read(document)));
    }

    [Fact]
    public void Read_EmptyElementResults_AreRead()
    {
        const string document = "<TestRun xmlns=\"" + Ns + "\"><Results>"
            + "<UnitTestResult testId=\"ida\" outcome=\"Passed\" duration=\"00:00:01\" />"
            + "<UnitTestResult testId=\"idb\" outcome=\"Failed\" duration=\"00:00:02\" />"
            + "</Results><TestDefinitions>"
            + "<UnitTest id=\"ida\"><TestMethod className=\"Parked.A\" name=\"AAsync\" /></UnitTest>"
            + "<UnitTest id=\"idb\"><TestMethod className=\"Parked.B\" name=\"BAsync\" /></UnitTest>"
            + "</TestDefinitions></TestRun>";

        TrxReport report = Read(document);

        Assert.Equal("A,B", Names(report));
        Assert.Equal("Passed,Failed", string.Join(',', report.Results.Select(result => result.Outcome)));
    }

    [Fact]
    public void Read_NoResultInTheFile_HasResultsButNone()
    {
        TrxReport report = Read(Trx());

        Assert.True(report.HasResults);
        Assert.Empty(report.Results);
    }

    [Fact]
    public void Read_AByteOrderMark_IsRead()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Trx(Result("A", "Passed")))];
        using MemoryStream stream = new(bytes);

        Assert.Equal("A", Assert.Single(TrxReader.Read(stream).Results).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml at all")]
    [InlineData("{\"TestRun\": {}}")]
    [InlineData("<TestRun xmlns=\"" + Ns + "\"><Results>")]
    [InlineData("<TestRun><Results><UnitTestResult testName=\"A.AAsync\" outcome=\"Passed\" /></Results></TestRun>")]
    [InlineData("<TestRun xmlns=\"urn:other\"><Results><UnitTestResult testName=\"A.AAsync\" outcome=\"Passed\" /></Results></TestRun>")]
    [InlineData("<Other xmlns=\"" + Ns + "\"><Results><UnitTestResult testName=\"A.AAsync\" outcome=\"Passed\" /></Results></Other>")]
    [InlineData("<TestRun xmlns=\"" + Ns + "\"><Results><UnitTestResult testName=\"A.AAsync\" outcome=\"Passed\">&undefined;</UnitTestResult></Results></TestRun>")]
    public void Read_AnotherShape_IsNoResults(string document) => NoResults(Read(document));

    [Fact]
    public void Read_ADtd_IsNoResults()
    {
        string document = Trx(Result("A", "Passed")).Replace("?>\n", "?>\n<!DOCTYPE TestRun>\n", StringComparison.Ordinal);

        NoResults(Read(document));
    }

    [Fact]
    public void Read_AnExternalEntity_IsNoResultsAndTheFileIsNotRead()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string secretPath = Path.Combine(temp.Path, "secret.txt");
        const string secret = "TOPSECRET-1b2e";
        File.WriteAllText(secretPath, secret);
        string uri = new Uri(secretPath).AbsoluteUri;
        string document = "<?xml version=\"1.0\"?>\n"
            + "<!DOCTYPE TestRun [ <!ENTITY xxe SYSTEM \"" + uri + "\"> <!ENTITY web SYSTEM \"http://127.0.0.1:9/x\"> ]>\n"
            + "<TestRun xmlns=\"" + Ns + "\"><Results>"
            + "<UnitTestResult testName=\"A.AAsync\" outcome=\"Failed\"><Output><ErrorInfo><Message>&xxe;&web;</Message></ErrorInfo></Output></UnitTestResult>"
            + "</Results></TestRun>";
        string trx = Path.Combine(temp.Path, "results.trx");
        File.WriteAllText(trx, document);
        DateTime accessed = File.GetLastAccessTimeUtc(secretPath);

        Stopwatch watch = Stopwatch.StartNew();
        TrxReport fromStream = Read(document);
        TrxReport fromFile = TrxReader.Read(trx);
        watch.Stop();

        NoResults(fromStream);
        NoResults(fromFile);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "the reader waited on the network");
        Assert.Equal(accessed, File.GetLastAccessTimeUtc(secretPath));
    }

    [Fact]
    public void Read_AnInternalEntityExpansion_IsNoResults()
    {
        const string document = "<?xml version=\"1.0\"?>\n"
            + "<!DOCTYPE TestRun [ <!ENTITY a\"aaaaaaaaaa\"> <!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"> ]>\n"
            + "<TestRun xmlns=\"" + Ns + "\"><Results>"
            + "<UnitTestResult testName=\"A.AAsync\" outcome=\"Failed\"><Output><ErrorInfo><Message>&b;</Message></ErrorInfo></Output></UnitTestResult>"
            + "</Results></TestRun>";

        NoResults(Read(document));
    }

    [Fact]
    public void Read_2000Results_AreRead()
    {
        TrxTest[] results = [.. Enumerable.Range(1, TrxReader.MaxResults).Select(_ => Result("A", "Passed"))];

        Assert.Equal(2000, Read(Trx(results)).Results.Count);
    }

    [Fact]
    public void Read_2001Results_AreNoResults()
    {
        // The results alone, with no definition: the cap of the results counts them.
        TrxTest[] results = [.. Enumerable.Range(1, TrxReader.MaxResults + 1).Select(_ => Result(className: null, "Passed"))];

        NoResults(Read(Trx(results)));
    }

    // The definitions count against the cap too: 2000 of them are read, 2001 are no results.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Read_DefinitionsOverTheCap_AreNoResults(int extra, bool read)
    {
        TrxTest a = Result("A", "Passed");
        string[] definitions =
        [
            a.Definition,
            .. Enumerable.Range(1, TrxReader.MaxResults - 1 + extra).Select(_ => TrxText.Definition(TrxText.NewId(), "Parked.B", "BAsync")),
        ];

        TrxReport report = Read(TrxText.Document([a.Result], definitions));

        if (read)
        {
            Assert.Equal("A", Assert.Single(report.Results).Name);
        }
        else
        {
            NoResults(report);
        }
    }

    [Fact]
    public void Read_AStreamOfExactly16MB_IsRead()
    {
        using PaddedStream stream = new(Trx(Result("A", "Passed")), TrxReader.MaxBytes);

        Assert.Equal("A", Assert.Single(TrxReader.Read(stream).Results).Name);
    }

    [Fact]
    public void Read_AStreamOverTheCap_IsNoResults()
    {
        using PaddedStream stream = new(Trx(Result("A", "Passed")), TrxReader.MaxBytes + 1);

        NoResults(TrxReader.Read(stream));
        Assert.True(stream.Position <= TrxReader.MaxBytes + (128 * 1024), "the reader read past the cap");
    }

    [Fact]
    public void Read_AFileOverTheCap_IsNoResultsWithoutReadingIt()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string path = Path.Combine(temp.Path, "big.trx");
        byte[] head = Encoding.UTF8.GetBytes(Trx(Result("A", "Passed")));
        using (FileStream file = new(path, FileMode.CreateNew))
        {
            file.Write(head);
            file.SetLength(TrxReader.MaxBytes + 1);
        }

        NoResults(TrxReader.Read(path));
    }

    [Fact]
    public void Read_AFile_IsRead()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string path = Path.Combine(temp.Path, "r.trx");
        File.WriteAllText(path, Trx(Result("A", "Failed", "00:00:02.5", "x")));

        TrxResult result = Assert.Single(TrxReader.Read(path).Results);

        Assert.Equal(new TrxResult("A", TrxOutcome.Failed, TimeSpan.FromSeconds(2.5), "x") { HasClassName = true }, result);
    }

    [Fact]
    public void Read_AMissingFileADirectoryOrALink_IsNoResults()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string real = Path.Combine(temp.Path, "r.trx");
        File.WriteAllText(real, Trx(Result("A", "Passed")));
        string link = Path.Combine(temp.Path, "link.trx");
        _ = File.CreateSymbolicLink(link, real);

        NoResults(TrxReader.Read(Path.Combine(temp.Path, "missing.trx")));
        NoResults(TrxReader.Read(temp.Path));
        NoResults(TrxReader.Read(link));
    }

    // Only a regular file with bytes in it is opened: anything else is no results, at once. The small tier keeps no
    // clock, so the timeout of the test is the one of xunit, and the read runs on another thread for it to fire.
    [Fact(Timeout = AtOnce)]
    public async Task Read_ADirectory_IsNoResultsAtOnceAsync()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string directory = Path.Combine(temp.Path, "r.trx");
        _ = Directory.CreateDirectory(directory);

        NoResults(await ReadAtOnceAsync(directory, TestContext.Current.CancellationToken));
    }

    [Fact(Timeout = AtOnce)]
    public async Task Read_AnEmptyFile_IsNoResultsAtOnceAsync()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string path = Path.Combine(temp.Path, "r.trx");
        await File.WriteAllBytesAsync(path, [], TestContext.Current.CancellationToken);

        NoResults(await ReadAtOnceAsync(path, TestContext.Current.CancellationToken));
    }

    // The small tier starts no child process, so no mkfifo: a link to a directory stands in for the file whose open
    // would wait.
    [Fact(Timeout = AtOnce)]
    public async Task Read_ALinkToADirectory_IsNoResultsAtOnceAsync()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string target = Path.Combine(temp.Path, "target");
        _ = Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, "r.trx"), Trx(Result("A", "Passed")), TestContext.Current.CancellationToken);
        string link = Path.Combine(temp.Path, "link.trx");
        _ = Directory.CreateSymbolicLink(link, target);

        NoResults(await ReadAtOnceAsync(link, TestContext.Current.CancellationToken));
    }

    // A device shows no size and is never opened: /dev/zero has no end.
    [Fact(Timeout = AtOnce)]
    public async Task Read_ADevice_IsNoResultsAtOnceAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "no /dev/zero on Windows");

        NoResults(await ReadAtOnceAsync("/dev/zero", TestContext.Current.CancellationToken));
    }

    // Reads the file on another thread, so that the timeout of the test fires when the read waits.
    private static async Task<TrxReport> ReadAtOnceAsync(string path, CancellationToken cancellation) =>
        await Task.Run(() => TrxReader.Read(path), cancellation);

    [Fact]
    public void Read_TheStream_StaysOpen()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(Trx(Result("A", "Passed"))));

        _ = TrxReader.Read(stream);

        Assert.True(stream.CanRead);
    }

    [Fact]
    public void Read_GeneratedDocuments_NeverThrow()
    {
        Lcg random = new(20261113);
        const string marks = "<>&\"'/=x \n\x0001";
        string valid = Trx(Result("A", "Failed", message: "m"), Result("B", "Passed"));
        for (int round = 0; round < 300; round++)
        {
            char[] text = valid.ToCharArray();
            int changes = random.Next(1, 6);
            for (int i = 0; i < changes; i++)
            {
                text[random.Next(0, text.Length)] = marks[random.Next(0, marks.Length)];
            }

            TrxReport report = Read(new string(text));

            Assert.True(report.Results.Count <= 2, round.ToString(CultureInfo.InvariantCulture));
        }
    }

    // A stream of a document with spaces before its end, to the length given, made on the fly.
    private sealed class PaddedStream : Stream
    {
        private readonly byte[] _head;
        private readonly byte[] _tail;
        private readonly long _length;
        private long _position;

        public PaddedStream(string document, long length)
        {
            int cut = document.IndexOf("  </Results>", StringComparison.Ordinal);
            _head = Encoding.UTF8.GetBytes(document[..cut]);
            _tail = Encoding.UTF8.GetBytes(document[cut..]);
            _length = length;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int done = 0;
            long tailStart = _length - _tail.Length;
            while (done < count && _position < _length)
            {
                byte value = (byte)' ';
                if (_position < _head.Length)
                {
                    value = _head[_position];
                }
                else if (_position >= tailStart)
                {
                    value = _tail[_position - tailStart];
                }

                buffer[offset + done] = value;
                done++;
                _position++;
            }

            return done;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
