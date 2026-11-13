using System.Globalization;
using System.Text;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// The arguments of one <c>dotnet test</c> of a run, one by one: the project of the private
/// copy, Debug, one build node, the filter of one category, the test results file, the hang
/// limit of the child (the budget of the run), a locked
/// restore from the copied <c>nuget.config</c>, no import of the user's MSBuild folders, no
/// build server and no response file. The
/// categories after the first run on the first build: no build, no restore.
/// </summary>
public static class RunArguments
{
    /// <summary>
    /// The name of the project file in the copy.
    /// </summary>
    public const string ProjectFile = "Parked.csproj";

    /// <summary>
    /// The name of the copied <c>nuget.config</c>.
    /// </summary>
    public const string NuGetConfig = "nuget.config";

    /// <summary>
    /// The arguments of one category, with the hang limit of the default budget of a run.
    /// </summary>
    /// <param name="copy">The private copy of the test project.</param>
    /// <param name="runDirectory">The run directory: it takes the test results file.</param>
    /// <param name="category">The category; it must pass <see cref="ParkName.IsCategory"/>.</param>
    /// <param name="first">True for the first category of the run: it builds and restores.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> For(string copy, string runDirectory, string category, bool first) =>
        For(copy, runDirectory, category, first, RunExecution.DefaultTimeoutSeconds);

    /// <summary>
    /// The arguments of one category. The test platform kills a test host whose test runs
    /// longer than the budget of the run (<c>--blame-hang-timeout</c>, no dump): a child left
    /// running by a run that died (its budget died with it) ends by itself.
    /// </summary>
    /// <param name="copy">The private copy of the test project.</param>
    /// <param name="runDirectory">The run directory: it takes the test results file.</param>
    /// <param name="category">The category; it must pass <see cref="ParkName.IsCategory"/>.</param>
    /// <param name="first">True for the first category of the run: it builds and restores.</param>
    /// <param name="timeoutSeconds">The budget of the run in seconds: the hang limit of a test.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> For(string copy, string runDirectory, string category, bool first, int timeoutSeconds)
    {
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(runDirectory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutSeconds);

        // The category goes into the filter and the name of a file: no filter operator
        // (|&!=~()), no separator and no space can get in.
        if (!ParkName.IsCategory(category))
        {
            throw new ArgumentException("The category is not a category of a parked test.", nameof(category));
        }

        List<string> arguments =
        [
            "test",
            Path.Combine(copy, ProjectFile),
            "--nologo",
            "-c",
            "Debug",
            "-m:1",
            "--filter",
            "Category=" + category,
            "--logger",
            // The name is relative to the results directory: no path goes through the
            // parameters of the logger, which split on ';' and '='.
            "trx;LogFileName=" + TrxFileName(category),
            "--results-directory",
            runDirectory,
            // The hang limit of the child itself, renewed per test: the test platform kills the
            // test host after it, with no dump (none is ever read).
            "--blame-hang-timeout",
            timeoutSeconds.ToString(CultureInfo.InvariantCulture) + "s",
            "--blame-hang-dump-type",
            "none",
            "-p:RestoreLockedMode=true",
            "-p:RestoreConfigFile=" + Escape(Path.Combine(copy, NuGetConfig)),
            // No file of the user's own MSBuild folders (ImportBefore, ImportAfter) is imported;
            // the private home of the child keeps them out of reach too.
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonProps=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonProps=false",
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonTargets=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonTargets=false",
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonCrossTargetingTargets=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonCrossTargetingTargets=false",
            "--disable-build-servers",
            "-noAutoResponse",
        ];
        if (!first)
        {
            arguments.Add("--no-build");
            arguments.Add("--no-restore");
        }

        return arguments;
    }

    /// <summary>
    /// The name of the test results file of a category in the run directory.
    /// </summary>
    /// <param name="category">The category, already checked.</param>
    /// <returns>The name, <c>&lt;category&gt;.trx</c>.</returns>
    public static string TrxFileName(string category) => category + ".trx";

    /// <summary>
    /// Tells whether a path holds a character MSBuild reads in a value: a <c>;</c> or <c>,</c>
    /// splits it, a <c>%</c>, <c>$</c> or <c>@</c> is read as MSBuild, a quote ends it. The test
    /// runner hands the results directory to MSBuild unescaped, so a run refuses such a path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when the path holds one of <c>; , % $ @ ' "</c>.</returns>
    public static bool HoldsMsBuildCharacter(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach (char character in path)
        {
            if (character is ';' or ',' or '%' or '$' or '@' or '\'' or '"')
            {
                return true;
            }
        }

        return false;
    }

    // The value of a property on the command line of MSBuild, escaped the way MSBuild
    // unescapes it: a ';' or ',' would split it, a '$', '@' or '%' would be read as MSBuild.
    private static string Escape(string value)
    {
        StringBuilder escaped = new(value.Length);
        foreach (char character in value)
        {
            if (character is '%' or ';' or ',' or '$' or '@' or '\'' or '"' or '*' or '?')
            {
                escaped.Append('%').Append(((int)character).ToString("X2", CultureInfo.InvariantCulture));
            }
            else
            {
                escaped.Append(character);
            }
        }

        return escaped.ToString();
    }
}
