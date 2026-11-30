using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// No false pass, with a fake runner: a category's results count only when they match its parked classes one to one
// (one result per class, by the name of its file; no result of another class, none without a class name, no second
// one) and the exit code is 0 or a failed test explains it; else the run is incomplete (exit 3). The TRX of a category is deleted
// before its start, so a file of its name from before is never read as its results.
public sealed class RunExecutionCompletenessTests : IDisposable
{
    private readonly RunWorld _world = new();

    public RunExecutionCompletenessTests()
    {
        // The first category has two parked tests, the second one.
        _world.Park.Write("parked/Three.cs", "namespace Parked;\n\n[Category(\"" + RunWorld.First + "\")]\npublic sealed class Three\n{\n}\n");
    }

    public void Dispose() => _world.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Answer Incomplete => new("test run failed: incomplete; log " + Path.Combine(_world.OnlyRun(), "dotnet.log"), ExitCode.Unavailable);

    [Theory]
    [InlineData(0, "Passed")]
    [InlineData(1, "Failed")]
    [InlineData(1, "Passed")]
    public async Task Run_FewerResultsThanParkedTests_IsIncompleteNeverAPassAsync(int exitCode, string outcome)
    {
        FakeTestRunner runner = new(request => Ends(request, exitCode, FakeTestRunner.Result("One", outcome)));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
        Assert.Empty(result.Categories);
    }

