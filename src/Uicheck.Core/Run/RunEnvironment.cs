using Uicheck.Core.Sites;

namespace Uicheck.Core.Run;

/// <summary>
/// The whole environment of a <c>dotnet test</c> of a run. It starts empty: every variable is
/// a property of MSBuild, and a variable of the parent can load code into the build or the
/// test host (<c>DOTNET_STARTUP_HOOKS</c>, <c>DOTNET_ADDITIONAL_DEPS</c>,
/// <c>NUGET_PLUGIN_PATHS</c>, <c>NUGET_FALLBACK_PACKAGES</c>, <c>MSBUILD*</c>,
/// <c>CustomBefore*</c>). Only the variables <c>dotnet</c> needs to run on the platform are
/// taken from the parent (of <c>PATH</c>, only its whole entries outside the park, the state
/// directory and the current directory); the rest is set by the run. The child gets a private
/// home in the run directory (<c>HOME</c>, <c>USERPROFILE</c> on Windows, <c>DOTNET_CLI_HOME</c>,
/// an empty <c>NUGET_PLUGIN_PATHS</c> folder, and no <c>XDG_*</c>): no NuGet or MSBuild file of
/// the user's home is read; the packages and the browsers are named by their own variables.
/// </summary>
public static class RunEnvironment
{
    /// <summary>
    /// The variable that names the site of a parked test.
    /// </summary>
    public const string SiteVariable = "UICHECK_SITE";

    /// <summary>
    /// The variable that names the directory of the traces of a run; only a run sets it.
    /// </summary>
    public const string TraceDirectoryVariable = "UICHECK_TRACE_DIR";

    /// <summary>
    /// The variable of the browsers of Playwright.
    /// </summary>
    public const string BrowsersPathVariable = "PLAYWRIGHT_BROWSERS_PATH";

    /// <summary>
    /// The name of the temporary directory in a run directory.
    /// </summary>
    public const string TempName = "tmp";

    /// <summary>
    /// The name of the private package folder in the state directory.
    /// </summary>
    public const string PackagesName = "packages";

    /// <summary>
    /// The name of the private home of the child in a run directory.
    /// </summary>
    public const string HomeName = "home";

    // The name of the empty folder of the NuGet plugins in the private home.
    private const string PluginsName = "nuget-plugins";

    // The name of the http cache of NuGet in the temporary directory.
    private const string HttpCacheName = "http";

    // The variables of the parent dotnet needs on Unix: the search path. The home is the
    // run's own.
    private static readonly string[] _unixNames = ["PATH"];

    // The variables of the parent dotnet needs on Windows: the search path, the folders of
    // the system (a process without SystemRoot cannot load its sockets) and of the
    // applications. The profile is the run's own.
    private static readonly string[] _windowsNames =
    [
        "PATH",
        "PATHEXT",
        "SystemRoot",
        "windir",
        "SystemDrive",
        "ComSpec",
        "ProgramFiles",
        "ProgramFiles(x86)",
        "ProgramW6432",
        "ProgramData",
        "APPDATA",
        "LOCALAPPDATA",
    ];

    // The fixed switches: no build node outlives the run, no telemetry, no banner, no first
    // run, no XML documents unpacked.
    private static readonly KeyValuePair<string, string>[] _fixed =
    [
        new("MSBUILDDISABLENODEREUSE", "1"),
        new("DOTNET_CLI_TELEMETRY_OPTOUT", "1"),
        new("DOTNET_NOLOGO", "1"),
        new("DOTNET_SKIP_FIRST_TIME_EXPERIENCE", "1"),
        new("NUGET_XMLDOC_MODE", "skip"),
    ];

    /// <summary>
    /// The temporary directory of a run.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The path of <c>tmp/</c> in it.</returns>
    public static string TempDirectory(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        return Path.Combine(runDirectory, TempName);
    }

