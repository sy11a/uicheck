using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The arguments of one dotnet test of a run: the category is checked where it goes into the filter and the name of
// the TRX, and the path of the copied nuget.config reaches MSBuild escaped.
public sealed class RunArgumentsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("A B")]
    [InlineData("A|B")]
    [InlineData("A&B")]
    [InlineData("A=B")]
    [InlineData("!A")]
    [InlineData("A~B")]
    [InlineData("(A)")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a;b")]
    [InlineData("SO301000\n")]
    [InlineData(null)]
    public void For_ACategoryThatIsNoCategory_Throws(string? category) =>
        _ = Assert.Throws<ArgumentException>(() => RunArguments.For("/c", "/r", category!, first: true));

    [Fact]
    public void For_ACategoryOfSixtyFiveCharacters_Throws() =>
        _ = Assert.Throws<ArgumentException>(() => RunArguments.For("/c", "/r", new string('A', 65), first: false));

    [Theory]
    [InlineData("SO301000")]
    [InlineData("a.b-c_d")]
    public void For_ACategory_IsTheFilterAndTheNameOfTheTrx(string category)
    {
        IReadOnlyList<string> arguments = RunArguments.For("/c", "/r", category, first: true);

        int filter = IndexOf(arguments, "--filter");
        Assert.Equal("Category=" + category, arguments[filter + 1]);
        Assert.Equal("trx;LogFileName=" + category + ".trx", arguments[IndexOf(arguments, "--logger") + 1]);
        Assert.Equal(category + ".trx", RunArguments.TrxFileName(category));
    }

    [Fact]
    public void For_ACopyPathWithMsBuildCharacters_EscapesThemInRestoreConfigFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a Unix path");
        const string Copy = "/t/a;b %c$d@e'f\"g*h?i,j/build";

        IReadOnlyList<string> arguments = RunArguments.For(Copy, "/r", "SO301000", first: true);

        Assert.Contains(
            "-p:RestoreConfigFile=/t/a%3Bb %25c%24d%40e%27f%22g%2Ah%3Fi%2Cj/build/nuget.config", arguments, StringComparer.Ordinal);

        // The project is one argument as it is: no shell, no escape.
        Assert.Equal(Copy + "/Parked.csproj", arguments[1]);
    }

    [Fact]
    public void For_TheFirstAndALaterCategory_DifferByNoBuildAndNoRestoreAtTheEnd()
    {
        IReadOnlyList<string> first = RunArguments.For("/c", "/r", "SO301000", first: true);
        IReadOnlyList<string> later = RunArguments.For("/c", "/r", "SO301000", first: false);

        Assert.Equal([.. first, "--no-build", "--no-restore"], later, StringComparer.Ordinal);
        Assert.DoesNotContain("--no-build", first, StringComparer.Ordinal);
        Assert.DoesNotContain("--no-restore", first, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("/a;b", true)]
    [InlineData("/a,b", true)]
    [InlineData("/a%b", true)]
    [InlineData("/a$b", true)]
    [InlineData("/a@b", true)]
    [InlineData("/a'b", true)]
    [InlineData("/a\"b", true)]
    [InlineData("/a b-c_d.e~f+g=h(i)[j]{k}#l!m&n*o?p", false)]
    [InlineData("", false)]
    public void HoldsMsBuildCharacter_TheSevenCharactersAndNoOther(string path, bool holds) =>
        Assert.Equal(holds, RunArguments.HoldsMsBuildCharacter(path));

    [Fact]
    public void For_AnyCategory_SwitchesOffTheSixImportsOfTheUsersMsBuildFolders()
    {
        IReadOnlyList<string> arguments = RunArguments.For("/c", "/r", "SO301000", first: true);

        Assert.Equal(
            [
                "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonProps=false",
                "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonProps=false",
                "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonTargets=false",
                "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonTargets=false",
                "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonCrossTargetingTargets=false",
                "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonCrossTargetingTargets=false",
            ],
            arguments.Where(argument => argument.StartsWith("-p:ImportUserLocations", StringComparison.Ordinal)),
            StringComparer.Ordinal);
    }

    // The hang limit of the child is the budget of the run, renewed per test by the test platform, with no dump; the
    // overload without a budget takes the default of a run.
    [Theory]
    [InlineData(30, "30s")]
    [InlineData(900, "900s")]
    [InlineData(7200, "7200s")]
    public void For_ABudget_IsTheHangLimitWithNoDump(int seconds, string limit)
    {
        IReadOnlyList<string> arguments = RunArguments.For("/c", "/r", "SO301000", first: true, seconds);

        int hang = IndexOf(arguments, "--blame-hang-timeout");
        Assert.Equal(["--blame-hang-timeout", limit, "--blame-hang-dump-type", "none"], arguments.Skip(hang).Take(4), StringComparer.Ordinal);
        Assert.Equal(IndexOf(arguments, "--results-directory") + 2, hang);
    }

    [Fact]
    public void For_NoBudget_IsTheDefaultBudget()
    {
        Assert.Equal(
            RunArguments.For("/c", "/r", "SO301000", first: false, RunExecution.DefaultTimeoutSeconds),
            RunArguments.For("/c", "/r", "SO301000", first: false),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void For_ABudgetOfNoSeconds_Throws(int seconds) =>
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => RunArguments.For("/c", "/r", "SO301000", first: true, seconds));

    private static int IndexOf(IReadOnlyList<string> arguments, string name)
    {
        for (int index = 0; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        Assert.Fail("no " + name);
        return -1;
    }
}
