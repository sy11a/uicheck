using System.Text;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The strict reader of a journal (decision 0002 B8): the page text in it is untrusted, so a line that is not exactly
// the line the host writes is an error, and the error line never holds journal text.
public sealed class JournalReaderTests : IDisposable
{
    private const string Valid =
        "{\"t\":\"2026-01-01T00:00:00.000Z\",\"cmd\":\"open\",\"args\":[\"SO301000\"],\"addr\":null,\"locator\":null,\"answer\":\"ok\",\"code\":0,\"mark\":0}";

    private const string Secret = "SECRET-journal-text-7731";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    public static TheoryData<string> BadLines()
    {
        return [
        // A missing field, one per field.
        Valid.Replace("\"t\":\"2026-01-01T00:00:00.000Z\",", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"cmd\":\"open\",", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"],", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"addr\":null,", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"locator\":null,", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"answer\":\"ok\",", string.Empty, StringComparison.Ordinal),
        Valid.Replace("\"code\":0,", string.Empty, StringComparison.Ordinal),
        Valid.Replace(",\"mark\":0", string.Empty, StringComparison.Ordinal),

        // A wrong type.
        Valid.Replace("\"t\":\"2026-01-01T00:00:00.000Z\"", "\"t\":5", StringComparison.Ordinal),
        Valid.Replace("\"cmd\":\"open\"", "\"cmd\":null", StringComparison.Ordinal),
        Valid.Replace("\"cmd\":\"open\"", "\"cmd\":[\"open\"]", StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"]", "\"args\":\"SO301000\"", StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"]", "\"args\":[1]", StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"]", "\"args\":[null]", StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"]", "\"args\":null", StringComparison.Ordinal),
        Valid.Replace("\"addr\":null", "\"addr\":5", StringComparison.Ordinal),
        Valid.Replace("\"locator\":null", "\"locator\":[]", StringComparison.Ordinal),
        Valid.Replace("\"answer\":\"ok\"", "\"answer\":null", StringComparison.Ordinal),
        Valid.Replace("\"answer\":\"ok\"", "\"answer\":{}", StringComparison.Ordinal),
        Valid.Replace("\"code\":0", "\"code\":\"0\"", StringComparison.Ordinal),
        Valid.Replace("\"code\":0", "\"code\":1.5", StringComparison.Ordinal),
        Valid.Replace("\"code\":0", "\"code\":99999999999", StringComparison.Ordinal),
        Valid.Replace("\"mark\":0", "\"mark\":true", StringComparison.Ordinal),

        // An extra field, a duplicate field (also written with an escape), a nesting that is too deep.
        Valid.Replace("\"mark\":0}", "\"mark\":0,\"extra\":1}", StringComparison.Ordinal),
        Valid.Replace("\"mark\":0}", "\"mark\":0,\"cmd\":\"open\"}", StringComparison.Ordinal),
        Valid.Replace("\"mark\":0}", "\"mark\":0,\"c\\u006dd\":\"act\"}", StringComparison.Ordinal),
        Valid.Replace("\"answer\":\"ok\"", "\"answer\":" + new string('[', 300) + new string(']', 300), StringComparison.Ordinal),
        Valid.Replace("\"args\":[\"SO301000\"]", "\"args\":[[[[[\"a\"]]]]]", StringComparison.Ordinal),

        // Not the line the host writes: spaces around, CR, an escaped lone surrogate, comments, a trailing comma, no object.
        " " + Valid,
        Valid + " ",
        Valid + "\r",
        "\t" + Valid,
        Valid.Replace("\"ok\"", "\"\\ud800\"", StringComparison.Ordinal),
        Valid.Replace("\"ok\"", "\"\\udc00x\"", StringComparison.Ordinal),
        Valid.Replace("\"mark\":0}", "\"mark\":0/*c*/}", StringComparison.Ordinal),
        Valid.Replace("\"mark\":0}", "\"mark\":0,}", StringComparison.Ordinal),
        "[]",
        "{}",
        "null",
        "{",
        "}",
        "x",
        Valid + Valid,
        Valid.Replace("\"ok\"", "\"" + Secret, StringComparison.Ordinal),
        ];
    }

