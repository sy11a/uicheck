using System.Globalization;
using System.Text;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Output;

public sealed class AnswerWriterTests
{
    private static string[] Files(string directory) =>
        Directory.Exists(directory) ? [.. Directory.GetFiles(directory).Order(StringComparer.Ordinal)] : [];

    // The file names of a directory, joined: a stable text to compare.
    private static string Names(string directory) =>
        string.Join(',', Files(directory).Select(file => Path.GetFileName(file)));

    private static List<string> Items(int count, int length = 0) =>
        [.. Enumerable.Range(1, count).Select(i => "item" + i.ToString(CultureInfo.InvariantCulture) + new string('x', length))];

    private static bool IsSafeName(string name)
    {
        return name.StartsWith("0001-", StringComparison.Ordinal)
            && name.EndsWith(".txt", StringComparison.Ordinal)
            && name.Length > "0001-.txt".Length
            && name[5..^4].All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
    }

    [Fact]
    public void Line_ShortText_ReturnsItUnchangedWithoutSpill()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.Line("hello");

        Assert.Equal("hello", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Empty(Files(temp.Path));
    }

    [Fact]
    public void Line_CarriesTheExitCode()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Assert.Equal(ExitCode.CheckFalse, writer.Line("no", ExitCode.CheckFalse).Code);
    }

    [Fact]
    public void Line_Newlines_BecomeParagraphSigns()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.Line("a\nb");

        Assert.Equal("a ¶ b", answer.Line);
        Assert.DoesNotContain('\n', answer.Line);
    }

    [Fact]
    public void Line_AboveTheCap_SpillsFullTextAndPointsToIt()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        string text = new('x', 5000);

        Answer answer = writer.Line(text, command: "find");

        string file = Assert.Single(Files(temp.Path));
        Assert.Equal("0001-find.txt", Path.GetFileName(file));
        Assert.Equal(text, File.ReadAllText(file).TrimEnd('\n'));
        Assert.True(answer.Line.Length <= 1000);
        Assert.StartsWith(new string('x', 800), answer.Line, StringComparison.Ordinal);
        Assert.Contains(file, answer.Line, StringComparison.Ordinal);
        Assert.Contains("uicheck more 1", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_Spills_IncrementTheSequence()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 500);

        _ = writer.Line(new string('a', 2000), command: "one");
        Answer second = writer.Line(new string('b', 2000), command: "two");

        Assert.Equal("0001-one.txt,0002-two.txt", Names(temp.Path));
        Assert.Contains("uicheck more 2", second.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_NewWriterOnSameDirectory_ContinuesAfterExistingFiles()
    {
        using TempDirectory temp = new();
        AnswerWriter first = new(temp.Path, cap: 500);
        _ = first.Line(new string('a', 2000), command: "one");
        _ = first.Line(new string('a', 2000), command: "two");

        AnswerWriter second = new(temp.Path, cap: 500);
        Answer answer = second.Line(new string('c', 2000), command: "three");

        Assert.Equal("0001-one.txt,0002-two.txt,0003-three.txt", Names(temp.Path));
        Assert.Contains("uicheck more 3", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_ExistingFileWithHigherNumber_IsSkippedPast()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        File.WriteAllText(Path.Combine(temp.Path, "0007-old.txt"), "old");
        AnswerWriter writer = new(temp.Path, cap: 500);

        _ = writer.Line(new string('a', 2000), command: "new");

        Assert.Equal("0007-old.txt,0008-new.txt", Names(temp.Path));
    }

    [Theory]
    [InlineData("Find Item")]
    [InlineData("a/b\\c")]
    [InlineData("../../evil")]
    [InlineData("naïve*?")]
    public void Line_Command_IsSanitisedIntoTheFileName(string command)
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 500);

        _ = writer.Line(new string('a', 2000), command: command);

        string file = Assert.Single(Files(temp.Path));
        Assert.True(IsSafeName(Path.GetFileName(file)), Path.GetFileName(file));
        Assert.Equal(Path.GetFullPath(temp.Path), Path.GetDirectoryName(Path.GetFullPath(file)));
    }

    [Fact]
    public void Line_Spill_HasNoBomAndUnixLineEnds()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 500);

        _ = writer.Line("é" + new string('a', 1000) + "\r\nsecond\nthird", command: "x");

        byte[] bytes = File.ReadAllBytes(Assert.Single(Files(temp.Path)));
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Contains("é", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void List_NoItems_GivesCountAndNoun()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.List("tree", "nodes", []);

        Assert.Equal("0 nodes", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Empty(Files(temp.Path));
    }

    [Fact]
    public void List_UpToTopItems_ListsAllWithoutSpill()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.List("tree", "nodes", Items(10));

        Assert.StartsWith("10 nodes: item1; item2;", answer.Line, StringComparison.Ordinal);
        Assert.EndsWith("; item10", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("more", answer.Line, StringComparison.Ordinal);
        Assert.Empty(Files(temp.Path));
    }

    [Fact]
    public void List_AboveTopItems_ShowsTopAndSpillsAll()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.List("tree", "nodes", Items(12));

        string file = Assert.Single(Files(temp.Path));
        Assert.Equal("0001-tree.txt", Path.GetFileName(file));
        string expected = "12 nodes: item1; item2; item3; item4; item5; item6; item7; item8; item9; item10; "
            + "+2 more: " + file + ", uicheck more 1 --from 10";
        Assert.Equal(expected, answer.Line);
        Assert.Equal(string.Join('\n', Items(12)), File.ReadAllText(file).TrimEnd('\n'));
    }

    [Fact]
    public void List_CustomTopItems_IsHonoured()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, topItems: 2);

        Answer answer = writer.List("tree", "nodes", Items(5));

        Assert.StartsWith("5 nodes: item1; item2; +3 more: ", answer.Line, StringComparison.Ordinal);
        Assert.EndsWith("uicheck more 1 --from 2", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void List_HugeItems_KeepTheCapTheCountAndTheHint()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 8000);

        Answer answer = writer.List("tree", "nodes", Items(20, length: 5000));

        string file = Assert.Single(Files(temp.Path));
        Assert.True(answer.Line.Length <= 8000);
        Assert.StartsWith("20 nodes", answer.Line, StringComparison.Ordinal);
        Assert.Contains(file, answer.Line, StringComparison.Ordinal);
        Assert.EndsWith("uicheck more 1 --from 10", answer.Line, StringComparison.Ordinal);
        Assert.Equal(20, File.ReadAllText(file).TrimEnd('\n').Split('\n').Length);
    }

    [Fact]
    public void Line_GeneratedInputs_NeverExceedTheCap()
    {
        Lcg random = new(20260611);
        const string alphabet = "abc XYZ\n\r\t\"\\é¶…0123456789";
        using TempDirectory temp = new();

        for (int round = 0; round < 200; round++)
        {
            int cap = random.Next(400, 3000);
            AnswerWriter writer = new(Path.Combine(temp.Path, round.ToString(CultureInfo.InvariantCulture)), cap);

            StringBuilder text = new();
            int length = random.Next(0, 12000);
            for (int i = 0; i < length; i++)
            {
                _ = text.Append(alphabet[random.Next(0, alphabet.Length)]);
            }

            Answer line = writer.Line(text.ToString(), command: "gen");
            Assert.True(line.Line.Length <= cap, string.Create(CultureInfo.InvariantCulture, $"round {round}: line {line.Line.Length} > cap {cap}"));
            Assert.DoesNotContain('\n', line.Line);

            List<string> items = [.. Enumerable.Range(0, random.Next(0, 40)).Select(_ => new string('i', random.Next(0, 1500)))];
            Answer list = writer.List("gen", "things", items);
            Assert.True(list.Line.Length <= cap, string.Create(CultureInfo.InvariantCulture, $"round {round}: list {list.Line.Length} > cap {cap}"));
            Assert.StartsWith(items.Count.ToString(CultureInfo.InvariantCulture) + " things", list.Line, StringComparison.Ordinal);
        }
    }
}
