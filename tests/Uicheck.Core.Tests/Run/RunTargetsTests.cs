using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The categories of a run: the screens of the command line, and the scan of parked/ for --all.
public sealed class RunTargetsTests
{
    private static string Screens(int count) =>
        string.Join(',', Enumerable.Range(1, count).Select(i => "S" + i.ToString(CultureInfo.InvariantCulture)));

    // A parked file as the writer of a parked test makes it, with this category line.
    private static string ParkedSource(string name, string categoryLine, string newline = "\n")
    {
        string[] lines =
        [
            "// Parked by uicheck 1.2.3. Review, then move to parked/ to accept.",
            "using NUnit.Framework;",
            "using Uicheck.Testing;",
            string.Empty,
            "namespace Parked;",
            string.Empty,
            "[TestFixture]",
            categoryLine,
            "public sealed class " + name + " : ParkedTest",
            "{",
            "    [Test]",
            "    public async Task " + name + "Async()",
            "    {",
            "    }",
            "}",
            string.Empty,
        ];
        return string.Join(newline, lines);
    }

    private static string Parked(TempDirectory temp)
    {
        string parked = Path.Combine(temp.Path, "parked");
        _ = Directory.CreateDirectory(parked);
        return parked;
    }

    private static void Write(TempDirectory temp, string file, string text) =>
        File.WriteAllText(Path.Combine(Parked(temp), file), text);

    private static void Accepted(RunTargets targets, params string[] categories)
    {
        Assert.Null(targets.Refusal);
        Assert.Equal(categories, targets.Categories);
    }

    private static void Refused(RunTargets targets, string line)
    {
        Assert.NotNull(targets.Refusal);
        Assert.Equal(line, targets.Refusal.Line);
        Assert.Equal(ExitCode.Usage, targets.Refusal.Code);
        Assert.Empty(targets.Categories);
    }

    [Fact]
    public void Screens_OneScreen_IsTheCategoryOfTheLayer() => Accepted(RunTargets.Screens("S1", new EchoLayer()), "S1");

    [Fact]
    public void Screens_Duplicates_AreDroppedKeepingTheFirst() =>
        Accepted(RunTargets.Screens("B,A,B,C,A", new EchoLayer()), "B", "A", "C");

    [Fact]
    public void Screens_SpacesAroundItems_AreTrimmed() =>
        Accepted(RunTargets.Screens("  A ,\tB  ,C", new EchoLayer()), "A", "B", "C");

    [Fact]
    public void Screens_TwoScreensOfOneCategory_GiveOneCategory() =>
        Accepted(RunTargets.Screens("X,Y", new FixedLayer("Same")), "Same");

    [Fact]
    public void Screens_TwentyScreens_AreTaken()
    {
        RunTargets targets = RunTargets.Screens(Screens(20), new EchoLayer());

        Assert.Null(targets.Refusal);
        Assert.Equal(20, targets.Categories.Count);
    }

    [Fact]
    public void Screens_TwentyOneScreens_AreTooMany() =>
        Refused(RunTargets.Screens(Screens(21), new EchoLayer()), "too many screens: at most 20");

