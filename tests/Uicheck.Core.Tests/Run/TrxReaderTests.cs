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
    private const string Ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    // The milliseconds a read of a file that is no regular file may take.
    private const int AtOnce = 5000;

    // The marks that reorder the text: right-to-left override, left-to-right isolate, right-to-left mark.
    private const string Rlo = "\x202E";
    private const string Lri = "\x2066";
    private const string Rlm = "\x200F";

    // A whole document around the results.
    private static string Trx(params string[] results)
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
        + "<TestRun id=\"6f1c\" name=\"run\" runUser=\"u\" xmlns=\"" + Ns + "\">\n"
        + "  <Times creation=\"2026-11-13T10:00:00.0000000+01:00\" />\n"
        + "  <TestSettings name=\"default\" id=\"1\" />\n"
        + "  <Results>\n"
        + string.Join('\n', results) + "\n"
        + "  </Results>\n"
        + "  <TestDefinitions />\n"
        + "  <ResultSummary outcome=\"Completed\"><Counters total=\"1\" /></ResultSummary>\n"
        + "</TestRun>\n";
    }

    // One result; the message goes to Output/ErrorInfo/Message, escaped for XML.
    private static string Result(
        string? testName,
        string? outcome,
        string? duration = "00:00:01.5000000",
        string? message = null,
        string inner = "")
    {
        StringBuilder result = new("    <UnitTestResult executionId=\"e\" testId=\"t\"");
        if (testName is not null)
        {
            _ = result.Append(" testName=\"").Append(Escape(testName)).Append('"');
        }

        _ = result.Append(" computerName=\"host\"");
        if (duration is not null)
        {
            _ = result.Append(" duration=\"").Append(duration).Append('"');
        }

        if (outcome is not null)
        {
            _ = result.Append(" outcome=\"").Append(outcome).Append('"');
        }

        _ = result.Append(" testListId=\"l\">");
        if (message is not null)
        {
            _ = result.Append("<Output><StdOut>standard output</StdOut><ErrorInfo><Message>")
                .Append(Escape(message))
                .Append("</Message><StackTrace>   at Parked.Secret.Frame() in /home/x/parked/A.cs:line 3</StackTrace></ErrorInfo></Output>");
        }

        return result.Append(inner).Append("</UnitTestResult>").ToString();
    }

    private static string Escape(string text)
    {
        return text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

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
            Result("Parked.A.AAsync", "Passed", "00:00:12.4000000"),
            Result("Parked.B.BAsync", "Failed", "00:00:03.2500000", "Expected p\"Saved\" but was p\"Error\""),
            Result("Parked.C.CAsync", "Skipped", "00:00:00"),
            Result("Parked.D.DAsync", "NotExecuted", "00:00:00")));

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
        Assert.Equal(expected, One(Trx(Result("A.AAsync", outcome))).Outcome);

    // A test that errored, timed out or was aborted did not pass: it is a failure of the run, exit 1.
    [Theory]
    [InlineData("Error")]
    [InlineData("Timeout")]
    [InlineData("Aborted")]
    public void Read_AnOutcomeThatDidNotPass_FailsTheRun(string outcome)
    {
        using TempDirectory temp = new();
        TrxReport report = Read(Trx(Result("Parked.A.AAsync", "Passed", "00:00:01"), Result("Parked.B.BAsync", outcome, "00:00:02", "boom")));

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
        TrxReport report = Read(Trx(Result("Parked.A.AAsync", "Passed", "00:00:01"), Result("Parked.B.BAsync", outcome, "00:00:00")));

        Answer answer = RunAnswer.Result(new AnswerWriter(temp.Path), [new RunCategory("SO1", report.Results)], RunFreshness.Yes, TimeSpan.FromSeconds(3), traceDirectory: null);

        Assert.Equal("2 tests: 1 passed 0 failed 1 skipped screens=1 fresh=yes 3s: PASS SO1 A 1.0s; SKIP SO1 B 0.0s", answer.Line);
    }

    [Theory]
    [InlineData("SalesOrderSaveAsync", "SalesOrderSave", true)]
    [InlineData("SalesOrderSave.SalesOrderSaveAsync", "SalesOrderSave", true)]
    [InlineData("Parked.SalesOrderSave.SalesOrderSaveAsync", "SalesOrderSave", true)]
    [InlineData("A_1.A_1Async", "A_1", true)]
    [InlineData("Other.SalesOrderSave.SalesOrderSaveAsync", "test1", false)]
    [InlineData("SalesOrderSave.OtherAsync", "test1", false)]
    [InlineData("SalesOrderSave.SalesOrderSave", "test1", false)]
    [InlineData("SalesOrderSave", "test1", false)]
    [InlineData("Async", "test1", false)]
    [InlineData("Parked.A.B.BAsync", "test1", false)]
    [InlineData("SalesOrderSaveAsync(1)", "test1", false)]
    [InlineData("1A.1AAsync", "test1", false)]
    [InlineData("_A._AAsync", "test1", false)]
    [InlineData("x\"y.x\"yAsync", "test1", false)]
    [InlineData("A b.A bAsync", "test1", false)]
    [InlineData("É.ÉAsync", "test1", false)]
    [InlineData("A..AAsync", "test1", false)]
    [InlineData("", "test1", false)]
    [InlineData(null, "test1", false)]
    public void Read_TestName_GivesTheClassOrTheStandIn(string? testName, string name, bool hasClassName)
    {
        TrxResult result = One(Trx(Result(testName, "Passed")));

        Assert.Equal(name, result.Name);
        Assert.Equal(hasClassName, result.HasClassName);
    }

    [Fact]
    public void Read_ClassOf64Characters_IsKeptAnd65IsNot()
    {
        string c64 = "A" + new string('b', 63);
        string c65 = "A" + new string('b', 64);

        TrxReport report = Read(Trx(Result(c64 + "." + c64 + "Async", "Passed"), Result(c65 + "." + c65 + "Async", "Passed")));

        Assert.Equal(c64 + ",test2", Names(report));
    }

    [Fact]
    public void Read_StandInNames_CountTheResultsOfTheFile()
    {
        TrxReport report = Read(Trx(
            Result("bad name", "Passed"),
            Result("A.AAsync", "Passed"),
            Result("other", "Failed"),
            Result("B.BAsync", "Passed")));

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
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), One(Trx(Result("A.AAsync", "Passed", duration))).Duration);

    [Theory]
    [InlineData("first\nsecond", "first")]
    [InlineData("first\r\nsecond", "first")]
    [InlineData("\n   \n\t\nthird line\nfourth", "third line")]
    [InlineData("  padded  ", "  padded  ")]
    [InlineData("say \"hi\" & 'bye' <b>", "say \"hi\" & 'bye' <b>")]
    [InlineData("a" + Rlo + "b" + Lri + "c" + Rlm + "d", "a" + Rlo + "b" + Lri + "c" + Rlm + "d")]
    public void Read_Message_IsItsFirstLineThatHoldsText(string message, string expected) =>
        Assert.Equal(expected, One(Trx(Result("A.AAsync", "Failed", message: message))).Message);

    [Theory]
    [InlineData("")]
    [InlineData("   \n \t ")]
    public void Read_BlankMessage_IsNull(string message) =>
        Assert.Null(One(Trx(Result("A.AAsync", "Failed", message: message))).Message);

    [Fact]
    public void Read_MessageOf10KB_IsCutTo1024()
    {
        string message = new('m', 10 * 1024);

        TrxResult result = One(Trx(Result("A.AAsync", "Failed", message: message + "\nrest")));

        Assert.Equal(new string('m', 1024), result.Message);
    }

    [Fact]
    public void Read_StackTraceAndOutput_NeverReachTheResult()
    {
        TrxResult result = One(Trx(Result("A.AAsync", "Failed", message: "boom")));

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
        Assert.Null(One(Trx(Result("A.AAsync", "Failed", inner: inner))).Message);

    [Fact]
    public void Read_NestedInnerResults_AreIgnored()
    {
        string inner = "<InnerResults>"
            + Result("Parked.Inner.InnerAsync", "Failed", message: "inner failure")
            + Result("Parked.Other.OtherAsync", "Passed")
            + "</InnerResults>";

        TrxReport report = Read(Trx(Result("Parked.A.AAsync", "Passed", inner: inner), Result("Parked.B.BAsync", "Passed")));

        Assert.Equal("A,B", Names(report));
        Assert.All(report.Results, result => Assert.Null(result.Message));
    }

    [Fact]
    public void Read_ResultsOutsideResults_AreIgnored()
    {
        string document = "<TestRun xmlns=\"" + Ns + "\">"
            + "<Other>" + Result("Parked.X.XAsync", "Failed") + "</Other>"
            + Result("Parked.Y.YAsync", "Failed")
            + "<Results>" + Result("Parked.A.AAsync", "Passed")
            + "<Group>" + Result("Parked.Z.ZAsync", "Failed") + "</Group>"
            + "<UnitTestResult xmlns=\"urn:other\" testName=\"W.WAsync\" outcome=\"Failed\" />"
            + "</Results></TestRun>";

        TrxResult result = One(document);

        Assert.Equal("A", result.Name);
    }

    [Fact]
    public void Read_TwoResultsBlocks_AreBothRead()
    {
        string document = "<TestRun xmlns=\"" + Ns + "\">"
            + "<Results>" + Result("Parked.A.AAsync", "Passed") + "</Results>"
            + "<TestDefinitions />"
            + "<Results>" + Result("Parked.B.BAsync", "Passed") + "</Results></TestRun>";

        Assert.Equal("A,B", Names(Read(document)));
    }

    [Fact]
    public void Read_EmptyElementResults_AreRead()
    {
        const string document = "<TestRun xmlns=\"" + Ns + "\"><Results>"
            + "<UnitTestResult testName=\"A.AAsync\" outcome=\"Passed\" duration=\"00:00:01\" />"
            + "<UnitTestResult testName=\"B.BAsync\" outcome=\"Failed\" duration=\"00:00:02\" />"
            + "</Results></TestRun>";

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
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Trx(Result("A.AAsync", "Passed")))];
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
        string document = Trx(Result("A.AAsync", "Passed")).Replace("?>\n", "?>\n<!DOCTYPE TestRun>\n", StringComparison.Ordinal);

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
        string[] results = [.. Enumerable.Range(1, TrxReader.MaxResults).Select(_ => Result("A.AAsync", "Passed"))];

        Assert.Equal(2000, Read(Trx(results)).Results.Count);
    }

    [Fact]
    public void Read_2001Results_AreNoResults()
    {
        string[] results = [.. Enumerable.Range(1, TrxReader.MaxResults + 1).Select(_ => Result("A.AAsync", "Passed"))];

        NoResults(Read(Trx(results)));
    }

    [Fact]
    public void Read_AStreamOfExactly16MB_IsRead()
    {
        using PaddedStream stream = new(Trx(Result("A.AAsync", "Passed")), TrxReader.MaxBytes);

        Assert.Equal("A", Assert.Single(TrxReader.Read(stream).Results).Name);
    }

    [Fact]
    public void Read_AStreamOverTheCap_IsNoResults()
    {
        using PaddedStream stream = new(Trx(Result("A.AAsync", "Passed")), TrxReader.MaxBytes + 1);

        NoResults(TrxReader.Read(stream));
        Assert.True(stream.Position <= TrxReader.MaxBytes + (128 * 1024), "the reader read past the cap");
    }

    [Fact]
    public void Read_AFileOverTheCap_IsNoResultsWithoutReadingIt()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string path = Path.Combine(temp.Path, "big.trx");
        byte[] head = Encoding.UTF8.GetBytes(Trx(Result("A.AAsync", "Passed")));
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
        File.WriteAllText(path, Trx(Result("Parked.A.AAsync", "Failed", "00:00:02.5", "x")));

        TrxResult result = Assert.Single(TrxReader.Read(path).Results);

        Assert.Equal(new TrxResult("A", TrxOutcome.Failed, TimeSpan.FromSeconds(2.5), "x") { HasClassName = true }, result);
    }

    [Fact]
    public void Read_AMissingFileADirectoryOrALink_IsNoResults()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        string real = Path.Combine(temp.Path, "r.trx");
        File.WriteAllText(real, Trx(Result("A.AAsync", "Passed")));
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
        await File.WriteAllTextAsync(Path.Combine(target, "r.trx"), Trx(Result("A.AAsync", "Passed")), TestContext.Current.CancellationToken);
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
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(Trx(Result("A.AAsync", "Passed"))));

        _ = TrxReader.Read(stream);

        Assert.True(stream.CanRead);
    }

    [Fact]
    public void Read_GeneratedDocuments_NeverThrow()
    {
        Lcg random = new(20261113);
        const string marks = "<>&\"'/=x \n\x0001";
        string valid = Trx(Result("Parked.A.AAsync", "Failed", message: "m"), Result("B.BAsync", "Passed"));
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
