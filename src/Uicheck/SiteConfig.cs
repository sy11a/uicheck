using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The file of the sites of the user: sites.json in the config directory of the user. The
// file may be missing: the commands that need only the state directory of a site work
// without it.
internal static class SiteConfig
{
    // The environment variable that holds the config directory of the tool.
    internal const string ConfigDirectoryVariable = SitePaths.ConfigDirectoryVariable;

    // The name of the file of the sites in the config directory.
    internal const string FileName = SitePaths.FileName;

    // The config directory of the user (the core resolves it). Null when the user has no
    // home: the current directory is never a home.
    internal static string? Directory() => SitePaths.ConfigDirectory(UserEnvironment.Instance);

    // The file of the sites of the user. Null when the user has no home directory.
    internal static string? FilePath() => SitePaths.SitesFile(UserEnvironment.Instance);

    // The profiles of the sites of the user. A file that is not there is not an error:
    // there are then no profiles, and the commands that need only the state directory of
    // a site work.
    internal static SiteProfilesResult Load() => SitePaths.LoadProfiles(UserEnvironment.Instance);

    // The profile of a site, with the line of the reason when there is none: the words the
    // client answers a missing site with, on one line, printed and answered. The commands
    // that edit the table of the markers of a site answer the same words when the site is
    // not there.
    internal static (SiteProfile? Profile, string? Refusal) Find(string siteName)
    {
        string? file = FilePath();
        if (file is null)
        {
            return (Profile: null, Refusal: SitePaths.NoHomeDirectory);
        }

        if (!File.Exists(file))
        {
            return (Profile: null, Refusal: "no sites.json: " + file);
        }

        SiteProfilesResult profiles = SiteProfiles.Load(file);
        if (profiles.Error is { } error)
        {
            return (Profile: null, Refusal: error);
        }

        SiteProfile? profile = profiles.Profiles?.Find(siteName);
        return profile is not null
            ? (Profile: profile, Refusal: null)
            : (Profile: null, Refusal: "unknown site: " + siteName);
    }

    // The layer of a site must be one of the layers that are compiled into the program:
    // a site that names a layer that is not there cannot be read.
    internal static bool LayerIsCompiled(string? layer) =>
        layer is null || Program.Layers.Any(compiled => compiled.Name == layer);
}