    /// <summary>
    /// The private package folder of a site: it persists between runs; the locked restore
    /// refuses a package whose content is not the one of the lock file.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <returns>The path of <c>packages/</c> in it.</returns>
    public static string PackagesDirectory(string stateDirectory)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        return Path.Combine(stateDirectory, PackagesName);
    }

    /// <summary>
    /// The private home of the child in a run: made for the user alone before the first
    /// category, deleted with the copy at the end.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The path of <c>home/</c> in it.</returns>
    public static string HomeDirectory(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        return Path.Combine(runDirectory, HomeName);
    }

    /// <summary>
    /// The folder of the NuGet plugins of the child in a run: an empty folder in its private
    /// home, made with it, so no credential provider of the user's profile is loaded.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The path of <c>home/nuget-plugins/</c> in it.</returns>
    public static string PluginsDirectory(string runDirectory) =>
        Path.Combine(HomeDirectory(runDirectory), PluginsName);

    /// <summary>
    /// The environment of a <c>dotnet test</c> of a run, without a <c>DOTNET_ROOT</c>.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="request">The run.</param>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>Every variable of the environment of the child.</returns>
    public static IReadOnlyDictionary<string, string> For(
        IUserEnvironment environment, RunRequest request, string runDirectory) =>
        For(environment, request, runDirectory, dotnet: null);

    /// <summary>
    /// The environment of a <c>dotnet test</c> of a run.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="request">The run.</param>
    /// <param name="runDirectory">The run directory.</param>
    /// <param name="dotnet">
    /// The <c>dotnet</c> the run starts: its folder is the <c>DOTNET_ROOT</c> of the child, never
    /// the parent's value; null sets none.
    /// </param>
    /// <returns>Every variable of the environment of the child.</returns>
    public static IReadOnlyDictionary<string, string> For(
        IUserEnvironment environment, RunRequest request, string runDirectory, string? dotnet)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(runDirectory);

        Dictionary<string, string> variables = [with(StringComparer.Ordinal)];
        foreach (string name in OperatingSystem.IsWindows() ? _windowsNames : _unixNames)
        {
            string? value = environment.Variable(name);
            if (string.Equals(name, DotnetLocator.PathVariable, StringComparison.Ordinal))
            {
                value = SearchPath(value, request);
            }

            if (!string.IsNullOrEmpty(value))
            {
                variables[name] = value;
            }
        }

        if (dotnet is not null)
        {
            variables["DOTNET_ROOT"] = DotnetLocator.RootOf(dotnet);
        }

        string home = HomeDirectory(runDirectory);
        variables["HOME"] = home;
        variables["DOTNET_CLI_HOME"] = home;
        if (OperatingSystem.IsWindows())
        {
            variables["USERPROFILE"] = home;
        }

        variables[SitePaths.ConfigDirectoryVariable] = request.ConfigDirectory;
        // The variable is the root of the state of the sites: the state directory of the site
        // is the directory of its name below it, so the parked tests find this one again.
        variables[SitePaths.StateDirectoryVariable] = Path.GetDirectoryName(request.StateDirectory) ?? request.StateDirectory;
        variables[SiteVariable] = request.Site;
        variables[TraceDirectoryVariable] = RunDirectory.TracesDirectory(runDirectory);
        string? browsers = BrowsersPath(environment, request.WorkingDirectory);
        if (browsers is not null)
        {
            variables[BrowsersPathVariable] = browsers;
        }

        string temp = TempDirectory(runDirectory);
        variables["TMPDIR"] = temp;
        variables["TEMP"] = temp;
        variables["TMP"] = temp;
        variables["NUGET_PACKAGES"] = PackagesDirectory(request.StateDirectory);
        variables["NUGET_HTTP_CACHE_PATH"] = Path.Combine(temp, HttpCacheName);
        // NuGet looks for its plugins (credential providers) in the profile Windows gives,
        // whatever USERPROFILE says: the run names an empty folder of its own instead.
        variables["NUGET_PLUGIN_PATHS"] = PluginsDirectory(runDirectory);
        foreach (KeyValuePair<string, string> variable in _fixed)
        {
            variables[variable.Key] = variable.Value;
        }

        return variables;
    }

    // The search path of the child: the whole entries of the user's, in their order, that lie
    // outside the directory of the park, the state directory and the current directory; a
    // relative entry (".") would be looked up from the copy. Null when none is left.
    private static string? SearchPath(string? value, RunRequest request)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        string[] excluded = [request.ParkDir, request.StateDirectory, request.WorkingDirectory];
        string[] kept = [.. value.Split(Path.PathSeparator).Where(entry => DotnetLocator.IsOutside(entry, excluded))];
        return kept.Length is 0 ? null : string.Join(Path.PathSeparator, kept);
    }

    // The browsers uicheck itself uses: the variable when it is set ("0", the browsers inside
    // the package, as it is; a relative one is taken from the current directory, as
    // Playwright takes it), else the cache folder Playwright picks on the platform in the
    // user's own home, since the child's home is private. Null when there is no home to find
    // it in.
    private static string? BrowsersPath(IUserEnvironment environment, string workingDirectory)
    {
        string? configured = environment.Variable(BrowsersPathVariable);
        if (configured is "0")
        {
            return configured;
        }

        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured, workingDirectory);
        }

        string? cache = OperatingSystem.IsWindows()
            ? Rooted(environment.LocalApplicationData)
            : UnixCache(environment);
        return cache is null ? null : Path.Combine(cache, "ms-playwright");
    }

    // The cache folder of the user on Unix: ~/Library/Caches on macOS, else XDG_CACHE_HOME
    // when it is a whole path, else ~/.cache.
    private static string? UnixCache(IUserEnvironment environment)
    {
        string? home = Rooted(environment.Variable("HOME"));
        if (OperatingSystem.IsMacOS())
        {
            return home is null ? null : Path.Combine(home, "Library", "Caches");
        }

        return Rooted(environment.Variable("XDG_CACHE_HOME"))
            ?? (home is null ? null : Path.Combine(home, ".cache"));
    }

    // The path when it is a whole one; null otherwise.
    private static string? Rooted(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) ? path : null;
}
