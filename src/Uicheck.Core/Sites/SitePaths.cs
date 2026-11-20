namespace Uicheck.Core.Sites;

/// <summary>
/// The directories of the user that the tool reads: the config directory with the file of
/// the sites, and the state directory of a site (decision 0002 B4). The executable and the
/// parked tests share them, so that both find the same sites and the same logins. The
/// caller gives the environment of the user.
/// </summary>
public static class SitePaths
{
    /// <summary>
    /// The environment variable that holds the config directory of the tool.
    /// </summary>
    public const string ConfigDirectoryVariable = "UICHECK_CONFIG_DIR";

    /// <summary>
    /// The environment variable that holds the root of the state of the sites: the state
    /// directory of a site is the directory of its name below it.
    /// </summary>
    public const string StateDirectoryVariable = "UICHECK_STATE_DIR";

    /// <summary>
    /// The name of the file of the sites in the config directory.
    /// </summary>
    public const string FileName = "sites.json";

    /// <summary>
    /// The line that says the user has no home directory: the tool never takes the
    /// current directory for a home.
    /// </summary>
    public const string NoHomeDirectory = "no home directory: set UICHECK_CONFIG_DIR and UICHECK_STATE_DIR";

    // The name a blank name or a name of a directory step becomes.
    private const string DefaultName = "default";

    // The environment variable that holds the config root of the XDG.
    private const string XdgConfigHomeVariable = "XDG_CONFIG_HOME";

    // The environment variable that holds the state root of the XDG.
    private const string XdgStateHomeVariable = "XDG_STATE_HOME";

    // The environment variable that holds the home of the user.
    private const string HomeVariable = "HOME";

    /// <summary>
    /// The config directory of the user: the environment variable when it is set, the
    /// application data of the user otherwise.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <returns>The config directory; null when the user has no home directory.</returns>
    public static string? ConfigDirectory(IUserEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        string? configured = environment.Variable(ConfigDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (OperatingSystem.IsWindows())
        {
            string applicationData = environment.ApplicationData;
            if (string.IsNullOrEmpty(applicationData) || !Path.IsPathFullyQualified(applicationData))
            {
                return null;
            }

            return Path.Combine(applicationData, "uicheck");
        }

        return UserRoot(environment, XdgConfigHomeVariable, ".config");
    }

    /// <summary>
    /// The file of the sites of the user.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <returns>The path of the file; null when the user has no home directory.</returns>
    public static string? SitesFile(IUserEnvironment environment)
    {
        string? directory = ConfigDirectory(environment);
        return directory is null ? null : Path.Combine(directory, FileName);
    }

    /// <summary>
    /// The profiles of the sites of the user. A file that is not there is not an error:
    /// there are then no profiles, and the commands that need only the state directory of
    /// a site work.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <returns>The profiles, or the line of the reader when the file did not load.</returns>
    public static SiteProfilesResult LoadProfiles(IUserEnvironment environment)
    {
        string? path = SitesFile(environment);
        if (path is null || !File.Exists(path))
        {
            return SiteProfilesResult.Loaded(new SiteProfiles());
        }

        return SiteProfiles.Load(path);
    }

    /// <summary>
    /// The state directory of a site: the directory of the site below the root of the
    /// state of the sites, so that two sites never share a login, a lock or a socket.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="site">The name of the site.</param>
    /// <returns>The state directory; null when the user has no home directory.</returns>
    public static string? StateDirectory(IUserEnvironment environment, string site)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(site);

        string? root = StateRoot(environment);
        return root is null ? null : Path.Combine(root, SafeName(site));
    }

    /// <summary>
    /// The root of the state of the sites: the environment variable when it is set, the
    /// local application data of the user on Windows, the state directory of the XDG on
    /// the other systems otherwise.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <returns>The root; null when the user has no home directory.</returns>
    public static string? StateRoot(IUserEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        string? configured = environment.Variable(StateDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (OperatingSystem.IsWindows())
        {
            string local = environment.LocalApplicationData;
            if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local))
            {
                return null;
            }

            return Path.Combine(local, "uicheck");
        }

        return UserRoot(environment, XdgStateHomeVariable, ".local", "state");
    }

    /// <summary>
    /// The root of a directory of the user: the XDG variable when it names a rooted path,
    /// the home of the user otherwise.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="xdgVariable">The XDG variable of the directory.</param>
    /// <param name="homeParts">The parts of the directory below the home of the user.</param>
    /// <returns>The root; null when the user has no home directory.</returns>
    public static string? UserRoot(IUserEnvironment environment, string xdgVariable, params string[] homeParts)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(xdgVariable);
        ArgumentNullException.ThrowIfNull(homeParts);

        string? xdg = environment.Variable(xdgVariable);
        if (!string.IsNullOrWhiteSpace(xdg) && Path.IsPathFullyQualified(xdg))
        {
            return Path.Combine(xdg, "uicheck");
        }

        string? home = environment.Variable(HomeVariable);
        return !string.IsNullOrWhiteSpace(home) && Path.IsPathFullyQualified(home)
            ? Path.Combine([home, .. homeParts, "uicheck"])
            : null;
    }

    /// <summary>
    /// The name of a session or a site as a directory name: it stays in its directory. On
    /// Windows the name is in lower case: the file system of Windows does not tell "Prod"
    /// from "prod", so two names that differ in case alone are one directory there, and the
    /// name says so. The other systems keep the case: the logins they saved stay where they
    /// are.
    /// </summary>
    /// <param name="name">The name to clean.</param>
    /// <returns>The name without a path in it.</returns>
    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return DefaultName;
        }

        if (name is "." or "..")
        {
            return DefaultName;
        }

        string safe = name.Replace('/', '-').Replace('\\', '-');
        return OperatingSystem.IsWindows() ? safe.ToLowerInvariant() : safe;
    }
}
