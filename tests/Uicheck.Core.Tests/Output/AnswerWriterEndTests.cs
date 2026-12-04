using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Output;

// A line with an end that stays visible (the notes of the tabs): the end takes its room in the cap before the text is
// cut, follows the tail of the spill when the line spills, and the spill holds the text and the end. The line never
// passes the cap.
public sealed class AnswerWriterEndTests
{
    private const string End = "; opened tab t2 http://h.example/child";

    private static string[] Files(string directory) =>
        Directory.Exists(directory) ? [.. Directory.GetFiles(directory).Order(StringComparer.Ordinal)] : [];

    // A line that fits with its end is the text and the end, and nothing spills.
    [Fact]
    public void LineKeepingEnd_ThatFits_IsTheTextAndTheEnd()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        string text = new('x', 1000 - End.Length);

        Answer answer = writer.LineKeepingEnd(text, End, ExitCode.CheckFalse, "act");

        Assert.Equal(new Answer(text + End, ExitCode.CheckFalse), answer);
        Assert.Empty(Files(temp.Path));
    }

    // A text that fits alone but not with its end spills, and the end stays at the end of the line, after the tail.
    [Fact]
    public void LineKeepingEnd_ThatFitsOnlyWithoutItsEnd_SpillsAndKeepsTheEnd()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        string text = new('x', 1000 - End.Length + 1);

        Answer answer = writer.LineKeepingEnd(text, End, ExitCode.Ok, "act");

        string file = Assert.Single(Files(temp.Path));
        Assert.True(answer.Line.Length <= 1000, answer.Line.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.EndsWith(" … (spilled " + file + "; uicheck more 1)" + End, answer.Line, StringComparison.Ordinal);
        Assert.Equal(text + End, File.ReadAllText(file).TrimEnd('\n'));
    }

    // A long text spills: the line keeps the start of the text, then the tail of the spill, then the end, at the cap at
    // most; the spill holds the whole text and the end.
    [Fact]
    public void LineKeepingEnd_ALongText_KeepsItsStartTheTailAndTheEnd_WithinTheCap()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, session: "s1");
        string text = new('x', 20_000);

        Answer answer = writer.LineKeepingEnd(text, End, ExitCode.Ok, "tree");

        string file = Assert.Single(Files(temp.Path));
        Assert.Equal("0001-tree.txt", Path.GetFileName(file));
        Assert.InRange(answer.Line.Length, 7000, 8000);
        Assert.StartsWith(new string('x', 7000), answer.Line, StringComparison.Ordinal);
        Assert.EndsWith(" … (spilled " + file + "; uicheck more 1 --session s1)" + End, answer.Line, StringComparison.Ordinal);
        Assert.Equal(text + End, File.ReadAllText(file).TrimEnd('\n'));
    }

    // The end is one line too: a newline in it shows as a paragraph mark.
    [Fact]
    public void LineKeepingEnd_TheEnd_IsOneLine()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path);

        Answer answer = writer.LineKeepingEnd("a", "; b\nc", ExitCode.Ok, "act");

        Assert.Equal("a; b ¶ c", answer.Line);
    }

    // An end longer than the cap is cut after the tail of the spill: the line still never passes the cap.
    [Fact]
    public void LineKeepingEnd_AnEndLongerThanTheCap_IsCutAndTheLineKeepsTheCap()
    {
        using TempDirectory temp = new();
        AnswerWriter writer = new(temp.Path, cap: 1000);
        string end = "; " + new string('n', 3000);

        Answer answer = writer.LineKeepingEnd("short", end, ExitCode.Ok, "act");

        string file = Assert.Single(Files(temp.Path));
        Assert.Equal(1000, answer.Line.Length);
        Assert.StartsWith(" … (spilled " + file + "; uicheck more 1); nnn", answer.Line, StringComparison.Ordinal);
        Assert.Equal("short" + end, File.ReadAllText(file).TrimEnd('\n'));
    }

    // An empty end is the line the writer writes without one: short, and spilled.
    [Theory]
    [InlineData(10)]
    [InlineData(5000)]
    public void LineKeepingEnd_WithAnEmptyEnd_IsLine(int length)
    {
        using TempDirectory plain = new();
        using TempDirectory ended = new();
        string text = new('y', length);

        Answer line = new AnswerWriter(plain.Path, cap: 1000).Line(text, ExitCode.Ok, "get");
        Answer kept = new AnswerWriter(ended.Path, cap: 1000).LineKeepingEnd(text, string.Empty, ExitCode.Ok, "get");

        Assert.Equal(line.Line.Replace(plain.Path, ended.Path, StringComparison.Ordinal), kept.Line);
        Assert.Equal(
            Files(plain.Path).Select(file => File.ReadAllText(file)),
            Files(ended.Path).Select(file => File.ReadAllText(file)),
            StringComparer.Ordinal);
    }
}
