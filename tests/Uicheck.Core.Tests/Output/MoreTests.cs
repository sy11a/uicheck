using System.Globalization;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Output;

public sealed class MoreTests
{
    private static List<string> Items(int count, int length = 0) =>
        [.. Enumerable.Range(1, count).Select(i => "item" + i.ToString(CultureInfo.InvariantCulture) + new string('x', length))];

    // Prepares spill number 1 holding the items, through the writer.
    private static void Spill(string directory, IReadOnlyList<string> items, int cap = 8000) =>
        _ = new AnswerWriter(directory, cap).List("tree", "nodes", items);

    [Fact]
    public void Read_FirstPage_ReturnsAllLinesWithHeader()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(12));

        Answer answer = More.Read(temp.Path, 1, 0);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal("1 lines 0-11 of 12: " + string.Join("; ", Items(12)), answer.Line);
    }

    [Fact]
    public void Read_FromInTheMiddle_ReturnsTheTake()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(12));

        Answer answer = More.Read(temp.Path, 1, 5, take: 3);

        Assert.Equal("1 lines 5-7 of 12: item6; item7; item8", answer.Line);
    }

    [Fact]
    public void Read_DefaultTake_IsFiftyLines()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(120));

        Answer answer = More.Read(temp.Path, 1, 0);

        Assert.StartsWith("1 lines 0-49 of 120: item1; ", answer.Line, StringComparison.Ordinal);
        Assert.EndsWith("; item50", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_FromPastTheEnd_SaysNoneAfterTotal()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(12));

        Answer answer = More.Read(temp.Path, 1, 99);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal("1 lines: none after 12", answer.Line);
    }

    [Fact]
    public void Read_MissingSequence_IsUnavailable()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(12));

        Answer answer = More.Read(temp.Path, 9, 0);

        Assert.Equal(ExitCode.Unavailable, answer.Code);
        Assert.Equal("no output 9", answer.Line);
    }

    [Fact]
    public void Read_MissingDirectory_IsUnavailable()
    {
        using TempDirectory temp = new();

        Answer answer = More.Read(temp.Path, 1, 0);

        Assert.Equal(ExitCode.Unavailable, answer.Code);
        Assert.Equal("no output 1", answer.Line);
    }

    [Fact]
    public void Read_LongLines_KeepTheCap()
    {
        using TempDirectory temp = new();
        Spill(temp.Path, Items(100, length: 500), cap: 100000);

        Answer answer = More.Read(temp.Path, 1, 0, cap: 1000);

        Assert.True(answer.Line.Length <= 1000);
        Assert.StartsWith("1 lines 0-49 of 100: item1", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_GeneratedInputs_NeverExceedTheCap()
    {
        Lcg random = new(7);
        using TempDirectory temp = new();
        Spill(temp.Path, Items(300, length: 700), cap: 100000);

        for (int round = 0; round < 200; round++)
        {
            int cap = random.Next(300, 4000);

            Answer answer = More.Read(temp.Path, 1, random.Next(0, 400), cap, random.Next(1, 100));

            Assert.True(answer.Line.Length <= cap, string.Create(CultureInfo.InvariantCulture, $"round {round}: {answer.Line.Length} > {cap}"));
        }
    }
}
