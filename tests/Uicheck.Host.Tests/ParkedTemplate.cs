using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Host.Tests;

// The template of a parkDir as the release ships it: the output of scripts/parked-template.sh, the one generator
// of parked-template/ (release.sh ships it, verify-release.sh compares a release with it). The script runs as a
// child process, so every test that needs the template is large (R-025) and lives here.
internal static class ParkedTemplate
{
    // The five files the script writes, in ordinal order.
    public static readonly string[] FileNames =
        ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "Parked.csproj", "nuget.config"];

    // The time a run of the script may take.
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    public static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Uicheck.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Uicheck.slnx was not found above " + AppContext.BaseDirectory);
    }

    // The exact pin [x.y.z] of a package in Directory.Packages.props.
    public static string Pin(string repositoryRoot, string id)
    {
        Regex line = new(
            "^ *<PackageVersion Include=\"" + Regex.Escape(id) + "\" Version=\"(\\[[^\"]*\\])\" */>",
            RegexOptions.None,
            TimeSpan.FromSeconds(10));
        foreach (string text in File.ReadLines(Path.Combine(repositoryRoot, "Directory.Packages.props")))
        {
            Match match = line.Match(text);
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        throw new InvalidOperationException("Directory.Packages.props has no exact pin of " + id);
    }

    // scripts/parked-template.sh, run as `sh <script> <arguments>` the way verify-release.sh runs it (the script finds
    // the repository from its own path, not from the working directory), with no variables on top and the Limit. Every
    // test that needs the template skips here where no sh is on the PATH (a stock Windows).
    public static string Script(string repositoryRoot)
    {
        ChildRun.SkipUnlessShell("sh");
        return Path.Combine(repositoryRoot, "scripts", "parked-template.sh");
    }

    // The five files of the version into a folder; the script must exit 0.
    public static async Task WriteAsync(string repositoryRoot, string packageVersion, string outDirectory)
    {
        ChildRun.Result result = await ChildRun.RunAsync(
            "sh", [Script(repositoryRoot), packageVersion, outDirectory], repositoryRoot, new Dictionary<string, string?>(StringComparer.Ordinal), Limit);
        Assert.True(result.Code is 0, "scripts/parked-template.sh " + packageVersion + ": " + result.Output);
    }
}