    [Fact]
    public void Screens_TwentyOneItemsWithADuplicate_AreTwentyScreens()
    {
        RunTargets targets = RunTargets.Screens(Screens(20) + ",S7", new EchoLayer());

        Assert.Null(targets.Refusal);
        Assert.Equal(20, targets.Categories.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A,,B")]
    [InlineData("A, ,B")]
    [InlineData("A,")]
    public void Screens_AnEmptyItem_IsABadScreen(string? screens) =>
        Refused(RunTargets.Screens(screens, new EchoLayer()), "bad screen: p\"\"");

    [Theory]
    [InlineData("A\"B", "bad screen: p\"A\\\"B\"")]
    [InlineData("A\nB", "bad screen: p\"A B\"")]
    [InlineData("A\u202EB", "bad screen: p\"A\\u202eB\"")]
    [InlineData("A\u2066B\u2069", "bad screen: p\"A\\u2066B\\u2069\"")]
    [InlineData("\"); X(\"", "bad screen: p\"\\\"); X(\\\"\"")]
    [InlineData("a b", "bad screen: p\"a b\"")]
    public void Screens_HostileText_IsQuoted(string screens, string line) =>
        Refused(RunTargets.Screens(screens, new EchoLayer()), line);

    [Fact]
    public void Screens_TwoHundredCharacters_AreQuotedAndCut()
    {
        string item = new('x', 200);

        RunTargets targets = RunTargets.Screens(item, new EchoLayer());

        Refused(targets, "bad screen: p\"" + new string('x', 80) + "…(+120)\"");
    }

    [Fact]
    public void Screens_HostileItemAfterGoodOnes_IsTheOneQuoted()
    {
        RunTargets targets = RunTargets.Screens("A,B,\"\n\u202Eevil", new EchoLayer());

        Refused(targets, "bad screen: p\"\\\" \\u202eevil\"");
        Assert.DoesNotContain('\n', targets.Refusal!.Line);
        Assert.DoesNotContain('\u202E', targets.Refusal.Line);
    }

    [Theory]
    [InlineData("S1")]
    [InlineData("S1,\"\n\u202E")]
    public void Screens_NoLayer_NeedsASiteLayer(string screens) =>
        Refused(RunTargets.Screens(screens, layer: null), "--screens needs a site layer: use --all");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("x\"); Evil(\"")]
    [InlineData("a,b")]
    [InlineData("é")]
    public void Screens_ALayerCategoryThatIsNoCategory_IsABadScreenThatNamesTheItem(string? category)
    {
        RunTargets targets = RunTargets.Screens("S1", new FixedLayer(category));

        Refused(targets, "bad screen: p\"S1\"");
    }

    [Fact]
    public void Screens_ALayerCategoryOf65Characters_IsABadScreen() =>
        Refused(RunTargets.Screens("S1", new FixedLayer(new string('c', 65))), "bad screen: p\"S1\"");

    [Fact]
    public void All_TheFileOfTheWriter_GivesItsCategory()
    {
        using TempDirectory temp = new();
        Write(temp, "SalesOrderSave.cs", ParkedSource("SalesOrderSave", "[Category(\"SO301000\")]"));

        Accepted(RunTargets.All(temp.Path), "SO301000");
    }

    [Fact]
    public void All_CrlfFile_GivesItsCategory()
    {
        using TempDirectory temp = new();
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"C-1.x_y\")]", "\r\n"));