    [Fact]
    public async Task Run_MoreResultsThanParkedTests_IsIncompleteAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(FakeTestRunner.WriteTrx(
            request, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"), FakeTestRunner.Result("Four", "Passed"))));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(134)]
    [InlineData(-1)]
    public async Task Run_ANonZeroExitWithOnlyPassedResults_IsIncompleteAsync(int exitCode)
    {
        FakeTestRunner runner = new(request =>
            Ends(request, exitCode, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed")));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Fact]
    public async Task Run_ANonZeroExitWithPassedAndSkippedResults_IsIncompleteAsync()
    {
        FakeTestRunner runner = new(request =>
            Ends(request, 1, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "NotExecuted")));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Fact]
    public async Task Run_AnIncompleteSecondCategory_EndsTheRunAfterAPassingFirstAsync()
    {
        FakeTestRunner second = new(request =>
            request.TrxPath.EndsWith(RunWorld.First + ".trx", StringComparison.Ordinal)
                ? Ends(request, 0, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"))
                : Ends(request, 1, FakeTestRunner.Result("Two", "Passed")));

        RunOutcome result = await _world.Execution(second).RunAsync(_world.Request(), Token);

        Assert.Equal(Incomplete, result.Refusal);
        Assert.Equal(2, second.Requests.Count);
    }

    [Theory]
    [InlineData(0, "Passed", "Passed")]
    [InlineData(1, "Passed", "Failed")]
    [InlineData(1, "Failed", "Failed")]
    [InlineData(1, "NotExecuted", "Failed")]
    [InlineData(0, "Passed", "NotExecuted")]
    public async Task Run_ExactlyTheParkedTestsWithAnExplainedExit_AreTheResultsAsync(int exitCode, string first, string second)
    {
        FakeTestRunner runner = new(request =>
            Ends(request, exitCode, FakeTestRunner.Result("One", first), FakeTestRunner.Result("Three", second)));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Null(result.Refusal);
        Assert.Equal(2, Assert.Single(result.Categories).Results.Count);
    }

    [Fact]
    public async Task Run_AllPassedWithExitZero_IsAPassAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(
            request.TrxPath.EndsWith(RunWorld.First + ".trx", StringComparison.Ordinal)
                ? FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"))
                : FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("Two", "Passed"))));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(), Token);

        Assert.Null(result.Refusal);
        Assert.Equal(
            ["SO301000:Passed,Passed", "SO302000:Passed"],
            result.Categories.Select(category => category.Category + ":" + string.Join(',', category.Results.Select(item => item.Outcome))),
            StringComparer.Ordinal);
        Answer answer = RunAnswer.Result(
            new AnswerWriter(Directory.CreateDirectory(Path.Combine(_world.Park.Root, "out")).FullName, session: RunAnswer.Session),
            result.Categories,
            RunFreshness.Yes,
            result.Elapsed,
            result.TracesDirectory);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.StartsWith("3 tests: 3 passed 0 failed 0 skipped ", answer.Line, StringComparison.Ordinal);
    }

    // The first category parks One and Three. Each case gives as many results as there are parked classes (or one
    // more), all passed with exit 0, yet they are not one result per parked class.
    [Theory]
    [InlineData("Parked.One.OneAsync|Parked.Four.FourAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Two.TwoAsync")]
    [InlineData("Parked.One.OneAsync|Parked.One.OneAsync")]
    [InlineData("Parked.Three.ThreeAsync|Three.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three.ThreeAsync|Parked.One.OneAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three.ThreeAsync|Parked.Four.FourAsync")]
    [InlineData("Parked.One.OneAsync|Weird")]
    [InlineData("Parked.One.OneAsync|Parked.Three.Other")]
    [InlineData("Parked.One.OneAsync|Other.Three.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|parked.Three.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|Parked.three.threeAsync")]
    [InlineData("Parked.One.OneAsync|")]
    [InlineData("Parked.One.OneAsync|Parked.Three.ThreeAsync|Weird")]
    // The definition must be the class Parked.<C> and the method <C>Async: another namespace, no namespace, a nested
    // class, another method or a test case with arguments names no class.
    [InlineData("Parked.One.OneAsync|Three.ThreeAsync")]
    [InlineData("One.OneAsync|Parked.Three.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|Other.Parked.Three.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three+Nested.ThreeAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three+Nested.NestedAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three.ThreeAsync(1)")]
    [InlineData("Parked.One.OneAsync|Parked.Three.Three")]
    [InlineData("Parked.One.OneAsync|Parked.Three.threeAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three.OneAsync")]
    [InlineData("Parked.One.OneAsync|Parked.Three. ThreeAsync")]
    public async Task Run_ResultsThatAreNotOnePerParkedClass_AreIncompleteNeverAPassAsync(string names)
    {
        FakeTestRunner runner = new(request => Ends(request, 0, [.. names.Split('|').Select(name => Named(name, "Passed"))]));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
        Assert.Empty(result.Categories);
    }

    [Fact]
    public async Task Run_AResultWithNoClassNameWhoseNumberNamesAParkedClass_IsIncompleteAsync()
    {
        // A parked class named test2: the second result, with no class name, is read as test2 and must not stand in.
        _world.Park.Write("parked/test2.cs", "namespace Parked;\n\n[Category(\"" + RunWorld.First + "\")]\npublic sealed class test2\n{\n}\n");
        FakeTestRunner runner = new(request =>
            Ends(request, 0, Named("Parked.One.OneAsync", "Passed"), Named("Weird", "Passed"), Named("Parked.Three.ThreeAsync", "Passed")));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Fact]
    public async Task Run_AParkedClassWithANameNoResultCanCarry_IsIncompleteAsync()
    {
        // A file whose name is no class name: no result can match it, so the category never passes.
        _world.Park.Write("parked/One.Extra.cs", "namespace Parked;\n\n[Category(\"" + RunWorld.First + "\")]\npublic sealed class Extra\n{\n}\n");
        FakeTestRunner runner = new(request => Ends(
            request, 0, Named("Parked.One.OneAsync", "Passed"), Named("Parked.Three.ThreeAsync", "Passed"), Named("Parked.Extra.ExtraAsync", "Passed")));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Theory]
    [InlineData("Parked.One.OneAsync|Parked.Three.ThreeAsync")]
    [InlineData("Parked.Three.ThreeAsync|Parked.One.OneAsync")]
    public async Task Run_ExactlyOneResultPerParkedClassAllPassedWithExitZero_IsAPassAsync(string names)
    {
        FakeTestRunner runner = new(request => Ends(request, 0, [.. names.Split('|').Select(name => Named(name, "Passed"))]));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Null(result.Refusal);
        Assert.Equal(
            ["One", "Three"],
            Assert.Single(result.Categories).Results.Select(item => item.Name).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    // A result counts only through its definition: a test name that says the class, with no definition of the id, is
    // no class, so the category is incomplete.
    [Fact]
    public async Task Run_AResultWithNoDefinition_IsIncompleteEvenWhenItsTestNameSaysTheClassAsync()
    {
        string three = TrxText.Result(TrxText.NewId(), "Passed", testName: "Parked.Three.ThreeAsync");
        FakeTestRunner runner = new(request => Ends(request, 0, FakeTestRunner.Result("One", "Passed"), new TrxTest(three, Definition: string.Empty)));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
        Assert.Empty(result.Categories);
    }

    // An id defined twice names no class, even when both definitions name the right one.
    [Fact]
    public async Task Run_TwoDefinitionsOfOneId_AreIncompleteAsync()
    {
        string id = TrxText.NewId();
        string definition = TrxText.Definition(id, "Parked.Three", "ThreeAsync");
        TrxTest three = new(TrxText.Result(id, "Passed"), definition + "\n" + definition);
        FakeTestRunner runner = new(request => Ends(request, 0, FakeTestRunner.Result("One", "Passed"), three));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    // A definition whose UnitTest holds two methods names no class.
    [Fact]
    public async Task Run_ADefinitionWithTwoMethods_IsIncompleteAsync()
    {
        string id = TrxText.NewId();
        string definition = TrxText.Definition(id, "Parked.Three", "ThreeAsync")
            .Replace("</UnitTest>", "<TestMethod className=\"Parked.Three\" name=\"ThreeAsync\" /></UnitTest>", StringComparison.Ordinal);
        TrxTest three = new(TrxText.Result(id, "Passed"), definition);
        FakeTestRunner runner = new(request => Ends(request, 0, FakeTestRunner.Result("One", "Passed"), three));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    // Two results of one id: both are of its class, one result too many.
    [Fact]
    public async Task Run_TwoResultsOfOneDefinedId_AreIncompleteAsync()
    {
        TrxTest one = FakeTestRunner.Result("One", "Passed");
        TrxTest three = FakeTestRunner.Result("Three", "Passed");
        TrxTest again = new(three.Result, Definition: string.Empty);
        FakeTestRunner runner = new(request => Ends(request, 0, one, three, again));

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), Token);

        Assert.Equal(Incomplete, result.Refusal);
    }

    [Fact]
    public async Task Run_ThePassingFake_WritesOneResultPerParkedClassOfEachCategoryAndPassesAsync()
    {
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(), Token);

        Assert.Null(result.Refusal);
        Assert.Equal(
            ["SO301000:One,Three", "SO302000:Two"],
            result.Categories.Select(category => category.Category + ":" + string.Join(',', category.Results.Select(item => item.Name))),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task Run_AStaleTrxOfTheNameFromBefore_IsDeletedBeforeTheStartAndNeverReadAsync()
    {
        // The child of the first category leaves a passing TRX of the second's name; the second writes nothing.
        bool staleSeenAtStart = true;
        FakeTestRunner runner = new(async (request, stop) =>
        {
            if (request.TrxPath.EndsWith(RunWorld.First + ".trx", StringComparison.Ordinal))
            {
                string stale = Path.Combine(Path.GetDirectoryName(request.TrxPath)!, RunWorld.Second + ".trx");
                await File.WriteAllTextAsync(stale, FakeTestRunner.Trx(FakeTestRunner.Result("Two", "Passed")), stop);
                return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"));
            }

            staleSeenAtStart = File.Exists(request.TrxPath);
            return FakeTestRunner.Exit(request, 0);
        });

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(), Token);

        Assert.False(staleSeenAtStart, "the stale TRX was there at the start of its category");
        Assert.Equal(new Answer("test run failed: no results; log " + Path.Combine(_world.OnlyRun(), "dotnet.log"), ExitCode.Unavailable), result.Refusal);
        Assert.Empty(result.Categories);
    }

    [Fact]
    public async Task Run_AStaleTrxThatIsALink_IsRemovedAndItsTargetKeptAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link of Unix");
        string target = Path.Combine(_world.Park.Root, "target.trx");
        await File.WriteAllTextAsync(target, FakeTestRunner.Trx(FakeTestRunner.Result("Two", "Passed")), TestContext.Current.CancellationToken);
        bool linkSeenAtStart = true;
        FakeTestRunner runner = new(request =>
        {
            if (request.TrxPath.EndsWith(RunWorld.First + ".trx", StringComparison.Ordinal))
            {
                Link(Path.Combine(Path.GetDirectoryName(request.TrxPath)!, RunWorld.Second + ".trx"), target);
                return Ends(request, 0, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"));
            }

            linkSeenAtStart = new FileInfo(request.TrxPath).LinkTarget is not null;
            return FakeTestRunner.Exit(request, 0);
        });

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(), Token);

        Assert.False(linkSeenAtStart, "the link was there at the start of its category");
        Assert.Equal("test run failed: no results; log " + Path.Combine(_world.OnlyRun(), "dotnet.log"), result.Refusal?.Line);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Run_ADirectoryOfTheNameOfTheTrx_AnswersNoRunDirectoryAndStartsNothingMoreAsync()
    {
        FakeTestRunner runner = new(request =>
        {
            MakeDirectory(Path.Combine(Path.GetDirectoryName(request.TrxPath)!, RunWorld.Second + ".trx"));
            return Ends(request, 0, FakeTestRunner.Result("One", "Passed"), FakeTestRunner.Result("Three", "Passed"));
        });

        RunOutcome result = await _world.Execution(runner).RunAsync(_world.Request(), Token);

        Assert.Equal(new Answer("test run failed: no run directory", ExitCode.Unavailable), result.Refusal);
        _ = Assert.Single(runner.Requests);
    }

    // Writes a TRX of the results and ends with the exit code given.
    private static TestRunOutcome Ends(TestRunRequest request, int exitCode, params TrxTest[] results) =>
        FakeTestRunner.WriteTrx(request, results) with { ExitCode = exitCode };

    // One test of a TRX whose definition is the full name given, split at its last dot into the class and the method
    // ("Parked.One.OneAsync" is the class Parked.One and the method OneAsync); a name without a dot has no definition.
    private static TrxTest Named(string fullName, string outcome)
    {
        int dot = fullName.LastIndexOf('.');
        return dot < 0
            ? TrxText.Undefined(outcome)
            : TrxText.Defined(fullName[..dot], fullName[(dot + 1)..], outcome);
    }

    private static void Link(string path, string target) => _ = File.CreateSymbolicLink(path, target);

    private static void MakeDirectory(string path) => _ = Directory.CreateDirectory(path);
}
