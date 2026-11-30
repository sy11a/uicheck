using System.Globalization;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Output;

// The list under a head the caller gives, and the session the hint of a spill names.
public sealed class AnswerWriterItemsTests
{
    // A character outside the basic plane: two halves of a pair of surrogates.
    private const string Pair = "\U0001F600";

    private static List<string> Items(int count) =>
        [.. Enumerable.Range(1, count).Select(i => "item" + i.ToString(CultureInfo.InvariantCulture))];

    private static string File1(TempDirectory temp, string command) => Path.Combine(temp.Path, "0001-" + command + ".txt");

    [Fact]
    public void Items_NoItems_IsTheHeadAlone()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.Items("run", "0 tests here", [], ExitCode.CheckFalse);

        Assert.Equal("0 tests here", answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
        Assert.False(Directory.Exists(temp.Path));
    }

    [Fact]
    public void Items_UpToTopItems_FollowTheHead()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.Items("run", "my head", ["a", "b"]);

        Assert.Equal("my head: a; b", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
    }

    [Fact]
    public void Items_AboveTopItems_SpillWithoutASession()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.Items("run", "head", Items(11));

        Assert.Equal(
            "head: " + string.Join("; ", Items(10)) + "; +1 more: " + File1(temp, "run") + ", uicheck more 1 --from 10",
            answer.Line);
        Assert.Equal(string.Join('\n', Items(11)), File.ReadAllText(File1(temp, "run")).TrimEnd('\n'));
    }

    [Fact]
    public void Items_AboveTopItems_SpillWithTheSession()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, session: "run");

        Answer answer = writer.Items("run", "head", Items(11));

        Assert.EndsWith("; +1 more: " + File1(temp, "run") + ", uicheck more 1 --session run --from 10", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void List_WithTheSession_NamesItInTheHint()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, session: "s1");

        Answer answer = writer.List("tree", "nodes", Items(12));

        Assert.Equal(
            "12 nodes: " + string.Join("; ", Items(10)) + "; +2 more: " + File1(temp, "tree") + ", uicheck more 1 --session s1 --from 10",
            answer.Line);
    }

    [Fact]
    public void List_IsItemsWithTheCountAsHead()
    {
        using TempDirectory first = new();
        using TempDirectory second = new();

        Answer list = new AnswerWriter(first.Path).List("tree", "nodes", Items(15));
        Answer items = new AnswerWriter(second.Path).Items("tree", "15 nodes", Items(15));

        Assert.Equal(list.Line.Replace(first.Path, "<d>", StringComparison.Ordinal), items.Line.Replace(second.Path, "<d>", StringComparison.Ordinal));
    }

    [Fact]
    public void Line_WithTheSession_NamesItInTheSpill()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 500, session: "run");

        Answer answer = writer.Line(new string('x', 2000), command: "run");

        Assert.EndsWith(" … (spilled " + File1(temp, "run") + "; uicheck more 1 --session run)", answer.Line, StringComparison.Ordinal);
        Assert.True(answer.Line.Length <= 500);
    }

    [Fact]
    public void Items_AHeadOverTheCap_StillKeepsTheCap()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.Items("run", new string('h', 1200), Items(11));

        Assert.True(answer.Line.Length <= 1000, answer.Line.Length.ToString(CultureInfo.InvariantCulture));
    }

    // The cut of a head over the cap falls at cap - 1, inside the pair: the pair goes whole, the mark follows.
    [Fact]
    public void Items_AHeadOverTheCapEndingInsideAPair_IsCutBetweenCodePoints()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.Items("run", new string('h', 998) + Pair + "tail", Items(2), ExitCode.CheckFalse);

        Assert.Equal(new string('h', 998) + "…", answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
    }

    [Fact]
    public void Items_AHeadOverTheCapEndingBeforeAPair_KeepsTheCap()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.Items("run", new string('h', 999) + Pair + "tail", Items(2));

        Assert.Equal(new string('h', 999) + "…", answer.Line);
        Assert.Equal(1000, answer.Line.Length);
    }

    [Fact]
    public void Items_AHeadOverTheCapWithManyItems_IsCutAndKeepsTheCap()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.Items("run", new string('h', 998) + Pair + "tail", Items(11));

        Assert.Equal(new string('h', 998) + "…", answer.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Items_AHeadExactlyAtTheCap_IsKeptWhole(bool endsInAPair)
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        string head = endsInAPair ? new string('h', 998) + Pair : new string('h', 1000);

        Answer answer = writer.Items("run", head, Items(2));

        Assert.Equal(head, answer.Line);
    }

    [Fact]
    public void Items_AHeadUnderTheCapWithAPair_IsKeptWhole()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.Items("run", "h" + Pair, ["a", "b"]);

        Assert.Equal("h" + Pair + ": a; b", answer.Line);
    }

    [Fact]
    public void List_AHeadUnderTheCap_IsUnchanged()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);

        Answer answer = writer.List("tree", "nodes", Items(3), ExitCode.CheckFalse);

        Assert.Equal("3 nodes: item1; item2; item3", answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
    }
}