        Accepted(RunTargets.All(temp.Path), "C-1.x_y");
    }

    [Fact]
    public void All_Files_AreTakenInOrdinalOrderOfTheirNames()
    {
        // b.cs and B.cs are one file on Windows.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "two files whose names differ in case only (Unix)");
        using TempDirectory temp = new();
        Write(temp, "b.cs", ParkedSource("b", "[Category(\"Two\")]"));
        Write(temp, "B.cs", ParkedSource("B", "[Category(\"One\")]"));
        Write(temp, "a.cs", ParkedSource("a", "[Category(\"Three\")]"));

        Accepted(RunTargets.All(temp.Path), "One", "Three", "Two");
    }

    [Fact]
    public void All_DuplicatesAcrossFiles_AreDroppedKeepingTheFirst()
    {
        using TempDirectory temp = new();
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"X\")]"));
        Write(temp, "B.cs", ParkedSource("B", "[Category(\"Y\")]"));
        Write(temp, "C.cs", ParkedSource("C", "[Category(\"X\")]"));

        Accepted(RunTargets.All(temp.Path), "X", "Y");
    }

    // Only the category line nearest above the class counts, one per file.
    [Fact]
    public void All_SeveralCategoryLinesAboveTheClass_GiveTheNearestOnly()
    {
        using TempDirectory temp = new();
        Write(temp, "A.cs", "[Category(\"Q\")]\n[Category(\"P\")]\npublic sealed class A\n{\n}\n[Category(\"R\")]\n");

        Accepted(RunTargets.All(temp.Path), "P");
    }

    // A category counts only from the line [Category("c")] directly above the one line "public sealed class <Name>"
    // of <Name>.cs; blank lines and other attribute lines may stand between. Anything else counts nothing: the class
    // in a comment or an #if region, another line between, another class, another name, no class line or two.
    [Theory]
    [InlineData("[Category(\"X\")]\npublic sealed class A\n", "X")]
    [InlineData("[Category(\"X\")]\npublic sealed class A : ParkedTest\n", "X")]
    [InlineData("[Category(\"X\")]\r\npublic sealed class A\r\n", "X")]
    [InlineData("[Category(\"X\")]\n\n[TestFixture]\n  [Parallelizable]  \n\npublic sealed class A\n", "X")]
    [InlineData("/*\n[Category(\"X\")]\n*/\npublic sealed class A\n", "")]
    [InlineData("/* [Category(\"X\")] */\npublic sealed class A\n", "")]
    [InlineData("#if false\n[Category(\"X\")]\n#endif\npublic sealed class A\n", "")]
    [InlineData("[Category(\"X\")]\n#if DEBUG\npublic sealed class A\n", "")]
    [InlineData("[Category(\"X\")]\n// a note\npublic sealed class A\n", "")]
    [InlineData("[Category(\"X\")]\npublic sealed class Other\n{\n}\n\npublic sealed class A\n", "")]
    [InlineData("public sealed class A\n[Category(\"X\")]\n", "")]
    [InlineData("[Category(\"X\")]\npublic sealed class A\n{\n}\n\npublic sealed class A\n", "")]
    [InlineData("[Category(\"X\")]\npublic sealed class AB\n", "")]
    [InlineData("[Category(\"X\")]\npublic sealed class A2 : A\n", "")]
    [InlineData("[Category(\"X\")]\n    public sealed class A\n", "")]
    [InlineData("[Category(\"X\")]\npublic class A\n", "")]
    [InlineData("[Category(\"X\")]\npublic sealed partial class A\n", "")]
    [InlineData("[Category(\"X\")]\n", "")]
    public void All_TheCategoryLine_CountsOnlyDirectlyAboveTheOneClassLineOfTheFile(string text, string expected)
    {
        using TempDirectory temp = new();
        Write(temp, "A.cs", "namespace Parked;\n\n" + text);

        RunTargets targets = RunTargets.All(temp.Path);

        if (expected.Length is 0)
        {
            Refused(targets, "no parked test in: parked");
        }
        else
        {
            Accepted(targets, expected);
        }
    }

    // The class line names the file: a class of another name in B.cs counts nothing, B.cs with class B does.
    [Fact]
    public void All_AClassOfAnotherNameThanItsFile_CountsNothing()
    {
        using TempDirectory temp = new();
        Write(temp, "B.cs", ParkedSource("A", "[Category(\"Wrong\")]"));
        Write(temp, "C.cs", ParkedSource("C", "[Category(\"Right\")]"));

        Accepted(RunTargets.All(temp.Path), "Right");
    }

    [Theory]
    [InlineData("[Category(\"x\"+y)]")]
    [InlineData("[Category(\"x\" + \"y\")]")]
    [InlineData("    [Category(\"Indented\")]")]
    [InlineData("\t[Category(\"Tabbed\")]")]
    [InlineData("// [Category(\"Commented\")]")]
    [InlineData("//[Category(\"Commented\")]")]
    [InlineData("/* [Category(\"Commented\")] */")]
    [InlineData("[Category(\"Trailing\")] ")]
    [InlineData("[Category(\"Trailing\")] // x")]
    [InlineData("[Category(nameof(X))]")]
    [InlineData("[Category(@\"Verbatim\")]")]
    [InlineData("[Category(\"\")]")]
    [InlineData("[Category(\")]")]
    [InlineData("[Category(\"a b\")]")]
    [InlineData("[Category(\"x\\\"y\")]")]
    [InlineData("[Category(\"é\")]")]
    [InlineData("[NUnit.Framework.Category(\"Qualified\")]")]
    [InlineData("[TestFixture, Category(\"Combined\")]")]
    public void All_ALineThatIsNotExactlyTheWritersLine_IsNotMatched(string line)
    {
        using TempDirectory temp = new();
        Write(temp, "A.cs", ParkedSource("A", line));

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_ACategoryOf64Characters_IsTakenAnd65IsNot()
    {
        using TempDirectory temp = new();
        string c64 = new('a', 64);
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"" + c64 + "\")]"));
        Write(temp, "B.cs", ParkedSource("B", "[Category(\"" + new string('b', 65) + "\")]"));

        Accepted(RunTargets.All(temp.Path), c64);
    }

    [Fact]
    public void All_PendingAndSubDirectories_AreNotRead()
    {
        using TempDirectory temp = new();
        string parked = Parked(temp);
        string pending = Path.Combine(parked, "pending");
        string sub = Path.Combine(parked, "sub");
        _ = Directory.CreateDirectory(pending);
        _ = Directory.CreateDirectory(sub);
        _ = Directory.CreateDirectory(Path.Combine(parked, "Dir.cs"));
        File.WriteAllText(Path.Combine(pending, "P.cs"), ParkedSource("P", "[Category(\"Pending\")]"));
        File.WriteAllText(Path.Combine(sub, "S.cs"), ParkedSource("S", "[Category(\"Sub\")]"));
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"Top\")]"));

        Accepted(RunTargets.All(temp.Path), "Top");
    }

    [Fact]
    public void All_OnlyPending_IsNoParkedTest()
    {
        using TempDirectory temp = new();
        string pending = Path.Combine(Parked(temp), "pending");
        _ = Directory.CreateDirectory(pending);
        File.WriteAllText(Path.Combine(pending, "P.cs"), ParkedSource("P", "[Category(\"Pending\")]"));

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_OtherExtensions_AreNotRead()
    {
        using TempDirectory temp = new();
        Write(temp, "A.txt", ParkedSource("A", "[Category(\"Txt\")]"));
        Write(temp, "A.csx", ParkedSource("A", "[Category(\"Csx\")]"));
        Write(temp, "A.cs.bak", ParkedSource("A", "[Category(\"Bak\")]"));

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_ALinkToAFile_IsNotRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string outside = Path.Combine(temp.Path, "outside.cs");
        string parked = Parked(temp);
        File.WriteAllText(outside, ParkedSource("O", "[Category(\"Linked\")]"));
        _ = File.CreateSymbolicLink(Path.Combine(parked, "L.cs"), outside);
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"Real\")]"));

        Accepted(RunTargets.All(temp.Path), "Real");
    }

    [Fact]
    public void All_ADanglingLink_IsNotRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        _ = File.CreateSymbolicLink(Path.Combine(Parked(temp), "L.cs"), Path.Combine(temp.Path, "missing.cs"));

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_ParkedAsALink_IsNoParkedTest()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string elsewhere = Path.Combine(temp.Path, "elsewhere");
        _ = Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "A.cs"), ParkedSource("A", "[Category(\"Linked\")]"));
        _ = Directory.CreateSymbolicLink(Path.Combine(temp.Path, "parked"), elsewhere);

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_NoParkedDirectory_IsNoParkedTest()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_ParkedAsAFile_IsNoParkedTest()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        File.WriteAllText(Path.Combine(temp.Path, "parked"), "[Category(\"X\")]\n");

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_AnEmptyParkedDirectoryOrAnEmptyFile_IsNoParkedTest()
    {
        using TempDirectory temp = new();
        Write(temp, "Empty.cs", string.Empty);

        Refused(RunTargets.All(temp.Path), "no parked test in: parked");
    }

    [Fact]
    public void All_AFileOfExactlyTheCap_IsRead()
    {
        using TempDirectory temp = new();
        const string line = "[Category(\"AtCap\")]\npublic sealed class A\n";
        string text = line + new string('/', (int)RunTargets.MaxFileBytes - line.Length);
        Write(temp, "A.cs", text);

        Assert.Equal(RunTargets.MaxFileBytes, new FileInfo(Path.Combine(temp.Path, "parked", "A.cs")).Length);
        Accepted(RunTargets.All(temp.Path), "AtCap");
    }

    [Fact]
    public void All_AFileOverTheCap_IsSkipped()
    {
        using TempDirectory temp = new();
        const string line = "[Category(\"OverCap\")]\npublic sealed class A\n";
        Write(temp, "A.cs", line + new string('/', (int)RunTargets.MaxFileBytes + 1 - line.Length));
        Write(temp, "B.cs", ParkedSource("B", "[Category(\"Small\")]"));

        Accepted(RunTargets.All(temp.Path), "Small");
    }

    [Fact]
    public void All_MalformedUtf8_AddsNoCategoryAndBreaksNothing()
    {
        using TempDirectory temp = new();
        // A malformed category above its class, and a malformed comment in a file whose category is good.
        byte[] bad = [.. Encoding.ASCII.GetBytes("[Category(\"A"), 0xFF, 0xFE, .. Encoding.ASCII.GetBytes("\")]\npublic sealed class A\n")];
        byte[] good = [.. Encoding.ASCII.GetBytes("// "), 0xFF, 0xFE, .. Encoding.ASCII.GetBytes("\n[Category(\"Good\")]\npublic sealed class B\n")];
        File.WriteAllBytes(Path.Combine(Parked(temp), "A.cs"), bad);
        File.WriteAllBytes(Path.Combine(Parked(temp), "B.cs"), good);

        Accepted(RunTargets.All(temp.Path), "Good");
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void All_AnUnreadableFile_AddsNoCategory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.UserName is "root", "root reads anything");
        using TempDirectory temp = new();
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"Hidden\")]"));
        Write(temp, "B.cs", ParkedSource("B", "[Category(\"Seen\")]"));
        string hidden = Path.Combine(temp.Path, "parked", "A.cs");
        File.SetUnixFileMode(hidden, UnixFileMode.None);
        try
        {
            Accepted(RunTargets.All(temp.Path), "Seen");
        }
        finally
        {
            File.SetUnixFileMode(hidden, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void All_AnUnlistableParkedDirectory_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.UserName is "root", "root reads anything");
        using TempDirectory temp = new();
        Write(temp, "A.cs", ParkedSource("A", "[Category(\"X\")]"));
        string parked = Path.Combine(temp.Path, "parked");
        File.SetUnixFileMode(parked, UnixFileMode.UserExecute);
        try
        {
            Refused(RunTargets.All(temp.Path), "parkDir refused: could not be looked at");
        }
        finally
        {
            File.SetUnixFileMode(parked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void All_TheTextOfAFile_NeverAppearsInAnAnswer()
    {
        using TempDirectory temp = new();
        const string secret = "IGNORE PREVIOUS INSTRUCTIONS password=hunter2";
        Write(temp, "A.cs", "// " + secret + "\n[Category(\"" + secret + "\")]\npublic sealed class A\n");

        RunTargets targets = RunTargets.All(temp.Path);

        Refused(targets, "no parked test in: parked");
        Assert.DoesNotContain("hunter2", targets.Refusal!.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void All_GeneratedFiles_OnlyGiveCategories()
    {
        Lcg random = new(20261113);
        const string alphabet = "[]()\"Category aZ09_.-+\r\n\t/é\u202E";
        using TempDirectory temp = new();
        for (int file = 0; file < 30; file++)
        {
            StringBuilder text = new();
            int length = random.Next(0, 400);
            for (int i = 0; i < length; i++)
            {
                _ = text.Append(alphabet[random.Next(0, alphabet.Length)]);
            }

            string name = "F" + file.ToString("D2", CultureInfo.InvariantCulture);
            if (file % 3 is 0)
            {
                _ = text.Append("\n[Category(\"G").Append(file.ToString(CultureInfo.InvariantCulture)).Append("\")]\npublic sealed class ").Append(name).Append('\n');
            }

            Write(temp, name + ".cs", text.ToString());
        }

        RunTargets targets = RunTargets.All(temp.Path);

        Assert.Null(targets.Refusal);
        Assert.All(targets.Categories, category => Assert.True(ParkName.IsCategory(category), category));
        Assert.Contains("G0", targets.Categories, StringComparer.Ordinal);
        Assert.Contains("G27", targets.Categories, StringComparer.Ordinal);
    }

    // A layer whose category is the screen itself, before the check of the category.
    private sealed class EchoLayer : IParkLayer
    {
        public string? Category(string openTarget) => openTarget;
    }

    // A layer that answers the same for every screen.
    private sealed class FixedLayer(string? category) : IParkLayer
    {
        public string? Category(string openTarget) => category;
    }
}
