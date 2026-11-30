using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

// The names in the directory of the park that MSBuild, the SDK, NuGet or the test runner read
// on their own, without the project naming them. The copy of the project takes only the
// listed files, so no such file reaches the build; they are refused all the same, as the loud
// sign of a directory of the park someone has tampered with. The rules go by name alone,
// whatever the entry is.
internal static class ProjectNames
{
    // The directory of the accepted tests.
    internal const string ParkedName = "parked";

    // The five files of the template; the project file comes first.
    internal static readonly string[] Template =
    [
        ProjectReason.ProjectFile,
        ProjectReason.BuildProps,
        ProjectReason.BuildTargets,
        ProjectReason.PackagesProps,
        ProjectReason.NuGetConfig,
    ];

    // The files of the root the copy takes: the template and the lock file of the restore.
    internal static readonly string[] Root = [.. Template, ProjectReason.LockFile];

    // The names of the root the SDK, the dotnet host or a test runner read on their own,
    // refused in any case: a runtime configuration merged into the one of the test host (its
    // startup hooks load any assembly), the configurations of the test runners, global.json
    // and the configuration of the application.
    private static readonly string[] _refusedNames =
    [
        ProjectReason.RuntimeConfig,
        ProjectReason.DotnetConfig,
        ProjectReason.TestConfig,
        ProjectReason.GlobalJson,
        ProjectReason.AppConfig,
    ];

    /// <summary>
    /// The refusal of the names of the root of the directory of the park: no other project, no
    /// solution, no user file, no response file, no configuration of the runtime or of a test
    /// runner, no file of the root in another case, and every file of the root there.
    /// </summary>
    /// <param name="names">The names of the entries of the root.</param>
    /// <returns>The reason, or null when the names pass.</returns>
    internal static string? RootRefusal(IReadOnlyList<string> names)
    {
        foreach (string name in names)
        {
            string? refusal = NameRefusal(name);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        foreach (string file in Root)
        {
            if (!names.Contains(file, StringComparer.Ordinal))
            {
                return ProjectReason.Missing(file);
            }
        }

        return null;
    }

    /// <summary>
    /// The refusal of the directory of the accepted tests: no project, props or targets file
    /// at its top. A missing directory passes: the run finds no test in it.
    /// </summary>
    /// <param name="parkDir">The whole path of the directory of the park.</param>
    /// <returns>The reason, or null when the directory passes.</returns>
    internal static string? ParkedRefusal(string parkDir)
    {
        string parked = Path.Combine(parkDir, ParkedName);
        if (ParkFile.IsLink(parked))
        {
            return ProjectReason.ParkedLink;
        }

        if (!Directory.Exists(parked))
        {
            return null;
        }

        foreach (string entry in Directory.EnumerateFileSystemEntries(parked))
        {
            string extension = Path.GetExtension(entry);
            if (IsProject(extension) || IsImport(extension))
            {
                return ProjectReason.ParkedProject;
            }
        }

        return null;
    }

    // The refusal of one name of the root.
    private static string? NameRefusal(string name)
    {
        foreach (string file in Root)
        {
            if (Is(name, file))
            {
                return string.Equals(name, file, StringComparison.Ordinal) ? null : ProjectReason.OtherCase(file);
            }
        }

        foreach (string refused in _refusedNames)
        {
            if (Is(name, refused))
            {
                return refused;
            }
        }

        string extension = Path.GetExtension(name);
        if (IsProject(extension))
        {
            return ProjectReason.TwoProjects;
        }

        if (Is(extension, ".sln") || Is(extension, ".slnx") || Is(extension, ".slnf")
            || name.StartsWith("Directory.Solution.", StringComparison.OrdinalIgnoreCase))
        {
            return ProjectReason.Solution;
        }

        if (Is(extension, ".user"))
        {
            return ProjectReason.User;
        }

        if (Is(extension, ".rsp"))
        {
            return ProjectReason.Response;
        }

        if (Is(extension, ".testsettings"))
        {
            return ProjectReason.TestSettings;
        }

        return Is(extension, ".runsettings") ? ProjectReason.RunSettings : null;
    }

    // A project of MSBuild: .csproj, .vbproj, .fsproj, .proj and the like.
    private static bool IsProject(string extension) =>
        extension.Length > 1 && extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase);

    // A file MSBuild imports.
    private static bool IsImport(string extension) => Is(extension, ".props") || Is(extension, ".targets");

    // Tells whether the two names are one, in any case.
    private static bool Is(string name, string expected) =>
        string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
}