    [Theory]
    [MemberData(nameof(BadLines))]
    public void Read_AMalformedLine_IsBadJournalWithItsNumberAndNoJournalText(string line)
    {
        string path = Write("a.jsonl", Valid + "\n" + line + "\n");

        JournalResult result = JournalReader.Read(path);

        Assert.False(result.IsLoaded);
        Assert.Null(result.Steps);
        Assert.Equal("bad journal: line 2", result.Error);
    }

    [Fact]
    public void Read_AByteOrderMark_IsBadJournal()
    {
        string path = WriteBytes("a.jsonl", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Valid + "\n")]);

        Assert.Equal("bad journal: line 1", JournalReader.Read(path).Error);
    }

    [Fact]
    public void Read_AByteOrderMarkOnALaterLine_IsBadJournalWithThatLine()
    {
        string path = WriteBytes("a.jsonl", [.. Encoding.UTF8.GetBytes(Valid + "\n"), 0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Valid + "\n")]);

        Assert.Equal("bad journal: line 2", JournalReader.Read(path).Error);
    }

    [Theory]
    [InlineData("FF")]
    [InlineData("C0AF")]
    [InlineData("EDA080")]
    [InlineData("E282")]
    [InlineData("80")]
    public void Read_InvalidUtf8InAnAnswer_IsBadJournal(string hex)
    {
        byte[] invalid = Convert.FromHexString(hex);
        byte[] head = Encoding.UTF8.GetBytes(Valid[..Valid.IndexOf("\"ok\"", StringComparison.Ordinal)] + "\"");
        byte[] tail = Encoding.UTF8.GetBytes("\"" + Valid[(Valid.IndexOf("\"ok\"", StringComparison.Ordinal) + 4)..] + "\n");
        string path = WriteBytes("a.jsonl", [.. head, .. invalid, .. tail]);

        JournalResult result = JournalReader.Read(path);

        Assert.Equal("bad journal: line 1", result.Error);
    }

    [Fact]
    public void Read_AnEmptyLineInTheMiddle_IsBadJournal()
    {
        string path = Write("a.jsonl", Valid + "\n\n" + Valid + "\n");

        Assert.Equal("bad journal: line 2", JournalReader.Read(path).Error);
    }

    [Fact]
    public void Read_TwoEmptyLinesAtTheEnd_IsBadJournal()
    {
        string path = Write("a.jsonl", Valid + "\n\n");

        Assert.Equal("bad journal: line 2", JournalReader.Read(path).Error);
    }

    [Fact]
    public void Read_AnEmptyFirstLine_IsBadJournal()
    {
        string path = Write("a.jsonl", "\n" + Valid + "\n");

        Assert.Equal("bad journal: line 1", JournalReader.Read(path).Error);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("")]
    public void Read_ALastLineWithOrWithoutItsEndOfLine_IsRead(string ending)
    {
        string path = Write("a.jsonl", Valid + "\n" + Valid + ending);

        JournalResult result = JournalReader.Read(path);

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal([1, 2], result.Steps!.Select(step => step.Number));
    }

    [Fact]
    public void Read_AnEmptyFile_LoadsNoStep()
    {
        JournalResult result = JournalReader.Read(Write("a.jsonl", string.Empty));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Empty(result.Steps!);
    }

    [Fact]
    public void Read_ALineOfTheLimit_IsReadAndOneByteMoreIsBad()
    {
        string head = Valid[..Valid.IndexOf("\"ok\"", StringComparison.Ordinal)];
        string tail = Valid[(Valid.IndexOf("\"ok\"", StringComparison.Ordinal) + 4)..];
        int fill = JournalReader.MaxLineBytes - head.Length - tail.Length - 2;
        string atLimit = head + "\"" + new string('a', fill) + "\"" + tail;
        string over = head + "\"" + new string('a', fill + 1) + "\"" + tail;

        Assert.Equal(65536, JournalReader.MaxLineBytes);
        Assert.Equal(JournalReader.MaxLineBytes, atLimit.Length);
        JournalResult fits = JournalReader.Read(Write("fits.jsonl", atLimit + "\n"));
        Assert.True(fits.IsLoaded, fits.Error);
        Assert.Equal(fill, Assert.Single(fits.Steps!).Answer.Length);
        Assert.Equal("bad journal: line 1", JournalReader.Read(Write("over.jsonl", over + "\n")).Error);
        Assert.Equal("bad journal: line 3", JournalReader.Read(Write("later.jsonl", Valid + "\n" + Valid + "\n" + over)).Error);
    }

    [Fact]
    public void Read_TheLimitOfLines_Is2000_AndOneMoreIsTooLarge()
    {
        string atLimit = Write("fits.jsonl", string.Concat(Enumerable.Repeat(Valid + "\n", JournalReader.MaxLines)));
        string over = Write("over.jsonl", string.Concat(Enumerable.Repeat(Valid + "\n", JournalReader.MaxLines + 1)));

        JournalResult fits = JournalReader.Read(atLimit);

        Assert.Equal(2000, JournalReader.MaxLines);
        Assert.True(fits.IsLoaded, fits.Error);
        Assert.Equal(2000, fits.Steps!.Count);
        Assert.Equal("bad journal: too large", JournalReader.Read(over).Error);
    }

    [Fact]
    public void Read_AFileOverEightMegabytes_IsTooLargeEvenWhenEveryLineIsFine()
    {
        string head = Valid[..Valid.IndexOf("\"ok\"", StringComparison.Ordinal)];
        string tail = Valid[(Valid.IndexOf("\"ok\"", StringComparison.Ordinal) + 4)..];
        string big = head + "\"" + new string('a', 4300) + "\"" + tail + "\n";
        string path = Write("big.jsonl", string.Concat(Enumerable.Repeat(big, 1950)));

        Assert.True(new FileInfo(path).Length > JournalReader.MaxBytes);
        Assert.Equal(8 * 1024 * 1024, JournalReader.MaxBytes);
        Assert.Equal("bad journal: too large", JournalReader.Read(path).Error);
    }

    [Fact]
    public void Read_AFileOfOneUnendingLineOverTheLimit_IsTooLargeAndIsNotParsed()
    {
        string path = Write("big.jsonl", Valid + "\n" + new string('a', JournalReader.MaxBytes));

        Assert.Equal("bad journal: too large", JournalReader.Read(path).Error);
    }

    [Fact]
    public void Read_AMissingFile_IsNoJournalWithTheFileNameOnly()
    {
        string path = Path.Combine(_temp.Path, "secret-dir", "nope.jsonl");

        JournalResult result = JournalReader.Read(path);

        Assert.Equal("no journal: nope.jsonl", result.Error);
        Assert.DoesNotContain("secret-dir", result.Error, StringComparison.Ordinal);
        Assert.Null(result.Steps);
    }

    [Fact]
    public void Read_AFileNameThatIsNotPlain_IsShownThroughPageText()
    {
        string path = Path.Combine(_temp.Path, "a \"b\"\n.jsonl");

        JournalResult result = JournalReader.Read(path);

        Assert.Equal("no journal: " + PageText.Path("a \"b\"\n.jsonl"), result.Error);
        Assert.DoesNotContain('\n', result.Error!);
    }

    // Old code (571393e) opened the path and so followed a link: the journal was read. Fails there.
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Read_ASymbolicLinkInPlaceOfTheFile_IsNoJournalEvenWhenItsTargetIsOne()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = Write("real.jsonl", Valid + "\n");
        string link = Path.Combine(_temp.Path, "link.jsonl");
        _ = File.CreateSymbolicLink(link, target);

        JournalResult result = JournalReader.Read(link);

        Assert.Equal("no journal: link.jsonl", result.Error);
        Assert.Null(result.Steps);
        Assert.True(JournalReader.Read(target).IsLoaded);
    }

    [Fact]
    public void Read_ADirectoryInPlaceOfTheFile_IsNoJournal()
    {
        _ = Directory.CreateDirectory(Path.Combine(_temp.Path, "x.jsonl"));

        JournalResult result = JournalReader.Read(Path.Combine(_temp.Path, "x.jsonl"));

        Assert.Equal("no journal: x.jsonl", result.Error);
    }

    [Fact]
    public void Read_AFileAHostIsStillAppendingTo_IsRead()
    {
        string path = Write("live.jsonl", Valid + "\n");
        using FileStream host = new(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        host.Write(Encoding.UTF8.GetBytes(Valid + "\n"));
        host.Flush();

        JournalResult result = JournalReader.Read(path);

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal(2, result.Steps!.Count);
    }

    [Fact]
    public void Read_NeverWrites_NotTheFileNorTheDirectory()
    {
        string path = Write("a.jsonl", Valid + "\n" + Valid + "\nnot json\n");
        byte[] before = File.ReadAllBytes(path);
        DateTime stamp = File.GetLastWriteTimeUtc(path);

        _ = JournalReader.Read(path);
        _ = JournalReader.Read(Path.Combine(_temp.Path, "none.jsonl"));

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(_temp.Path));
    }

    [Fact]
    public void Read_ALineTheRealHostWrote_ReadsBackFieldForField()
    {
        string state = Path.Combine(_temp.Path, "state");
        HostJournal journal = new(state, new FixedTimeProvider());
        string[] args = ["SO301000", "he said \"hi\" \\ \u00e9\u4e2d\ud83d\ude00", string.Empty, "line\nbreak\u2028"];
        Assert.True(journal.Write("s", "set", args, "Order.Description", "role=textbox[name=\"D\"]", "ok p\"x\u0085\"", 0, 3));
        Assert.True(journal.Write("s", "get", [], address: null, locator: null, "p\"3 rows\"", 1, 0));
        Assert.True(journal.Write("s", "tree", ["Details", "2"], "Details", locator: null, "line1\nline2", 0, 12));

        JournalResult result = JournalReader.Read(Path.Combine(state, "journal", "s.jsonl"));

        Assert.True(result.IsLoaded, result.Error);
        IReadOnlyList<ParkStep> steps = result.Steps!;
        Assert.Equal(3, steps.Count);
        Assert.Equal(1, steps[0].Number);
        Assert.Equal("set", steps[0].Command);
        Assert.Equal(args, steps[0].Args);
        Assert.Equal("Order.Description", steps[0].Address);
        Assert.Equal("role=textbox[name=\"D\"]", steps[0].Locator);
        Assert.Equal("ok p\"x\u0085\"", steps[0].Answer);
        Assert.Equal(0, steps[0].Code);
        Assert.Equal(3, steps[0].Mark);
        Assert.Equal(2, steps[1].Number);
        Assert.Equal("get", steps[1].Command);
        Assert.Empty(steps[1].Args);
        Assert.Null(steps[1].Address);
        Assert.Null(steps[1].Locator);
        Assert.Equal("p\"3 rows\"", steps[1].Answer);
        Assert.Equal(1, steps[1].Code);
        Assert.Equal(3, steps[2].Number);
        Assert.Equal(["Details", "2"], steps[2].Args);
        Assert.Equal("line1\nline2", steps[2].Answer);
        Assert.Equal(12, steps[2].Mark);
    }

    [Fact]
    public void Read_ATimeOnlyInTheLine_IsNotPartOfTheStep()
    {
        // The step has no time: two journals that differ only in "t" give the same steps.
        string first = Write("a.jsonl", Valid + "\n");
        string second = Write("b.jsonl", Valid.Replace("2026-01-01", "2030-12-31", StringComparison.Ordinal) + "\n");

        ParkStep a = Assert.Single(JournalReader.Read(first).Steps!);
        ParkStep b = Assert.Single(JournalReader.Read(second).Steps!);

        Assert.Equal((a.Command, a.Answer, a.Number), (b.Command, b.Answer, b.Number));
    }

    [Fact]
    public void Read_ANullPath_Throws() =>
        _ = Assert.Throws<ArgumentNullException>(() => JournalReader.Read(path: null!));

    private string Write(string name, string text) => WriteBytes(name, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));

    private string WriteBytes(string name, byte[] bytes)
    {
        _ = Directory.CreateDirectory(_temp.Path);
        string path = Path.Combine(_temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
