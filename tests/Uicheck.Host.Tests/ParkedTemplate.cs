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

    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(1);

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
            TimeSpan.FromSeconds(1));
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

    // `sh scripts/parked-template.sh <arguments>`, the way verify-release.sh runs it (the script finds the
    // repository from its own path, not from the working directory). Every test that needs the template skips where
    // no sh is on the PATH (a stock Windows).
    public static async Task<ChildRun.Result> RunAsync(string repositoryRoot, params string[] arguments)
    {
        ChildRun.SkipUnlessShell("sh");
        return await ChildRun.RunAsync(
            "sh",
            [Path.Combine(repositoryRoot, "scripts", "parked-template.sh"), .. arguments],
            repositoryRoot,
            new Dictionary<string, string?>(StringComparer.Ordinal),
            _limit);
    }

    // The five files of the version into a folder; the script must exit 0.
    public static async Task WriteAsync(string repositoryRoot, string packageVersion, string outDirectory)
    {
        ChildRun.Result result = await RunAsync(repositoryRoot, packageVersion, outDirectory);
        Assert.True(result.Code is 0, "scripts/parked-template.sh " + packageVersion + ": " + result.Output);
    }
}
