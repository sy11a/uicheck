using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The file of the sites of the user: sites.json in the config directory of the user
// (decision 0002 B4). The file may be missing: the commands that need only the state
// directory of a site work without it.
internal static class SiteConfig
{
    // The environment variable that holds the config directory of the tool.
    internal const string ConfigDirectoryVariable = "UICHECK_CONFIG_DIR";

    // The environment variable that holds the config root of the XDG.
    private const string XdgConfigHomeVariable = "XDG_CONFIG_HOME";

    // The name of the file of the sites in the config directory.
    internal const string FileName = "sites.json";

    // The config directory of the user: the environment variable when it is set, the
    // application data of the user otherwise. Null when the user has no home: the
    // current directory is never a home.
    internal static string? Directory()
    {
        string? configured = Environment.GetEnvironmentVariable(ConfigDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (OperatingSystem.IsWindows())
        {
            string applicationData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(applicationData) || !Path.IsPathRooted(applicationData))
            {
                return null;
            }

            return Path.Combine(applicationData, "uicheck");
        }

        return Program.UserRoot(XdgConfigHomeVariable, ".config");
    }

    // The file of the sites of the user. Null when the user has no home directory.
    internal static string? FilePath()
    {
        string? directory = Directory();
        return directory is null ? null : Path.Combine(directory, FileName);
    }

    // The profiles of the sites of the user. A file that is not there is not an error:
    // there are then no profiles, and the commands that need only the state directory of
    // a site work.
    internal static SiteProfilesResult Load()
    {
        string? path = FilePath();
        if (path is null || !File.Exists(path))
        {
            return SiteProfilesResult.Loaded(new SiteProfiles());
        }

        return SiteProfiles.Load(path);
    }

    // The layer of a site must be one of the layers that are compiled into the program:
    // a site that names a layer that is not there cannot be read.
    internal static bool LayerIsCompiled(string? layer) =>
        layer is null || Program.Layers.Any(compiled => compiled.Name == layer);
}
